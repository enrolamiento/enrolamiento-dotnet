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

            Assert.All(resultados, r => Assert.Equal(1, r!.Total));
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
            Assert.Equal("enrolamiento-dotnet/0.2.0", pedido.Cabecera("User-Agent"));
            Assert.Equal("application/json", pedido.Cabecera("Accept"));
            Assert.Null(pedido.Cabecera("Content-Type"));
        }

        // --- El User-Agent del integrador va detrás del del SDK (sdk-conformance, GUIDELINES §11) ---

        private static string UserAgentDelSdk => "enrolamiento-dotnet/" + ClienteEnrolamiento.VERSION;

        private static async Task<string?> UserAgentEnviado(IDictionary<string, string>? delCliente, IDictionary<string, string>? deLaLlamada)
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Cabeceras = delCliente);
            await Enviar(cliente, "certificaciones_v1_stats", Stats, deLaLlamada is null ? null : new OpcionesLlamada { Cabeceras = deLaLlamada });
            var pedido = Assert.Single(transporte.Pedidos);
            Assert.Single(pedido.Cabeceras, c => c.Key.Equals("User-Agent", StringComparison.OrdinalIgnoreCase));
            return pedido.Cabecera("User-Agent");
        }

        [Fact]
        public async Task ElUserAgentDelClienteVaDetrasDelDelSdk()
        {
            Assert.Equal(UserAgentDelSdk + " mi-erp/2.3",
                await UserAgentEnviado(new Dictionary<string, string> { ["User-Agent"] = "mi-erp/2.3" }, null));
        }

        [Fact]
        public async Task ElUserAgentDeLaLlamadaGanaAlDelClienteSinImportarMayusculas()
        {
            Assert.Equal(UserAgentDelSdk + " llamada/2.0 (soporte@ejemplo.cl)", await UserAgentEnviado(
                new Dictionary<string, string> { ["User-Agent"] = "cliente/1.0" },
                new Dictionary<string, string> { ["uSER-aGENT"] = "llamada/2.0 (soporte@ejemplo.cl)" }));
        }

        [Theory]
        [InlineData(" \t mi-erp/2.3 \t", " mi-erp/2.3")]
        [InlineData("mi-erp/2.3\t", " mi-erp/2.3")]
        [InlineData("", "")]
        [InlineData("   ", "")]
        [InlineData("\t", "")]
        public async Task ElUserAgentDelIntegradorSinElBlancoDeLosExtremos(string delIntegrador, string detras)
        {
            Assert.Equal(UserAgentDelSdk + detras,
                await UserAgentEnviado(new Dictionary<string, string> { ["User-Agent"] = delIntegrador }, null));
        }

        [Fact]
        public async Task UnUserAgentNullEnLaLlamadaDejaElDelCliente()
        {
            Assert.Equal(UserAgentDelSdk + " mi-erp/2.3", await UserAgentEnviado(
                new Dictionary<string, string> { ["User-Agent"] = "mi-erp/2.3" },
                new Dictionary<string, string> { ["User-Agent"] = null! }));
        }

        [Theory]
        [InlineData("mi-erp/2.3\r\nX-Inyectada: 1")]
        [InlineData("mi-erp\n2.3")]
        [InlineData("mi-erp\u00002.3")]
        [InlineData("mi-erp\u007F2.3")]
        [InlineData("mi-erp \u20AC")]
        public async Task UnUserAgentConControlesOFueraDeLatin1NoSeEnvia(string valor)
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Cabeceras = new Dictionary<string, string> { ["User-Agent"] = valor });
            var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => Enviar(cliente, "certificaciones_v1_stats", Stats));
            Assert.Empty(transporte.Pedidos);
            Assert.DoesNotContain("mi-erp", error.Message);
        }

        /// <summary>
        /// Los bytes de las cabeceras que escribe HttpClient en el socket (hasta la línea vacía), contra un servidor local
        /// que responde <c>200 {}</c>. No sale a la red.
        /// </summary>
        private static async Task<byte[]> CabecerasEnElSocket(
            Action<OpcionesCliente> ajustar, string operacion, Dictionary<string, object?> parametros)
        {
            var servidor = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
            servidor.Start();
            try
            {
                var opciones = new OpcionesCliente
                {
                    Usuario = "11111111-1",
                    Apikey = "apikey-de-prueba",
                    UrlBase = "http://127.0.0.1:" + ((System.Net.IPEndPoint)servidor.LocalEndpoint).Port,
                    MaxReintentos = 0,
                };
                ajustar(opciones);
                using var cliente = new ClienteEnrolamiento(opciones);
                var aceptada = servidor.AcceptTcpClientAsync();
                var pedido = Enviar(cliente, operacion, parametros);
                var primero = await Task.WhenAny(aceptada, pedido, Task.Delay(TimeSpan.FromSeconds(10)));
                if (primero == pedido) await pedido;
                Assert.True(primero == aceptada, "El servidor local no recibió la conexión.");
                using var conexion = await aceptada;
                var flujo = conexion.GetStream();
                var leido = new List<byte>();
                var bufer = new byte[4096];
                while (!TerminaLaCabecera(leido))
                {
                    var n = await flujo.ReadAsync(bufer, 0, bufer.Length);
                    if (n == 0) break;
                    leido.AddRange(bufer.Take(n));
                }
                var respuesta = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}");
                await flujo.WriteAsync(respuesta, 0, respuesta.Length);
                await pedido;
                var fin = IndiceDeLineaVacia(leido);
                return leido.Take(fin < 0 ? leido.Count : fin).ToArray();
            }
            finally
            {
                servidor.Stop();
            }
        }

        private static int IndiceDeLineaVacia(List<byte> bytes)
        {
            for (var i = 0; i + 3 < bytes.Count; i++)
            {
                if (bytes[i] == '\r' && bytes[i + 1] == '\n' && bytes[i + 2] == '\r' && bytes[i + 3] == '\n') return i;
            }
            return -1;
        }

        private static bool TerminaLaCabecera(List<byte> bytes) => IndiceDeLineaVacia(bytes) >= 0;

        /// <summary>Las líneas de cabecera leídas byte a byte como Latin-1: cada byte es un carácter, sin decodificar UTF-8.</summary>
        private static string[] LineasEnLatin1(byte[] bytes) =>
            new string(bytes.Select(b => (char)b).ToArray()).Split(new[] { "\r\n" }, StringSplitOptions.None);

        [Fact]
        public async Task ElUserAgentVaAsiEnElPedidoReal()
        {
            // Lo que escribe HttpClient en el socket, no lo que devuelve HttpHeaders: los productos van separados por un
            // espacio, sin coma.
            var bytes = await CabecerasEnElSocket(
                o => o.Cabeceras = new Dictionary<string, string> { ["User-Agent"] = "mi-erp/2.3 (soporte@ejemplo.cl)" },
                "certificaciones_v1_stats", Stats);
            var userAgent = Assert.Single(LineasEnLatin1(bytes), l => l.StartsWith("User-Agent:", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("User-Agent: " + UserAgentDelSdk + " mi-erp/2.3 (soporte@ejemplo.cl)", userAgent);
        }

        /// <summary>
        /// Un carácter de U+0080 a U+00FF en un valor de cabecera va como un byte en Latin-1 (sdk-conformance, GUIDELINES
        /// §11): <c>ñ</c> es 0xF1, no los dos bytes de UTF-8 (C3 B1). Vale para las <c>Cabeceras</c> y para un parámetro
        /// de cabecera.
        /// </summary>
        [Fact]
        public async Task UnCaracterDeLatin1EnUnaCabeceraVaComoUnByte()
        {
            var parametros = CafDescargar();
            parametros["consultarSii"] = "año\u00FF";
            var bytes = await CabecerasEnElSocket(
                o => o.Cabeceras = new Dictionary<string, string> { ["X-Traza"] = "niño\u00A0é" },
                "caf_v1_descargar", parametros);

            var lineas = LineasEnLatin1(bytes);
            Assert.Contains("X-Traza: ni\u00F1o\u00A0\u00E9", lineas);
            Assert.Contains("X-Consultar-Sii: a\u00F1o\u00FF", lineas);
            Assert.DoesNotContain((byte)0xC3, bytes);
        }

        // --- null es ausente en la query, en una cabecera y en ambiente (sdk-conformance, GUIDELINES §3) ---

        private static object Nulo() => System.Text.Json.JsonDocument.Parse("null").RootElement.Clone();

        [Fact]
        public async Task UnNullDeJsonEnUnParametroDeCabeceraNoSeEnvia()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            var parametros = CafDescargar();
            parametros["consultarSii"] = Nulo();
            parametros["ultimoFolio"] = Nulo();
            await Enviar(cliente, "caf_v1_descargar", parametros);
            var pedido = Assert.Single(transporte.Pedidos);
            Assert.Null(pedido.Cabecera("X-Consultar-Sii"));
            Assert.False(pedido.Query.ContainsKey("ultimoFolio"));
        }

        [Fact]
        public async Task UnNullDeJsonEnAmbienteTomaElDelCliente()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = Ambiente.Produccion);
            var parametros = CafDescargar();
            parametros["ambiente"] = Nulo();
            await Enviar(cliente, "caf_v1_descargar", parametros);
            Assert.Equal("1", Assert.Single(transporte.Pedidos).Query["ambiente"]);
        }

        [Fact]
        public async Task UnNullDeJsonEnAmbienteSinElDelClienteEsQueFalta()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            var parametros = CafDescargar();
            parametros["ambiente"] = Nulo();
            var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => Enviar(cliente, "caf_v1_descargar", parametros));
            Assert.Contains("falta `ambiente`", error.Message);
            Assert.Empty(transporte.Pedidos);
        }

        [Fact]
        public async Task UnNullDeJsonEnAmbienteDeUnaOperacionSinAmbienteSigueSiendoDesconocido()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = Ambiente.Homologacion);
            var parametros = Consultar("11111111-1");
            parametros["ambiente"] = Nulo();
            var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => Enviar(cliente, "certificaciones_v1_consultar", parametros));
            Assert.Contains("la operación no recibe `ambiente`", error.Message);
            Assert.Empty(transporte.Pedidos);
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

        // ---- Un 2xx que no es JSON (sdk-conformance, GUIDELINES §5 «Un 2xx que no es JSON») ----

        /// <summary>El texto fijo «2xx no JSON» de GUIDELINES §5 «Los textos fijos»: exacto.</summary>
        internal const string NoJson2xx =
            "La API respondió con éxito (status 2xx), pero con un cuerpo que no es JSON. La operación pudo realizarse: " +
            "verifique su resultado antes de repetirla, porque repetirla podría hacerla dos veces (por ejemplo, timbrar " +
            "folios otra vez). El SDK no la reintenta. La respuesta completa está en el error.";

        private static Dictionary<string, object?> CafDescargar() => new Dictionary<string, object?>
        {
            ["rut"] = "1-9",
            ["tipoDocumento"] = 33,
            ["cantidad"] = 10,
            ["ambiente"] = Ambiente.Homologacion,
            ["Data"] = "cert",
            ["Contrasenna"] = "pw",
        };

        /// <summary>Pide <c>caf_v1_descargar</c> contra una sola respuesta programada, con los reintentos por omisión.</summary>
        private static async Task<(RespuestaCruda? Respuesta, ErrorDeApi? Error, int Pedidos)> Descargar(TransporteFalso.Respuesta respuesta)
        {
            var transporte = new TransporteFalso(respuesta);
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            try
            {
                return (await Enviar(cliente, "caf_v1_descargar", CafDescargar()), null, transporte.Pedidos.Count);
            }
            catch (ErrorDeApi error)
            {
                return (null, error, transporte.Pedidos.Count);
            }
        }

        private static Task<(RespuestaCruda? Respuesta, ErrorDeApi? Error, int Pedidos)> Descargar(string cuerpo, int status = 200) =>
            Descargar(TransporteFalso.Respuesta.Con(status, cuerpo));

        /// <summary>El error de un 2xx que no es JSON: la clase base, sin código, con la respuesta completa.</summary>
        private static void EsErrorDe2xxNoJson(ErrorDeApi? error, int status, string cuerpo)
        {
            Assert.NotNull(error);
            Assert.Equal(typeof(ErrorDeApi), error!.GetType());
            Assert.Equal("caf_v1_descargar", error.Operacion);
            Assert.Equal(status, error.Status);
            Assert.Null(error.Codigo);
            Assert.Null(error.Subcodigo);
            Assert.Null(error.Reintentable);
            Assert.Equal(NoJson2xx, error.Mensaje);
            Assert.Equal("caf_v1_descargar (HTTP " + status + "): " + NoJson2xx, error.Message);
            Assert.Equal("https://developers.enrolamiento.cl/docs/errores-y-reintentos/", error.UrlDeAyuda);
            Assert.Equal(cuerpo, error.Cuerpo);
            Assert.Null(error.InnerException);
        }

        [Fact]
        public async Task Un200HtmlEnCafDescargarEsErrorDeApiDeLaClaseBaseConElCuerpoIntacto()
        {
            const string cuerpo = "<html><body>Request Rejected</body></html>";
            var (_, error, pedidos) = await Descargar(TransporteFalso.Respuesta.Con(200, cuerpo,
                new Dictionary<string, string> { ["Content-Type"] = "text/html" }));
            EsErrorDe2xxNoJson(error, 200, cuerpo);
            Assert.Equal("text/html", error!.Cabeceras["Content-Type"]);
            Assert.Equal(1, pedidos);
        }

        [Fact]
        public async Task Un200ConJsonCortadoLanzaLoMismo()
        {
            var (_, error, _) = await Descargar("{\"a\":");
            EsErrorDe2xxNoJson(error, 200, "{\"a\":");
        }

        [Fact]
        public async Task ElStatusDelErrorEsEl2xxRecibido()
        {
            var (_, error, _) = await Descargar("ok", 201);
            EsErrorDe2xxNoJson(error, 201, "ok");
        }

        [Theory]
        [InlineData("\"texto\"")]
        [InlineData("true")]
        [InlineData("null")]
        [InlineData("42")]
        [InlineData(" \r\n\t{\"a\":[1,{\"b\":null}]}\n ")]
        public async Task UnJsonCompletoEsExito(string cuerpo)
        {
            var (respuesta, error, _) = await Descargar(cuerpo);
            Assert.Null(error);
            Assert.Equal(cuerpo, respuesta!.Cuerpo);
        }

        [Theory]
        [InlineData("", 200)]
        [InlineData("  \n", 200)]
        [InlineData("\uFEFF", 200)]
        [InlineData("\uFEFF \t\r\n", 200)]
        [InlineData("", 204)]
        public async Task UnCuerpoVacioEnBlancoOConSoloUnBomEsSinDatos(string cuerpo, int status)
        {
            var (respuesta, error, _) = await Descargar(cuerpo, status);
            Assert.Null(error);
            Assert.Equal(status, respuesta!.Status);
            Assert.Equal(cuerpo, respuesta.Cuerpo);
        }

        [Fact]
        public async Task UnBomAlComienzoSeIgnoraYElJsonSeLeeIgual()
        {
            var (respuesta, error, _) = await Descargar("\uFEFF{\"folios\":[1,2]}");
            Assert.Null(error);
            Assert.Equal("\uFEFF{\"folios\":[1,2]}", respuesta!.Cuerpo);
        }

        [Theory]
        // Solo se ignora un BOM, y U+00A0, NUL y U+2003 no son blanco de JSON.
        [InlineData("\uFEFF\uFEFF{}")]
        [InlineData("\u00A0{}")]
        [InlineData("{}\u00A0")]
        [InlineData("\u00A0")]
        [InlineData("\0")]
        [InlineData("\u2003")]
        [InlineData("{} {}")]
        [InlineData("texto")]
        [InlineData("[1,]")]
        [InlineData("{\"a\":1,}")]
        [InlineData("/* x */ {}")]
        [InlineData("\uFEFF<html></html>")]
        public async Task UnCuerpoQueNoEsJsonLanzaErrorDeApiConElCuerpoCompletoBomIncluido(string cuerpo)
        {
            var (_, error, pedidos) = await Descargar(cuerpo);
            EsErrorDe2xxNoJson(error, 200, cuerpo);
            Assert.Equal(1, pedidos);
        }

        [Fact]
        public async Task ElCuerpoDeUnErrorNoDosxxConservaSuBom()
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Con(500, "\uFEFFUKN:falló",
                new Dictionary<string, string> { ["X-Codigo-Error"] = "UKN" }));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.MaxReintentos = 0);
            var error = await Assert.ThrowsAsync<ErrorDeNegocio>(() => Enviar(cliente, "certificaciones_v1_stats", Stats));
            Assert.Equal("UKN", error.Codigo);
            Assert.Equal("\uFEFFUKN:falló", error.Cuerpo);
            Assert.Equal("\uFEFFUKN:falló", error.Mensaje);
        }

        [Fact]
        public async Task UnByteQueNoEsUtf8ValidoSeLeeComoU_FFFD()
        {
            var (respuesta, error, _) = await Descargar(TransporteFalso.Respuesta.ConBytes(200, new byte[] { 0x22, 0x61, 0xFF, 0x22 }));
            Assert.Null(error);
            Assert.Equal("\"a\uFFFD\"", respuesta!.Cuerpo);
            var (_, conError, _) = await Descargar(TransporteFalso.Respuesta.ConBytes(200, new byte[] { 0x3C, 0xFF, 0x3E }));
            EsErrorDe2xxNoJson(conError, 200, "<\uFFFD>");
        }

        [Fact]
        public async Task UnDocumentoDe64NivelesDeAnidacionSeLee()
        {
            var cuerpo = new string('[', 64) + new string(']', 64);
            var (respuesta, error, _) = await Descargar(cuerpo);
            Assert.Null(error);
            Assert.Equal(cuerpo, respuesta!.Cuerpo);
        }

        [Fact]
        public void ElCuerpoSeLeeComoUtf8SinQuitarElBom()
        {
            // ReadAsStringAsync y Encoding.UTF8.GetString con preámbulo quitarían el BOM; el error tiene que conservarlo.
            Assert.Equal("\uFEFF{}", Pedido.LeerTexto(new byte[] { 0xEF, 0xBB, 0xBF, 0x7B, 0x7D }));
            Assert.Equal("\uFEFF\uFEFF", Pedido.LeerTexto(new byte[] { 0xEF, 0xBB, 0xBF, 0xEF, 0xBB, 0xBF }));
            Assert.Equal("a\uFFFDb", Pedido.LeerTexto(new byte[] { 0x61, 0xC3, 0x62 }));
            Assert.Equal("", Pedido.LeerTexto(Array.Empty<byte>()));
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
