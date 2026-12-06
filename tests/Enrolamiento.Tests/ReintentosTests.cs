using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Enrolamiento.Tests.Fakes;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// Reintentos (decisión 4) y lectura de la respuesta: tiempos de espera, cancelación, esperas entre intentos,
    /// <c>Retry-After</c> y un 2xx que no es JSON.
    /// </summary>
    public class ReintentosTests
    {
        private static readonly Dictionary<string, object?> Consultar = new Dictionary<string, object?> { ["rut"] = "11111111-1" };

        private static Dictionary<string, object?> Descargar() => new Dictionary<string, object?>
        {
            ["rut"] = "11111111-1",
            ["tipoDocumento"] = 33,
            ["cantidad"] = 10,
            ["Data"] = "cGZ4LWRlLXBydWViYQ==",
            ["Contrasenna"] = "clave-de-prueba",
            ["ambiente"] = Ambiente.Homologacion,
        };

        /// <summary>Un cliente sobre <paramref name="http"/> cuya espera no espera y anota cuánto pidió esperar.</summary>
        private static ClienteEnrolamiento Cliente(HttpClient http, List<int>? esperas = null, Action<OpcionesCliente>? ajustar = null)
        {
            var opciones = new OpcionesCliente { Usuario = "11111111-1", Apikey = "apikey-de-prueba", HttpClient = http };
            ajustar?.Invoke(opciones);
            var cliente = new ClienteEnrolamiento(opciones);
            cliente.Esperar = (ms, _) =>
            {
                esperas?.Add(ms);
                return Task.CompletedTask;
            };
            cliente.Azar = () => 0.5;
            return cliente;
        }

        private static Task<RespuestaCruda> Enviar(ClienteEnrolamiento cliente, string operacion, Dictionary<string, object?> parametros,
            OpcionesLlamada? opciones = null, CancellationToken ct = default) =>
            cliente.EnviarAsync(operacion, parametros, opciones, ct);

        private static TransporteFalso.Respuesta ConCabeceras(int status, string cuerpo, params (string Nombre, string Valor)[] cabeceras) =>
            TransporteFalso.Respuesta.Con(status, cuerpo, cabeceras.ToDictionary(c => c.Nombre, c => c.Valor));

        // ---- Tiempo de espera y cancelación (Review Focus 4) ----

        [Fact]
        public async Task TimeoutDelHttpClientInyectadoEsTiempoAgotadoYNoSeRepiteEnCafDescargar()
        {
            // El Timeout real del HttpClient (en .NET 8, TaskCanceledException con una TimeoutException adentro; en
            // .NET Framework, su CancelAfter). El transporte no responde nunca: solo el Timeout termina el intento, así
            // que no hay carrera con una respuesta.
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Colgar(), TransporteFalso.Respuesta.Colgar());
            using var http = new HttpClient(transporte) { Timeout = TimeSpan.FromMilliseconds(50) };
            using var cliente = Cliente(http);
            var error = await Assert.ThrowsAsync<ErrorDeConexion>(() => Enviar(cliente, "caf_v1_descargar", Descargar()));
            Assert.True(error.TiempoAgotado);
            Assert.Equal("caf_v1_descargar", error.Operacion);
            Assert.Single(transporte.Pedidos);
        }

        [Fact]
        public async Task CancelPendingRequestsDelHttpClientInyectadoEsTiempoAgotadoYNoSeRepiteEnCafDescargar()
        {
            // CancelPendingRequests cancela el token que el HttpClient le pasa a su handler, enlazado al del SDK, sin que
            // quien llama haya cancelado: el transporte lo llama al recibir el pedido, sin temporizadores.
            HttpClient? http = null;
            var transporte = new TransporteFalso(
                TransporteFalso.Respuesta.Colgar(() => http!.CancelPendingRequests()),
                TransporteFalso.Respuesta.Colgar(() => http!.CancelPendingRequests()));
            using var inyectado = new HttpClient(transporte);
            http = inyectado;
            using var cliente = Cliente(inyectado);
            var error = await Assert.ThrowsAsync<ErrorDeConexion>(() => Enviar(cliente, "caf_v1_descargar", Descargar()));
            Assert.True(error.TiempoAgotado);
            Assert.Equal("caf_v1_descargar", error.Operacion);
            Assert.Single(transporte.Pedidos);
        }

        [Fact]
        public async Task TimeoutDelSdkEnUnaIdempotenteSeRepiteHastaMaxReintentos()
        {
            // El tiempo por intento del SDK es lo que se prueba, así que es un temporizador de verdad; el transporte no
            // responde nunca, así que solo ese temporizador puede terminar cada intento.
            var transporte = new TransporteFalso(Enumerable.Range(0, 4).Select(_ => TransporteFalso.Respuesta.Colgar()).ToArray());
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, ajustar: o => o.TimeoutMs = 50);
            var error = await Assert.ThrowsAsync<ErrorDeConexion>(() => Enviar(cliente, "certificaciones_v1_consultar", Consultar));
            Assert.True(error.TiempoAgotado);
            Assert.Equal(3, transporte.Pedidos.Count);
        }

        [Fact]
        public async Task CancelarQuienLlamaEsErrorDeConexionSinTiempoAgotadoYNoSeRepite()
        {
            using var cancelar = new CancellationTokenSource();
            // Quien llama cancela cuando el pedido ya está en curso: el transporte lo hace al recibirlo.
            var transporte = new TransporteFalso(
                TransporteFalso.Respuesta.Colgar(() => cancelar.Cancel()),
                TransporteFalso.Respuesta.Colgar(() => cancelar.Cancel()));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            var error = await Assert.ThrowsAsync<ErrorDeConexion>(
                () => Enviar(cliente, "certificaciones_v1_consultar", Consultar, ct: cancelar.Token));
            Assert.False(error.TiempoAgotado);
            Assert.Single(transporte.Pedidos);
            Assert.IsAssignableFrom<OperationCanceledException>(error.InnerException);
            // El pedido ya salió: la API pudo recibirlo.
            Assert.Equal(
                "certificaciones_v1_consultar: se canceló el pedido con el CancellationToken de la llamada y no se " +
                "reintentó. La API pudo recibirlo: consulte su estado antes de repetirlo.",
                error.Message);
        }

        [Fact]
        public async Task UnTokenYaCanceladoNoEnviaNada()
        {
            // El transporte respondería al instante y sin mirar el token: el HttpClient de .NET Framework devuelve esa
            // respuesta aunque el token esté cancelado, y el de .NET 8 lanza recién después de enviar. El SDK no envía.
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(200, "{}"));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            using var cancelar = new CancellationTokenSource();
            cancelar.Cancel();
            var error = await Assert.ThrowsAsync<ErrorDeConexion>(
                () => Enviar(cliente, "caf_v1_descargar", Descargar(), ct: cancelar.Token));
            Assert.False(error.TiempoAgotado);
            Assert.Equal(MotivoDeConexion.Cancelado, error.Motivo);
            // Nada salió: el mensaje no dice que la API pudo recibirlo (como ClienteYaLiberado).
            Assert.Equal(
                "caf_v1_descargar: se canceló la llamada con el CancellationToken antes de enviar el pedido: no se envió nada.",
                error.Message);
            Assert.IsAssignableFrom<OperationCanceledException>(error.InnerException);
            Assert.Empty(transporte.Pedidos);
        }

        [Fact]
        public async Task CancelarDuranteLaEsperaEntreIntentosNoSeRepite()
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.FallaDeRed(), TransporteFalso.Respuesta.Json(200, "{}"));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            using var cancelar = new CancellationTokenSource();
            cliente.Esperar = (ms, ct) =>
            {
                cancelar.Cancel();
                return Task.Delay(ms, ct);
            };
            var error = await Assert.ThrowsAsync<ErrorDeConexion>(
                () => Enviar(cliente, "certificaciones_v1_consultar", Consultar, ct: cancelar.Token));
            Assert.False(error.TiempoAgotado);
            // Un intento anterior ya salió: conserva el aviso de que la API pudo recibirlo.
            Assert.Contains("se canceló el pedido", error.Message);
            Assert.Contains("La API pudo recibirlo", error.Message);
            Assert.Single(transporte.Pedidos);
        }

        [Fact]
        public async Task UnaFallaDeRedSinCancelarConservaSuMensaje()
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.FallaDeRed());
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            var error = await Assert.ThrowsAsync<ErrorDeConexion>(() => Enviar(cliente, "caf_v1_descargar", Descargar()));
            Assert.False(error.TiempoAgotado);
            Assert.Equal("caf_v1_descargar: falló la conexión con la API y no llegó respuesta. La API pudo recibirlo: consulte su estado antes de repetirlo.", error.Message);
            Assert.IsType<HttpRequestException>(error.InnerException);
        }

        [Fact]
        public async Task DisposeConUnPedidoEnCursoNoDiceTiempoAgotado()
        {
            // Un servidor local que acepta la conexión y nunca responde: el pedido queda en curso. No sale a la red.
            // Cada espera tiene tope: si el pedido falla antes de conectar (validación, proxy, firewall) o el Dispose no
            // lo corta, la prueba falla con el motivo en vez de colgarse.
            var tope = TimeSpan.FromSeconds(10);
            var servidor = new TcpListener(IPAddress.Loopback, 0);
            servidor.Start();
            var cliente = new ClienteEnrolamiento(new OpcionesCliente
            {
                Usuario = "11111111-1",
                Apikey = "apikey-de-prueba",
                UrlBase = "http://127.0.0.1:" + ((IPEndPoint)servidor.LocalEndpoint).Port,
                MaxReintentos = 0,
            });
            TcpClient? conexion = null;
            try
            {
                var aceptada = servidor.AcceptTcpClientAsync();
                var pedido = Enviar(cliente, "certificaciones_v1_consultar", Consultar);
                var primero = await Task.WhenAny(aceptada, pedido, Task.Delay(tope));
                if (primero == pedido)
                {
                    string motivo;
                    try
                    {
                        motivo = "respondió con status " + (await pedido).Status;
                    }
                    catch (Exception excepcion)
                    {
                        motivo = excepcion.ToString();
                    }
                    Assert.Fail("El pedido terminó antes de conectar con el servidor local: " + motivo);
                }
                Assert.True(primero == aceptada, "El servidor local no recibió la conexión en " + tope.TotalSeconds + " s.");
                conexion = await aceptada;

                cliente.Dispose();
                Assert.True(await Task.WhenAny(pedido, Task.Delay(tope)) == pedido,
                    "El pedido siguió en curso " + tope.TotalSeconds + " s después del Dispose.");
                var error = await Assert.ThrowsAsync<ErrorDeConexion>(() => pedido);
                Assert.False(error.TiempoAgotado);
                Assert.Contains("Dispose", error.Message);
            }
            finally
            {
                cliente.Dispose();
                conexion?.Dispose();
                servidor.Stop();
            }
        }

        [Fact]
        public async Task HttpClientInyectadoConCabecerasPropiasNoPisaLasDelSdk()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte) { BaseAddress = new Uri("https://otro.cl/base/") };
            http.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Bearer otro");
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "otro/1.0");
            http.DefaultRequestHeaders.TryAddWithoutValidation("X-Propia", "si");
            using var cliente = Cliente(http);
            await Enviar(cliente, "certificaciones_v1_consultar", Consultar);
            var pedido = Assert.Single(transporte.Pedidos);
            Assert.Equal("https://api.enrolamiento.cl/v1/certificaciones/11111111-1/consultar", pedido.Url);
            Assert.StartsWith("Basic ", pedido.Cabecera("Authorization"));
            Assert.Equal("enrolamiento-dotnet/" + ClienteEnrolamiento.VERSION, pedido.Cabecera("User-Agent"));
        }

        // ---- Respuesta 2xx (Review Focus 5) ----

        [Fact]
        public async Task Un200ConHtmlEsErrorDeApiConMensajeFijo()
        {
            const string html = "<html><body>DTE-OFGA página del SII</body></html>";
            var transporte = new TransporteFalso(ConCabeceras(200, html, ("Content-Type", "text/html")));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            var error = await Assert.ThrowsAsync<ErrorDeApi>(() => Enviar(cliente, "certificaciones_v1_consultar", Consultar));
            Assert.Equal(200, error.Status);
            Assert.Null(error.Codigo);
            Assert.Equal("certificaciones_v1_consultar", error.Operacion);
            Assert.Equal(PedidoTests.NoJson2xx, error.Mensaje);
            Assert.DoesNotContain("DTE-OFGA", error.Message);
            Assert.Equal(html, error.Cuerpo);
            Assert.Equal("text/html", error.Cabeceras["Content-Type"]);
            Assert.Null(error.InnerException);
            Assert.Single(transporte.Pedidos);
        }

        [Fact]
        public async Task Un200ConJsonCortadoEsErrorDeApi()
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(200, "{\"a\":"));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            var error = await Assert.ThrowsAsync<ErrorDeApi>(() => Enviar(cliente, "certificaciones_v1_consultar", Consultar));
            Assert.Equal(200, error.Status);
            Assert.Equal(PedidoTests.NoJson2xx, error.Mensaje);
        }

        [Theory]
        [InlineData("")]
        [InlineData("{\"a\":1}")]
        [InlineData("[1,2]")]
        [InlineData("\"texto\"")]
        [InlineData("null")]
        [InlineData("true")]
        [InlineData("42")]
        [InlineData("  \r\n\t")]
        [InlineData("\uFEFF")]
        [InlineData("\uFEFF[1]")]
        public async Task Un2xxConJsonOVacioSeDevuelve(string cuerpo)
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(200, cuerpo));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            var respuesta = await Enviar(cliente, "certificaciones_v1_consultar", Consultar);
            Assert.Equal(cuerpo, respuesta.Cuerpo);
        }

        [Fact]
        public async Task Un200HtmlEnCafDescargarConLosReintentosPorOmisionHaceUnSoloPedido()
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Con(200, "<html><body>Request Rejected</body></html>"));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            var error = await Assert.ThrowsAsync<ErrorDeApi>(() => Enviar(cliente, "caf_v1_descargar", Descargar()));
            Assert.Equal(typeof(ErrorDeApi), error.GetType());
            Assert.Equal(200, error.Status);
            Assert.Null(error.Codigo);
            Assert.Null(error.Reintentable);
            Assert.Single(transporte.Pedidos);
        }

        /// <summary>
        /// Una operación idempotente que pone el status 200 en su lista automática: si el error de un 2xx que no es JSON
        /// pasara por <see cref="Reintentos.Decidir"/>, se repetiría (lo comprueba la primera parte). La regla del 2xx va
        /// antes de clasificar, así que tampoco cuentan <c>X-Codigo-Error</c> ni <c>X-Reintentable</c>.
        /// </summary>
        [Fact]
        public async Task Un2xxQueNoEsJsonNuncaSeReintentaAunqueElStatusEsteEnLaListaAutomatica()
        {
            var consultar = Catalogo.Operaciones["certificaciones_v1_stats"];
            var op = consultar with
            {
                Id = "prueba_2xx_en_automatico",
                Idempotente = true,
                Automatico = new[] { "200", "UKN" },
                Manual = Array.Empty<string>(),
                Nunca = Array.Empty<string>(),
            };
            var cabeceras = new Dictionary<string, string>
            {
                ["X-Codigo-Error"] = "UKN",
                ["X-Reintentable"] = "si",
                ["Retry-After"] = "0",
            };

            // Sin la regla, el mismo 200 se reintentaría: Decidir pide esperar 0 ms (Retry-After) y repetir.
            var comoError = new ErrorDeApi(op.Id, 200, null, null, "x", null, cabeceras, "<html></html>");
            Assert.Equal(0, Reintentos.Decidir(op, comoError, 1, 10, 30000, () => 0.5));

            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Con(200, "<html></html>", cabeceras));
            using var http = new HttpClient(transporte);
            var esperas = new List<int>();
            using var cliente = Cliente(http, esperas, o => o.MaxReintentos = 10);
            var error = await Assert.ThrowsAsync<ErrorDeApi>(() =>
                cliente.EnviarAsync(op, new Dictionary<string, object?>(), null, CancellationToken.None));

            Assert.Equal(typeof(ErrorDeApi), error.GetType());
            Assert.Equal(200, error.Status);
            Assert.Null(error.Codigo);
            Assert.Null(error.Reintentable);
            Assert.Equal(PedidoTests.NoJson2xx, error.Mensaje);
            Assert.Single(transporte.Pedidos);
            Assert.Empty(esperas);
        }

        // ---- Esperas entre intentos ----

        [Fact]
        public async Task EsperaExponencialConTope()
        {
            var transporte = new TransporteFalso(Enumerable.Range(0, 7).Select(_ => TransporteFalso.Respuesta.FallaDeRed()).ToArray());
            using var http = new HttpClient(transporte);
            var esperas = new List<int>();
            using var cliente = Cliente(http, esperas, o => o.MaxReintentos = 6);
            await Assert.ThrowsAsync<ErrorDeConexion>(() => Enviar(cliente, "certificaciones_v1_consultar", Consultar));
            Assert.Equal(new[] { 500, 1000, 2000, 4000, 8000, 8000 }, esperas);
            Assert.Equal(7, transporte.Pedidos.Count);
        }

        [Theory]
        [InlineData(0.0, 375)]
        [InlineData(0.5, 500)]
        [InlineData(0.999999, 625)]
        public async Task ElAzarVaDe075A125(double azar, int espera)
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.FallaDeRed(), TransporteFalso.Respuesta.Json(200, "{}"));
            using var http = new HttpClient(transporte);
            var esperas = new List<int>();
            using var cliente = Cliente(http, esperas);
            cliente.Azar = () => azar;
            await Enviar(cliente, "certificaciones_v1_consultar", Consultar);
            Assert.Equal(new[] { espera }, esperas);
        }

        [Theory]
        [InlineData("3", 3000)]
        [InlineData(" 2 ", 2000)]
        [InlineData("0", 0)]
        [InlineData("1.5", 500)]
        [InlineData("-1", 500)]
        [InlineData("٣", 500)]
        [InlineData("Wed, 21 Oct 2026 07:28:00 GMT", 500)]
        public async Task RetryAfterEnSegundosEnteros(string retryAfter, int espera)
        {
            var transporte = new TransporteFalso(
                ConCabeceras(500, "SII_ERROR_CXN:x", ("X-Codigo-Error", "SII_ERROR_CXN"), ("Retry-After", retryAfter)),
                TransporteFalso.Respuesta.Json(200, "{}"));
            using var http = new HttpClient(transporte);
            var esperas = new List<int>();
            using var cliente = Cliente(http, esperas);
            await Enviar(cliente, "caf_v1_listar", new Dictionary<string, object?>
            {
                ["rut"] = "11111111-1",
                ["tipoDocumento"] = 33,
                ["Data"] = "cGZ4LWRlLXBydWViYQ==",
                ["Contrasenna"] = "clave-de-prueba",
                ["ambiente"] = Ambiente.Homologacion,
            });
            Assert.Equal(new[] { espera }, esperas);
        }

        [Fact]
        public async Task RetryAfterEnormeNoSeReintenta()
        {
            var transporte = new TransporteFalso(
                ConCabeceras(429, "", ("Retry-After", "99999999999999999999999")));
            using var http = new HttpClient(transporte);
            var esperas = new List<int>();
            using var cliente = Cliente(http, esperas, o => o.EsperaMaximaMs = int.MaxValue);
            var error = await Assert.ThrowsAsync<ErrorDeNegocio>(() => Enviar(cliente, "caf_v1_descargar", Descargar()));
            Assert.Equal(429, error.Status);
            Assert.Empty(esperas);
        }

        [Fact]
        public async Task ElLimiteEspera60SegundosMasAzar()
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Con(409, ""), TransporteFalso.Respuesta.Json(200, "{}"));
            using var http = new HttpClient(transporte);
            var esperas = new List<int>();
            using var cliente = Cliente(http, esperas, o => o.EsperaMaximaMs = 70000);
            await Enviar(cliente, "caf_v1_descargar", Descargar());
            Assert.Equal(new[] { 65000 }, esperas);
        }

        [Fact]
        public async Task MaxReintentosDeLaLlamadaGanaAlDelCliente()
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.FallaDeRed(), TransporteFalso.Respuesta.FallaDeRed());
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, ajustar: o => o.MaxReintentos = 5);
            await Assert.ThrowsAsync<ErrorDeConexion>(
                () => Enviar(cliente, "certificaciones_v1_consultar", Consultar, new OpcionesLlamada { MaxReintentos = 1 }));
            Assert.Equal(2, transporte.Pedidos.Count);
        }

        [Fact]
        public async Task CadaReintentoRepiteElMismoPedido()
        {
            var transporte = new TransporteFalso(
                ConCabeceras(429, "CAF_REQUEST_IN_PROGRESS:x", ("X-Codigo-Error", "CAF_REQUEST_IN_PROGRESS"), ("Retry-After", "0")),
                TransporteFalso.Respuesta.Json(200, "{}"));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            await Enviar(cliente, "caf_v1_descargar", Descargar());
            Assert.Equal(2, transporte.Pedidos.Count);
            var (primero, segundo) = (transporte.Pedidos[0], transporte.Pedidos[1]);
            Assert.Equal(primero.Url, segundo.Url);
            Assert.Equal(primero.Query, segundo.Query);
            Assert.Equal(primero.Cuerpo, segundo.Cuerpo);
            Assert.Equal(primero.Cabeceras, segundo.Cabeceras);
        }

        [Fact]
        public async Task ElErrorGuardaUnaCopiaDeLasCabecerasQueNoSePuedeCambiar()
        {
            var transporte = new TransporteFalso(ConCabeceras(500, "UKN:x", ("X-Codigo-Error", "UKN")));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, ajustar: o => o.MaxReintentos = 0);
            var error = await Assert.ThrowsAsync<ErrorDeNegocio>(() => Enviar(cliente, "certificaciones_v1_consultar", Consultar));
            Assert.Equal("UKN", error.Cabeceras["x-codigo-error"]);
            Assert.False(error.Cabeceras is IDictionary<string, string> mutable && !mutable.IsReadOnly);
        }
    }
}
