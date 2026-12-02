using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Enrolamiento.Tests.Fakes;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>El núcleo del pedido: credenciales, URL, cabeceras, codificación y el ciclo de vida del cliente.</summary>
    public class PedidoTests
    {
        private static readonly Dictionary<string, object?> Stats = new Dictionary<string, object?>();

        private static Dictionary<string, object?> Consultar(object? rut) => new Dictionary<string, object?> { ["rut"] = rut };

        private static ClienteEnrolamiento Cliente(HttpClient http, Action<OpcionesCliente>? ajustar = null)
        {
            var opciones = new OpcionesCliente { Usuario = "11111111-1", Apikey = "apikey-de-prueba", HttpClient = http };
            ajustar?.Invoke(opciones);
            return new ClienteEnrolamiento(opciones);
        }

        private static Task<RespuestaCruda> Enviar(ClienteEnrolamiento cliente, string operacion, Dictionary<string, object?> parametros,
            OpcionesLlamada? opciones = null) =>
            cliente.EnviarAsync(operacion, parametros, opciones, CancellationToken.None);

        [Fact]
        public async Task AuthorizationBasicConUsuarioYApikeyEnUtf8()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Apikey = "contraseña");
            await Enviar(cliente, "certificaciones_v1_stats", Stats);
            var esperado = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("11111111-1:contraseña"));
            Assert.Equal(esperado, Assert.Single(transporte.Pedidos).Cabecera("Authorization"));
        }

        /// <summary>
        /// Un solo cliente desde muchos hilos a la vez («Una sola instancia» del README): 200 llamadas simultáneas
        /// terminan bien, cada una con su pedido, y todas con la misma cabecera <c>Authorization</c>, que se resuelve
        /// en el primer pedido.
        /// </summary>
        [Fact]
        public async Task DoscientasLlamadasSimultaneasConUnSoloCliente()
        {
            const int llamadas = 200;
            var respuestas = Enumerable.Range(0, llamadas).Select(_ => TransporteFalso.Respuesta.Json(200, "{\"Total\":1}")).ToArray();
            var transporte = new TransporteFalso(respuestas);
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            using var largada = new ManualResetEventSlim(false);

            var tareas = Enumerable.Range(0, llamadas).Select(_ => Task.Run(async () =>
            {
                largada.Wait();
                return await cliente.Certificaciones.V1.StatsAsync();
            })).ToArray();
            largada.Set();
            var resultados = await Task.WhenAll(tareas);

            Assert.All(resultados, r => Assert.Equal(1, r.Total));
            Assert.Equal(llamadas, transporte.Pedidos.Count);
            var esperado = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("11111111-1:apikey-de-prueba"));
            Assert.Equal(new[] { esperado }, transporte.Pedidos.Select(p => p.Cabecera("Authorization")).Distinct());
            Assert.All(transporte.Pedidos, p => Assert.Single(p.Cabeceras, c => c.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)));
        }

        [Fact]
        public async Task UserAgentYAccept()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            await Enviar(cliente, "certificaciones_v1_stats", Stats);
            var pedido = Assert.Single(transporte.Pedidos);
            Assert.Equal("enrolamiento-dotnet/0.1.0", pedido.Cabecera("User-Agent"));
            Assert.Equal("application/json", pedido.Cabecera("Accept"));
            Assert.Null(pedido.Cabecera("Content-Type"));
        }

        [Fact]
        public async Task ContentTypeSoloConCuerpo()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            await Enviar(cliente, "portabilidad_v1_sesiones", new Dictionary<string, object?> { ["rut"] = "11111111-1" });
            var pedido = Assert.Single(transporte.Pedidos);
            Assert.Equal("application/json", pedido.Cabecera("Content-Type"));
            Assert.Equal("{\"rut\":\"11111111-1\"}", pedido.Cuerpo);
        }

        [Fact]
        public async Task UrlBaseDeOmision()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            await Enviar(cliente, "certificaciones_v1_stats", Stats);
            Assert.Equal("https://api.enrolamiento.cl/v1/certificaciones/stats", Assert.Single(transporte.Pedidos).Url);
        }

        [Theory]
        [InlineData("http://ejemplo.cl", "ejemplo.cl")]
        [InlineData("https://usuario:clave@ejemplo.cl", "ejemplo.cl")]
        [InlineData("https://usuario@ejemplo.cl", "ejemplo.cl")]
        [InlineData("https://ejemplo.cl?token=abc", "ejemplo.cl")]
        [InlineData("https://ejemplo.cl/#fragmento", "ejemplo.cl")]
        [InlineData("ftp://ejemplo.cl", "ejemplo.cl")]
        [InlineData("ejemplo.cl", "ejemplo.cl")]
        [InlineData("", "")]
        [InlineData("http://localhost.ejemplo.cl", "ejemplo.cl")]
        public async Task UrlBaseRechazadaSinCopiarla(string urlBase, string noDebeAparecer)
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.UrlBase = urlBase);
            var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => Enviar(cliente, "certificaciones_v1_stats", Stats));
            Assert.Empty(transporte.Pedidos);
            Assert.Contains("`UrlBase`", error.Message);
            if (noDebeAparecer != "") Assert.DoesNotContain(noDebeAparecer, error.Message);
            Assert.DoesNotContain("usuario", error.Message.Replace("`UrlBase`", ""));
        }

        [Theory]
        [InlineData("http://localhost:4010", "http://localhost:4010/v1/certificaciones/stats")]
        [InlineData("http://127.0.0.1:4010/", "http://127.0.0.1:4010/v1/certificaciones/stats")]
        [InlineData("http://[::1]:4010", "http://[::1]:4010/v1/certificaciones/stats")]
        [InlineData("https://sandbox.enrolamiento.cl", "https://sandbox.enrolamiento.cl/v1/certificaciones/stats")]
        [InlineData("https://ejemplo.cl/base/", "https://ejemplo.cl/base/v1/certificaciones/stats")]
        public async Task UrlBaseAceptada(string urlBase, string url)
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.UrlBase = urlBase);
            await Enviar(cliente, "certificaciones_v1_stats", Stats);
            Assert.Equal(url, Assert.Single(transporte.Pedidos).Url);
        }

        [Fact]
        public async Task HttpClientInyectadoConBaseAddressVaAUrlBase()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte) { BaseAddress = new Uri("https://otro.cl/") };
            using var cliente = Cliente(http);
            await Enviar(cliente, "certificaciones_v1_stats", Stats);
            Assert.Equal("https://api.enrolamiento.cl/v1/certificaciones/stats", Assert.Single(transporte.Pedidos).Url);
        }

        [Fact]
        public void DosClientesSinHttpClientCompartenElHandler()
        {
            using var uno = new ClienteEnrolamiento();
            using var otro = new ClienteEnrolamiento(new OpcionesCliente { Usuario = "u", Apikey = "k" });
            Assert.Same(ClienteEnrolamiento.HandlerCompartido, uno.Handler);
            Assert.Same(uno.Handler, otro.Handler);
            Assert.Equal(Timeout.InfiniteTimeSpan, uno.Http.Timeout);
        }

        [Fact]
        public async Task DisposeDeUnClientePropioNoLiberaElHandlerCompartido()
        {
            var propio = new ClienteEnrolamiento(new OpcionesCliente { Usuario = "u", Apikey = "k" });
            propio.Dispose();

            // Nada escucha en el puerto 1: un handler vivo intenta conectar y falla con HttpRequestException (conexión
            // rechazada); uno liberado lanzaría ObjectDisposedException. No necesita red.
            using var invocador = new HttpMessageInvoker(ClienteEnrolamiento.HandlerCompartido, disposeHandler: false);
            using var pedido = new HttpRequestMessage(HttpMethod.Get, "http://127.0.0.1:1/");
            await Assert.ThrowsAsync<HttpRequestException>(() => invocador.SendAsync(pedido, CancellationToken.None));
        }

        [Fact]
        public void ConHttpClientInyectadoLoUsa()
        {
            using var http = new HttpClient(TransporteFalso.Ok());
            using var cliente = Cliente(http);
            Assert.Same(http, cliente.Http);
        }

        [Fact]
        public async Task DisposeNoLiberaElHttpClientInyectado()
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(200, "{}"), TransporteFalso.Respuesta.Json(200, "{}"));
            using var http = new HttpClient(transporte);
            var cliente = Cliente(http);
            await Enviar(cliente, "certificaciones_v1_stats", Stats);
            cliente.Dispose();
            using var respuesta = await http.GetAsync("https://api.enrolamiento.cl/v1/certificaciones/stats");
            Assert.Equal(200, (int)respuesta.StatusCode);
            Assert.Equal(2, transporte.Pedidos.Count);
        }

        /// <summary>
        /// Decisión 5: todo lo que lanza el SDK hereda de <see cref="EnrolamientoError"/>, también llamar a un cliente
        /// liberado (no un <see cref="ObjectDisposedException"/>). El mensaje dice que el pedido no salió.
        /// </summary>
        [Fact]
        public async Task TrasDisposeLanzaErrorDeConexionLiberadoSinEnviar()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            var cliente = Cliente(http);
            cliente.Dispose();
            cliente.Dispose();
            var error = await Assert.ThrowsAsync<ErrorDeConexion>(() => Enviar(cliente, "certificaciones_v1_stats", Stats));
            var tipado = await Assert.ThrowsAsync<ErrorDeConexion>(() => cliente.Certificaciones.V1.StatsAsync());
            Assert.Empty(transporte.Pedidos);
            Assert.Equal(MotivoDeConexion.Liberado, error.Motivo);
            Assert.False(error.TiempoAgotado);
            Assert.Equal("certificaciones_v1_stats", error.Operacion);
            Assert.Equal(
                "certificaciones_v1_stats: el cliente ya estaba liberado (Dispose) y no se envió el pedido. Cree otro cliente.",
                error.Message);
            Assert.Equal(error.Message, tipado.Message);

            var propio = new ClienteEnrolamiento(new OpcionesCliente { Usuario = "u", Apikey = "k" });
            propio.Dispose();
            var delPropio = await Assert.ThrowsAsync<ErrorDeConexion>(() => Enviar(propio, "certificaciones_v1_stats", Stats));
            Assert.Equal(MotivoDeConexion.Liberado, delPropio.Motivo);
        }

        [Fact]
        public async Task RutaCodificadaComoEncodeUriComponent()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            await Enviar(cliente, "respaldos_v1_consultar", new Dictionary<string, object?> { ["id"] = "ñ !'()*~a/b?c#d%e" });
            Assert.Equal("/v1/respaldos/%C3%B1%20!'()*~a%2Fb%3Fc%23d%25e", Assert.Single(transporte.Pedidos).Ruta);
        }

        [Fact]
        public async Task QueryComoUrlSearchParams()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            await Enviar(cliente, "certificaciones_v1_buscar", new Dictionary<string, object?>
            {
                ["pagina"] = 1,
                ["cantidadPorPagina"] = 20L,
                ["RUT"] = "a b&c=d*ñ",
                ["Estado"] = null,
            });
            var pedido = Assert.Single(transporte.Pedidos);
            Assert.Equal("https://api.enrolamiento.cl/v1/certificaciones/buscar/1/20?RUT=a+b%26c%3Dd*%C3%B1", pedido.Url);
        }

        [Fact]
        public async Task ValoresDeTiposDelSdk()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            await Enviar(cliente, "caf_v1_descargar", new Dictionary<string, object?>
            {
                ["rut"] = "11111111-1",
                ["tipoDocumento"] = 33,
                ["cantidad"] = 10L,
                ["descargarCafAntiguos"] = true,
                ["ambiente"] = Enrolamiento.Ambiente.Produccion,
                ["Data"] = "ZGF0b3M=",
            });
            var pedido = Assert.Single(transporte.Pedidos);
            Assert.Equal("/v1/caf/11111111-1/descargar/33/10", pedido.Ruta);
            Assert.Equal("true", pedido.Query["descargarCafAntiguos"]);
            Assert.Equal("1", pedido.Query["ambiente"]);
            Assert.Equal("{\"Data\":\"ZGF0b3M=\"}", pedido.Cuerpo);
        }

        [Theory]
        [InlineData("0")]
        [InlineData(true)]
        [InlineData(2)]
        [InlineData(-1L)]
        [InlineData(0.5)]
        public async Task AmbienteInvalido(object ambiente)
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => Enviar(cliente, "caf_v1_listar",
                new Dictionary<string, object?> { ["rut"] = "11111111-1", ["tipoDocumento"] = 33, ["ambiente"] = ambiente }));
            Assert.Empty(transporte.Pedidos);
        }

        [Fact]
        public async Task AmbienteDelClienteFueraDelEnum()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = (Enrolamiento.Ambiente)2);
            var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => Enviar(cliente, "caf_v1_listar",
                new Dictionary<string, object?> { ["rut"] = "11111111-1", ["tipoDocumento"] = 33 }));
            Assert.Contains("number 2", error.Message);
            Assert.Empty(transporte.Pedidos);
        }

        [Fact]
        public async Task MensajeDeAmbienteFaltanteDiceDondeDefinirlo()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => Enviar(cliente, "caf_v1_listar",
                new Dictionary<string, object?> { ["rut"] = "11111111-1", ["tipoDocumento"] = 33 }));
            Assert.StartsWith("caf_v1_listar: falta `ambiente`.", error.Message);
            Assert.Contains("Ambiente.Homologacion", error.Message);
        }

        [Fact]
        public async Task ValorNullSeIgnoraComoClaveDesconocida()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            await Enviar(cliente, "certificaciones_v1_stats", new Dictionary<string, object?> { ["desconocida"] = null });
            Assert.Single(transporte.Pedidos);
        }

        [Fact]
        public async Task ClavesDesconocidasSinControlesYCortadas()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            var larga = new string('x', 50);
            var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => Enviar(cliente, "certificaciones_v1_stats",
                new Dictionary<string, object?> { ["a\nb"] = 1, [larga] = "valor-secreto" }));
            Assert.Equal(
                "certificaciones_v1_stats: la operación no recibe `ab`, `" + new string('x', 40) + "…`. No se envió nada: " +
                "los nombres distinguen mayúsculas y minúsculas.",
                error.Message);
        }

        [Fact]
        public async Task SugerenciaEntreVariasGanaLaPrimeraEnOrdenOrdinal()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            // `Estado` y `Estapa` están a una edición de `Estada`: gana `Estado`, la primera en orden ordinal.
            var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => Enviar(cliente, "certificaciones_v1_buscar",
                new Dictionary<string, object?> { ["pagina"] = 1, ["cantidadPorPagina"] = 1, ["Estada"] = 1 }));
            Assert.Contains("`Estada` (¿quiso decir `Estado`?)", error.Message);
        }

        [Theory]
        [InlineData("forzar\r\nX-Otra: 1")]
        [InlineData("forzarĀ")]
        public async Task CabeceraConCaracteresInvalidos(string valor)
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => Enviar(cliente, "caf_v1_descargar",
                new Dictionary<string, object?>
                {
                    ["rut"] = "11111111-1", ["tipoDocumento"] = 33, ["cantidad"] = 1, ["ambiente"] = 0, ["consultarSii"] = valor,
                }));
            Assert.DoesNotContain("forzar", error.Message);
            Assert.Empty(transporte.Pedidos);
        }

        [Fact]
        public async Task CabeceraQueNoEsTexto()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => Enviar(cliente, "caf_v1_descargar",
                new Dictionary<string, object?>
                {
                    ["rut"] = "11111111-1", ["tipoDocumento"] = 33, ["cantidad"] = 1, ["ambiente"] = 0, ["consultarSii"] = true,
                }));
            Assert.Contains("`consultarSii` (va en una cabecera) debe ser un texto", error.Message);
        }

        [Fact]
        public async Task CabecerasDelClienteYDeLaLlamada()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Cabeceras = new Dictionary<string, string> { ["X-Uno"] = "cliente", ["X-Dos"] = "cliente" });
            await Enviar(cliente, "certificaciones_v1_stats", Stats,
                new OpcionesLlamada { Cabeceras = new Dictionary<string, string> { ["x-dos"] = "llamada", ["Authorization"] = "otra" } });
            var pedido = Assert.Single(transporte.Pedidos);
            Assert.Equal("cliente", pedido.Cabecera("X-Uno"));
            Assert.Equal("llamada", pedido.Cabecera("X-Dos"));
            Assert.StartsWith("Basic ", pedido.Cabecera("Authorization"));
        }

        [Theory]
        [InlineData("X Malo")]
        [InlineData("")]
        [InlineData("X-Ñ")]
        public async Task NombreDeCabeceraInvalido(string nombre)
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => Enviar(cliente, "certificaciones_v1_stats", Stats,
                new OpcionesLlamada { Cabeceras = new Dictionary<string, string> { [nombre] = "v" } }));
            Assert.Empty(transporte.Pedidos);
        }

        [Theory]
        [InlineData(0, null, null)]
        [InlineData(null, 11, null)]
        [InlineData(null, -1, null)]
        [InlineData(null, null, -1)]
        public async Task OpcionesFueraDeRango(int? timeoutMs, int? maxReintentos, int? esperaMaximaMs)
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.EsperaMaximaMs = esperaMaximaMs);
            await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => Enviar(cliente, "certificaciones_v1_stats", Stats,
                new OpcionesLlamada { TimeoutMs = timeoutMs, MaxReintentos = maxReintentos }));
            Assert.Empty(transporte.Pedidos);
        }

        [Fact]
        public async Task RespuestaCruda()
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Con(201, "{\"a\":1}",
                new Dictionary<string, string> { ["Content-Type"] = "application/json", ["X-Request-Id"] = "abc" }));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            var respuesta = await Enviar(cliente, "certificaciones_v1_stats", Stats);
            Assert.Equal(201, respuesta.Status);
            Assert.Equal("{\"a\":1}", respuesta.Cuerpo);
            Assert.Equal("abc", respuesta.Cabeceras["x-request-id"]);
            Assert.Equal("abc", respuesta.Cabeceras["X-Request-Id"]);
            Assert.Equal("application/json", respuesta.Cabeceras["content-type"]);
        }

        [Fact]
        public async Task FallaDeRedEsErrorDeConexion()
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.FallaDeRed());
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.MaxReintentos = 0);
            var error = await Assert.ThrowsAsync<ErrorDeConexion>(() => Enviar(cliente, "certificaciones_v1_stats", Stats));
            Assert.Equal("certificaciones_v1_stats", error.Operacion);
            Assert.False(error.TiempoAgotado);
            Assert.Single(transporte.Pedidos);
        }

        [Fact]
        public async Task ParametroDeRutaQueNoSeConvierte()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => Enviar(cliente, "certificaciones_v1_consultar",
                Consultar(new object())));
            Assert.Contains("`rut`", error.Message);
            Assert.Empty(transporte.Pedidos);
        }

        [Fact]
        public async Task SurrogateSueltoEnLaRutaEsErrorDeConfiguracion()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => Enviar(cliente, "certificaciones_v1_consultar", Consultar("a\uD800b")));
            Assert.Empty(transporte.Pedidos);
        }
    }

    /// <summary>Las credenciales del entorno (decisión 8). Cambian variables del proceso: van sin paralelismo.</summary>
    [Collection(EnvironmentCollection.Nombre)]
    public class CredencialesDelEntornoTests
    {
        private const string Usuario = "ENROLAMIENTO_USUARIO";
        private const string Apikey = "ENROLAMIENTO_APIKEY";

        [Fact]
        public async Task SeLeenEnElPrimerPedidoNoAlCrearElCliente()
        {
            var antes = (Environment.GetEnvironmentVariable(Usuario), Environment.GetEnvironmentVariable(Apikey));
            try
            {
                Environment.SetEnvironmentVariable(Usuario, null);
                Environment.SetEnvironmentVariable(Apikey, null);
                var transporte = TransporteFalso.Ok();
                using var http = new HttpClient(transporte);
                using var cliente = new ClienteEnrolamiento(new OpcionesCliente { HttpClient = http });

                Environment.SetEnvironmentVariable(Usuario, "22222222-2");
                Environment.SetEnvironmentVariable(Apikey, "apikey-del-entorno");
                await cliente.EnviarAsync("certificaciones_v1_stats", new Dictionary<string, object?>(), null, CancellationToken.None);

                var esperado = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("22222222-2:apikey-del-entorno"));
                Assert.Equal(esperado, Assert.Single(transporte.Pedidos).Cabecera("Authorization"));
            }
            finally
            {
                Environment.SetEnvironmentVariable(Usuario, antes.Item1);
                Environment.SetEnvironmentVariable(Apikey, antes.Item2);
            }
        }

        [Fact]
        public async Task SinCredencialesEsErrorDeConfiguracionSinEnviar()
        {
            var antes = (Environment.GetEnvironmentVariable(Usuario), Environment.GetEnvironmentVariable(Apikey));
            try
            {
                Environment.SetEnvironmentVariable(Usuario, null);
                Environment.SetEnvironmentVariable(Apikey, null);
                var transporte = TransporteFalso.Ok();
                using var http = new HttpClient(transporte);
                using var cliente = new ClienteEnrolamiento(new OpcionesCliente { Usuario = "11111111-1", HttpClient = http });
                var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() =>
                    cliente.EnviarAsync("certificaciones_v1_stats", new Dictionary<string, object?>(), null, CancellationToken.None));
                Assert.Contains("ENROLAMIENTO_APIKEY", error.Message);
                Assert.DoesNotContain("11111111-1", error.Message);
                Assert.Empty(transporte.Pedidos);
            }
            finally
            {
                Environment.SetEnvironmentVariable(Usuario, antes.Item1);
                Environment.SetEnvironmentVariable(Apikey, antes.Item2);
            }
        }

        [Fact]
        public async Task LasDeLasOpcionesGananAlEntorno()
        {
            var antes = (Environment.GetEnvironmentVariable(Usuario), Environment.GetEnvironmentVariable(Apikey));
            try
            {
                Environment.SetEnvironmentVariable(Usuario, "22222222-2");
                Environment.SetEnvironmentVariable(Apikey, "apikey-del-entorno");
                var transporte = TransporteFalso.Ok();
                using var http = new HttpClient(transporte);
                using var cliente = new ClienteEnrolamiento(new OpcionesCliente { Usuario = "11111111-1", Apikey = "propia", HttpClient = http });
                await cliente.EnviarAsync("certificaciones_v1_stats", new Dictionary<string, object?>(), null, CancellationToken.None);
                var esperado = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("11111111-1:propia"));
                Assert.Equal(esperado, Assert.Single(transporte.Pedidos).Cabecera("Authorization"));
            }
            finally
            {
                Environment.SetEnvironmentVariable(Usuario, antes.Item1);
                Environment.SetEnvironmentVariable(Apikey, antes.Item2);
            }
        }
    }
}
