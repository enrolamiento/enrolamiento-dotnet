using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Enrolamiento.Tests.Fakes;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// La capa tipada (decisión 1): una clase <c>…Parametros</c> por operación, los grupos del cliente y sus métodos
    /// <c>…Async</c>. Pasa por la misma validación que el diccionario.
    /// </summary>
    public class CapaTipadaTests
    {
        private static ClienteEnrolamiento Cliente(HttpClient http, Action<OpcionesCliente>? ajustar = null)
        {
            var opciones = new OpcionesCliente { Usuario = "11111111-1", Apikey = "apikey-de-prueba", HttpClient = http };
            ajustar?.Invoke(opciones);
            return new ClienteEnrolamiento(opciones);
        }

        private static CafDescargarParametros Descargar() => new CafDescargarParametros
        {
            rut = "11111111-1",
            tipoDocumento = 33,
            cantidad = 10,
            Data = "UEZY",
            Contrasenna = "clave",
        };

        private static string EjemploDe(string ruta, string metodo)
        {
            using var contrato = JsonDocument.Parse(File.ReadAllBytes(GeneratorTests.RutaDelContrato()));
            return contrato.RootElement.GetProperty("paths").GetProperty(ruta).GetProperty(metodo).GetProperty("responses")
                .GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("example").GetRawText();
        }

        private static string EjemploNombradoDe(string ruta, string metodo, string nombre)
        {
            using var contrato = JsonDocument.Parse(File.ReadAllBytes(GeneratorTests.RutaDelContrato()));
            return contrato.RootElement.GetProperty("paths").GetProperty(ruta).GetProperty(metodo).GetProperty("responses")
                .GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("examples")
                .GetProperty(nombre).GetProperty("value").GetRawText();
        }

        private static string Pascal(string nombre) => char.ToUpperInvariant(nombre[0]) + nombre.Substring(1);

        // --- Review Focus 1: ambiente por la capa tipada ---

        [Fact]
        public async Task DescargarSinAmbienteEnLaLlamadaNiEnElClienteNoEnviaNada()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);

            var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => cliente.Caf.DescargarAsync(Descargar()));

            Assert.Contains("falta `ambiente`", error.Message);
            Assert.Empty(transporte.Pedidos);
        }

        [Fact]
        public async Task DescargarConAmbienteFueraDeCeroYUnoEnLaLlamadaNoEnviaNada()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = Ambiente.Homologacion);
            var parametros = Descargar();
            parametros.ambiente = (Ambiente)2;

            var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => cliente.Caf.DescargarAsync(parametros));

            Assert.Contains("debe ser 0 (homologación) o 1 (producción)", error.Message);
            Assert.Empty(transporte.Pedidos);
        }

        [Fact]
        public async Task DescargarConAmbienteFueraDeCeroYUnoEnElClienteNoEnviaNada()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = (Ambiente)2);

            await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => cliente.Caf.DescargarAsync(Descargar()));

            Assert.Empty(transporte.Pedidos);
        }

        [Fact]
        public async Task ElAmbienteDelClienteSeAplicaYElDeLaLlamadaGana()
        {
            var transporte = new TransporteFalso(Respuesta("\"Q0FG\""), Respuesta("\"Q0FG\""));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = Ambiente.Homologacion);

            await cliente.Caf.DescargarAsync(Descargar());
            var conProduccion = Descargar();
            conProduccion.ambiente = Ambiente.Produccion;
            await cliente.Caf.DescargarAsync(conProduccion);

            Assert.Equal("0", transporte.Pedidos[0].Query["ambiente"]);
            Assert.Equal("1", transporte.Pedidos[1].Query["ambiente"]);
        }

        [Fact]
        public async Task ElAmbienteEnLaRutaSaleDelCliente()
        {
            var transporte = new TransporteFalso(Respuesta("true"));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = Ambiente.Produccion);

            var permitido = await cliente.Empresas.PermisosAsync(new EmpresasPermisosParametros { rutEmpresa = "76000000-0", rutUsuario = "11111111-1" });

            Assert.True(permitido);
            Assert.Equal("/v1/empresas/76000000-0/permisos/11111111-1/1", Assert.Single(transporte.Pedidos).Ruta);
        }

        // --- El pedido que arma la capa tipada ---

        [Fact]
        public async Task StatsDevuelveElModeloDelEjemploDelContrato()
        {
            var transporte = new TransporteFalso(Respuesta(EjemploDe("/v1/certificaciones/stats", "get")));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);

            var stats = await cliente.Certificaciones.V1.StatsAsync();

            Assert.NotNull(stats);
            Assert.Equal(3970, stats.Total);
            Assert.Equal("https://api.enrolamiento.cl/v1/certificaciones/stats", Assert.Single(transporte.Pedidos).Url);
        }

        [Fact]
        public async Task ConsultarSiiSaleComoCabeceraXConsultarSii()
        {
            var transporte = new TransporteFalso(Respuesta("\"Q0FG\""));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = Ambiente.Homologacion);
            var parametros = Descargar();
            parametros.ConsultarSii = "true";

            var caf = await cliente.Caf.DescargarAsync(parametros);

            Assert.Equal("Q0FG", caf);
            var pedido = Assert.Single(transporte.Pedidos);
            Assert.Equal("true", pedido.Cabecera("x-consultar-sii"));
            // La cabecera no va al cuerpo ni a la query.
            Assert.Equal("{\"Contrasenna\":\"clave\",\"Data\":\"UEZY\"}", pedido.Cuerpo);
            Assert.False(pedido.Query.ContainsKey("ConsultarSii"));
            Assert.False(pedido.Query.ContainsKey("consultarSii"));
        }

        [Fact]
        public async Task SinConsultarSiiNoHayCabecera()
        {
            var transporte = new TransporteFalso(Respuesta("\"Q0FG\""));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = Ambiente.Homologacion);

            await cliente.Caf.DescargarAsync(Descargar());

            Assert.Null(Assert.Single(transporte.Pedidos).Cabecera("x-consultar-sii"));
        }

        [Fact]
        public async Task RutaQueryYCuerpoSalenDeLasPropiedades()
        {
            var transporte = new TransporteFalso(Respuesta("\"Q0FG\""));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = Ambiente.Homologacion);
            var parametros = Descargar();
            parametros.ultimoFolio = 0;
            parametros.descargarCafAntiguos = false;

            await cliente.Caf.DescargarAsync(parametros);

            var pedido = Assert.Single(transporte.Pedidos);
            Assert.Equal("POST", pedido.Metodo);
            Assert.Equal("/v1/caf/11111111-1/descargar/33/10", pedido.Ruta);
            Assert.Equal(
                new Dictionary<string, string> { ["ambiente"] = "0", ["descargarCafAntiguos"] = "false", ["ultimoFolio"] = "0" },
                pedido.Query);
        }

        [Fact]
        public async Task LasPropiedadesNulasNoSeEnvian()
        {
            var transporte = new TransporteFalso(Respuesta("\"Q0FG\""));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = Ambiente.Homologacion);
            var parametros = Descargar();
            parametros.Data = null;
            parametros.Contrasenna = null;

            await cliente.Caf.DescargarAsync(parametros);

            var pedido = Assert.Single(transporte.Pedidos);
            Assert.Equal("{}", pedido.Cuerpo);
            Assert.Equal(new[] { "ambiente" }, pedido.Query.Keys);
        }

        [Fact]
        public async Task LosNombresDelContratoVanTalCualAlCuerpo()
        {
            var transporte = new TransporteFalso(Respuesta(EjemploDe("/v1/portabilidad/sesiones", "post")));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);

            var sesion = await cliente.Portabilidad.SesionesAsync(new PortabilidadSesionesParametros
            {
                rut = "76000000-0",
                referencia_externa = "pedido-1",
                prueba = true,
            });

            Assert.NotNull(sesion);
            Assert.Equal("{\"prueba\":true,\"referencia_externa\":\"pedido-1\",\"rut\":\"76000000-0\"}", Assert.Single(transporte.Pedidos).Cuerpo);
        }

        [Fact]
        public async Task PortabilidadEstadoEnviaElRutEnLaQueryYDevuelveElEstado()
        {
            var transporte = new TransporteFalso(Respuesta(EjemploNombradoDe("/v1/portabilidad/estado", "get", "reintentando")));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);

            var estado = await cliente.Portabilidad.EstadoAsync(new PortabilidadEstadoParametros { rut = "11111111-1" });

            var pedido = Assert.Single(transporte.Pedidos);
            Assert.Equal("GET", pedido.Metodo);
            Assert.Equal("/v1/portabilidad/estado", pedido.Ruta);
            Assert.Equal(new[] { "rut" }, pedido.Query.Keys);
            Assert.Equal("11111111-1", pedido.Query["rut"]);
            Assert.Null(pedido.Cuerpo);
            Assert.NotNull(estado);
            Assert.Equal("11111111-1", estado.rut);
            Assert.Equal(6, estado.paso);
            Assert.Equal("respaldando", estado.pantalla);
            Assert.Equal(5, estado.etapas.Count);
            Assert.Equal("configuracion", estado.etapas[0].clave);
            Assert.Equal("hecha", estado.etapas[0].estado);
            Assert.Null(estado.accion);
            Assert.NotNull(estado.avance);
            Assert.Equal("reintentando", estado.avance.etapa);
            Assert.Equal(1280, estado.avance.listados);
            Assert.Equal(812, estado.avance.completos);
            Assert.Equal("2026-11-20T13:00:00-03:00", estado.avance.proximo_intento);
            Assert.False(estado.finalizada);
            Assert.Null(estado.resolucion);
            Assert.Null(estado.resumen);
            Assert.Equal(60, estado.siguiente_consulta_en);
            Assert.Equal("2026-11-20T12:05:00-03:00", estado.actualizado);
        }

        [Fact]
        public async Task PortabilidadEstadoSinRutNoLoEnvia()
        {
            // `rut` no es requerido en el contrato: el SDK no lo exige y la API responde el 500 ERROR_GENERAL.
            var transporte = new TransporteFalso(Respuesta(EjemploNombradoDe("/v1/portabilidad/estado", "get", "sin_portabilidad")));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);

            var estado = await cliente.Portabilidad.EstadoAsync();

            Assert.Empty(Assert.Single(transporte.Pedidos).Query);
            Assert.NotNull(estado);
            Assert.Equal("certificado", estado.pantalla);
            Assert.Null(estado.avance);
            Assert.Equal(0, estado.siguiente_consulta_en);
        }

        [Fact]
        public async Task UnModeloYUnaListaDeEnumsEnElCuerpoSeEscribenComoEnElDiccionario()
        {
            var transporte = new TransporteFalso(Respuesta("true"), Respuesta("true"));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            var certificado = new Certificado { Data = "UEZY", Contrasenna = "clave" };
            var sets = new[] { Set.SetBasico, (Set)999 };

            await cliente.Certificaciones.V1.IniciarAsync(new CertificacionesV1IniciarParametros { rut = "76000000-0", Certificado = certificado, Sets = sets });
            await cliente.EnviarAsync("certificaciones_v1_iniciar",
                new Dictionary<string, object?> { ["rut"] = "76000000-0", ["Certificado"] = certificado, ["Sets"] = sets }, null, CancellationToken.None);

            Assert.Equal("{\"Certificado\":{\"Contrasenna\":\"clave\",\"Data\":\"UEZY\"},\"Sets\":[33,999]}", transporte.Pedidos[0].Cuerpo);
            Assert.Equal(transporte.Pedidos[1].Cuerpo, transporte.Pedidos[0].Cuerpo);
        }

        [Fact]
        public async Task UnParametroDeRutaVacioNoEnviaNada()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);

            var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() =>
                cliente.Certificaciones.V1.ConsultarAsync(new CertificacionesV1ConsultarParametros { rut = "" }));

            Assert.Contains("falta el parámetro de ruta `rut`", error.Message);
            Assert.Empty(transporte.Pedidos);
        }

        [Fact]
        public async Task UnRequeridoQueFaltaDaElMismoErrorQueElDiccionario()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);

            var tipado = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() =>
                cliente.Certificaciones.V1.ConsultarAsync(new CertificacionesV1ConsultarParametros()));
            var nulo = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => cliente.Certificaciones.V1.ConsultarAsync(null!));
            var diccionario = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() =>
                cliente.EnviarAsync("certificaciones_v1_consultar", new Dictionary<string, object?>(), null, CancellationToken.None));

            Assert.Equal(diccionario.Message, tipado.Message);
            Assert.Equal(diccionario.Message, nulo.Message);
            Assert.Empty(transporte.Pedidos);
        }

        // --- Los requeridos fuera de la ruta: query, cabecera y cuerpo ---

        [Fact]
        public async Task UnRequeridoDeQueryQueFaltaNoEnviaNada()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = Ambiente.Homologacion);

            var tipado = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() =>
                cliente.Certificaciones.V1.ActualizarCasillasIntercambioAsync(new CertificacionesV1ActualizarCasillasIntercambioParametros
                {
                    rut = "11111111-1",
                    correoContactoSii = "sii@ejemplo.cl",
                }));
            var diccionario = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => cliente.EnviarAsync(
                "certificaciones_v1_actualizar_casillas_intercambio",
                new Dictionary<string, object?> { ["rut"] = "11111111-1", ["correoContactoSii"] = "sii@ejemplo.cl" },
                null,
                CancellationToken.None));

            Assert.Equal(
                "certificaciones_v1_actualizar_casillas_intercambio: falta el parámetro de query `correoContactoEmpresa`.",
                tipado.Message);
            Assert.Equal(tipado.Message, diccionario.Message);
            Assert.Empty(transporte.Pedidos);
        }

        [Fact]
        public async Task UnRequeridoDelCuerpoQueFaltaNoEnviaNada()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);

            var tipado = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() =>
                cliente.Portabilidad.SesionesAsync(new PortabilidadSesionesParametros { email = "persona@ejemplo.cl" }));
            var nulo = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => cliente.EnviarAsync(
                "portabilidad_v1_sesiones",
                new Dictionary<string, object?> { ["rut"] = JsonDocument.Parse("null").RootElement },
                null,
                CancellationToken.None));

            Assert.Equal("portabilidad_v1_sesiones: falta el parámetro de cuerpo `rut`.", tipado.Message);
            Assert.Equal(tipado.Message, nulo.Message);
            Assert.Empty(transporte.Pedidos);
        }

        /// <summary>
        /// Un requerido de texto vacío falta, como en la ruta (sin recortar espacios): no sale
        /// <c>?correoContactoEmpresa=</c>. Igual por la capa tipada, por el diccionario con un <c>string</c> y con un
        /// <see cref="JsonElement"/> de texto (la entrada de los vectores).
        /// </summary>
        [Fact]
        public async Task UnRequeridoDeQueryVacioNoEnviaNada()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = Ambiente.Homologacion);

            var tipado = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() =>
                cliente.Certificaciones.V1.ActualizarCasillasIntercambioAsync(new CertificacionesV1ActualizarCasillasIntercambioParametros
                {
                    rut = "11111111-1",
                    correoContactoEmpresa = "",
                    correoContactoSii = "sii@ejemplo.cl",
                }));
            var diccionario = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => cliente.EnviarAsync(
                "certificaciones_v1_actualizar_casillas_intercambio",
                new Dictionary<string, object?> { ["rut"] = "11111111-1", ["correoContactoEmpresa"] = "", ["correoContactoSii"] = "sii@ejemplo.cl" },
                null,
                CancellationToken.None));
            var json = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => cliente.EnviarAsync(
                "certificaciones_v1_actualizar_casillas_intercambio",
                new Dictionary<string, object?>
                {
                    ["rut"] = "11111111-1",
                    ["correoContactoEmpresa"] = JsonDocument.Parse("\"\"").RootElement,
                    ["correoContactoSii"] = "sii@ejemplo.cl",
                },
                null,
                CancellationToken.None));

            Assert.Equal(
                "certificaciones_v1_actualizar_casillas_intercambio: falta el parámetro de query `correoContactoEmpresa`.",
                tipado.Message);
            Assert.Equal(tipado.Message, diccionario.Message);
            Assert.Equal(tipado.Message, json.Message);
            Assert.Empty(transporte.Pedidos);
        }

        [Fact]
        public async Task UnRequeridoDelCuerpoVacioNoEnviaNada()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);

            var tipado = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() =>
                cliente.Portabilidad.SesionesAsync(new PortabilidadSesionesParametros { rut = "", email = "persona@ejemplo.cl" }));
            var diccionario = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => cliente.EnviarAsync(
                "portabilidad_v1_sesiones", new Dictionary<string, object?> { ["rut"] = "" }, null, CancellationToken.None));
            var json = await Assert.ThrowsAsync<ErrorDeConfiguracion>(() => cliente.EnviarAsync(
                "portabilidad_v1_sesiones",
                new Dictionary<string, object?> { ["rut"] = JsonDocument.Parse("\"\"").RootElement },
                null,
                CancellationToken.None));

            Assert.Equal("portabilidad_v1_sesiones: falta el parámetro de cuerpo `rut`.", tipado.Message);
            Assert.Equal(tipado.Message, diccionario.Message);
            Assert.Equal(tipado.Message, json.Message);
            Assert.Empty(transporte.Pedidos);
        }

        /// <summary>Solo el texto vacío falta: uno con espacios se envía tal cual, como en la ruta.</summary>
        [Fact]
        public async Task UnRequeridoConEspaciosSeEnvia()
        {
            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);

            await cliente.EnviarAsync("portabilidad_v1_sesiones", new Dictionary<string, object?> { ["rut"] = " " }, null, CancellationToken.None);

            Assert.Single(transporte.Pedidos);
        }

        /// <summary>
        /// El contrato 1.19.0 no tiene cabeceras requeridas: la operación es <c>caf_v1_descargar</c> con
        /// <c>consultarSii</c> marcado como requerido. <see cref="Pedido.Armar"/> es lo que corre antes de cualquier envío.
        /// </summary>
        [Fact]
        public void UnRequeridoDeCabeceraQueFaltaNoArmaElPedido()
        {
            var op = Catalogo.Operaciones["caf_v1_descargar"];
            Assert.Contains("consultarSii", op.Cabeceras.Keys);
            var conCabeceraRequerida = op with { Requeridos = op.Requeridos.Concat(new[] { "consultarSii" }).ToList() };
            var parametros = new Dictionary<string, object?> { ["rut"] = "11111111-1", ["tipoDocumento"] = 33, ["cantidad"] = 10 };
            var cliente = new OpcionesCliente { Ambiente = Ambiente.Homologacion };

            var error = Assert.Throws<ErrorDeConfiguracion>(() => Pedido.Armar(conCabeceraRequerida, parametros, cliente, null, () => "Basic eDp5"));
            parametros["consultarSii"] = "true";
            Pedido.Armar(conCabeceraRequerida, parametros, cliente, null, () => "Basic eDp5");

            Assert.Equal("caf_v1_descargar: falta el parámetro de cabecera `consultarSii`.", error.Message);
        }

        [Fact]
        public async Task LasOpcionesDeLaLlamadaYElTokenLleganAlNucleo()
        {
            var stats = EjemploDe("/v1/certificaciones/stats", "get");
            var transporte = new TransporteFalso(Respuesta(stats), Respuesta(stats));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);
            using var cancelado = new CancellationTokenSource();
            cancelado.Cancel();

            await cliente.Certificaciones.V1.StatsAsync(opciones: new OpcionesLlamada { Cabeceras = new Dictionary<string, string> { ["X-Traza"] = "abc" } });
            var error = await Assert.ThrowsAsync<ErrorDeConexion>(() => cliente.Certificaciones.V1.StatsAsync(cancellationToken: cancelado.Token));

            Assert.Equal("abc", transporte.Pedidos[0].Cabecera("X-Traza"));
            Assert.Equal(MotivoDeConexion.Cancelado, error.Motivo);
        }

        // --- Las respuestas ---

        [Fact]
        public async Task UnaListaUnBooleanoYUnEnteroSeLeenConSuTipo()
        {
            var transporte = new TransporteFalso(
                Respuesta(EjemploDe("/v1/certificaciones/buscar/{pagina}/{cantidadPorPagina}", "get")), Respuesta("true"), Respuesta("3"));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = Ambiente.Homologacion);

            IReadOnlyList<Certificacion>? lista = await cliente.Certificaciones.V1.BuscarAsync(
                new CertificacionesV1BuscarParametros { pagina = 1, cantidadPorPagina = 10, Estapa = "Inicio" });
            bool? anulado = await cliente.Caf.AnularAsync(new CafAnularParametros { rut = "11111111-1", tipoDocumento = 33, inicio = 1, fin = 2 });
            int? olvidados = await cliente.Caf.OlvidarMemoriaAsync(new CafOlvidarMemoriaParametros { rut = "11111111-1" });

            Assert.NotNull(lista);
            Assert.NotEmpty(lista);
            Assert.True(anulado);
            Assert.Equal(3, olvidados);
            Assert.Equal("Inicio", transporte.Pedidos[0].Query["Estapa"]);
        }

        [Theory]
        [InlineData("\"no es un objeto\"")]
        [InlineData("{\"Total\":\"tres mil\"}")]
        [InlineData("[1,2]")]
        [InlineData("<html><body>DTE-OFGA</body></html>")]
        public async Task Un2xxQueNoEsElJsonDeLaOperacionEsErrorDeApiNuncaJsonException(string cuerpo)
        {
            // Una sola respuesta programada: un segundo pedido haría fallar al transporte. stats es idempotente y
            // MaxReintentos está en el tope: aun así no se reintenta.
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(200, cuerpo));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.MaxReintentos = 10);

            var error = await Assert.ThrowsAsync<ErrorDeApi>(() => cliente.Certificaciones.V1.StatsAsync());

            Assert.Equal(200, error.Status);
            Assert.Equal(cuerpo, error.Cuerpo);
            Assert.Equal("certificaciones_v1_stats", error.Operacion);
            AssertDiceQuePudoRealizarse(error, cuerpo);
            Assert.Single(transporte.Pedidos);
        }

        /// <summary>
        /// El mensaje de un 2xx ilegible dice que la API respondió con éxito, que la operación pudo realizarse y qué
        /// hacer antes de repetirla (decisión 6); no copia el cuerpo.
        /// </summary>
        private static void AssertDiceQuePudoRealizarse(ErrorDeApi error, string cuerpo)
        {
            Assert.Contains("respondió con éxito", error.Message);
            Assert.Contains("La operación pudo realizarse: verifique su resultado antes de repetirla", error.Message);
            Assert.Contains("El SDK no la reintenta", error.Message);
            if (cuerpo.Trim().Length > 4) Assert.DoesNotContain(cuerpo.Trim(), error.Message);
        }

        [Theory]
        [InlineData("{\"no\":\"es base64\"}")]
        [InlineData("<html><body>DTE-OFGA</body></html>")]
        public async Task DescargarCon2xxIlegibleNoSeReintentaYDiceQuePudoTimbrar(string cuerpo)
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(200, cuerpo));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o =>
            {
                o.Ambiente = Ambiente.Homologacion;
                o.MaxReintentos = 10;
            });

            var error = await Assert.ThrowsAsync<ErrorDeApi>(() => cliente.Caf.DescargarAsync(Descargar()));

            Assert.Equal("caf_v1_descargar", error.Operacion);
            AssertDiceQuePudoRealizarse(error, cuerpo);
            Assert.Single(transporte.Pedidos);
        }

        /// <summary>
        /// El texto propio de .NET para un 2xx que el SDK no puede leer como la respuesta de la operación: JSON con otra
        /// forma. No es el de sdk-conformance, que es solo para un cuerpo que no es JSON (Ruling R2). «Sin datos» y el
        /// <c>null</c> de JSON no son error: son <see langword="null"/>.
        /// </summary>
        private const string CuerpoIlegible =
            "La API respondió con éxito (status 2xx), pero con un cuerpo que el SDK no puede leer: " +
            "distinto del JSON que espera la operación. La operación pudo realizarse: verifique su resultado antes de " +
            "repetirla, porque repetirla podría hacerla dos veces (por ejemplo, timbrar folios otra vez). El SDK no " +
            "la reintenta. El cuerpo recibido está en Cuerpo.";

        [Theory]
        [InlineData("{\"Total\":\"tres mil\"}")]
        [InlineData("[1,2]")]
        [InlineData("\"no es un objeto\"")]
        public async Task UnJsonConOtraFormaTieneElTextoPropioDeDotNet(string cuerpo)
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(200, cuerpo));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);

            var error = await Assert.ThrowsAsync<ErrorDeApi>(() => cliente.Certificaciones.V1.StatsAsync());

            Assert.Equal(typeof(ErrorDeApi), error.GetType());
            Assert.Equal(CuerpoIlegible, error.Mensaje);
            Assert.Equal(cuerpo, error.Cuerpo);
            Assert.Null(error.Codigo);
            Assert.Null(error.Reintentable);
        }

        [Theory]
        [InlineData("<html><body>DTE-OFGA</body></html>")]
        [InlineData("{\"Total\":")]
        [InlineData("\u00A0{}")]
        [InlineData("\uFEFF\uFEFF{}")]
        public async Task UnCuerpoQueNoEsJsonTieneElTextoComunDeSdkConformance(string cuerpo)
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(200, cuerpo));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http);

            var error = await Assert.ThrowsAsync<ErrorDeApi>(() => cliente.Certificaciones.V1.StatsAsync());

            Assert.Equal(typeof(ErrorDeApi), error.GetType());
            Assert.Equal(PedidoTests.NoJson2xx, error.Mensaje);
            Assert.Equal(cuerpo, error.Cuerpo);
        }

        [Fact]
        public async Task UnBomAlComienzoNoCambiaLoQueLeeLaCapaTipada()
        {
            var transporte = new TransporteFalso(Respuesta("\uFEFFtrue"), Respuesta("\uFEFF 3"), Respuesta("\uFEFF\"UEZY\""));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = Ambiente.Homologacion);

            Assert.True(await cliente.Caf.AnularAsync(new CafAnularParametros { rut = "11111111-1", tipoDocumento = 33, inicio = 1, fin = 2 }));
            Assert.Equal(3, await cliente.Caf.OlvidarMemoriaAsync(new CafOlvidarMemoriaParametros { rut = "11111111-1" }));
            Assert.Equal("UEZY", await cliente.Caf.DescargarAsync(Descargar()));
        }

        [Fact]
        public async Task UnByteQueNoEsUtf8ValidoLlegaComoU_FFFDALaCapaTipada()
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.ConBytes(200, new byte[] { 0x22, 0x61, 0xFF, 0x22 }));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = Ambiente.Homologacion);

            Assert.Equal("a\uFFFD", await cliente.Caf.DescargarAsync(Descargar()));
        }

        // --- «Sin datos» (sdk-conformance, GUIDELINES §5): null en todo método tipado, también los de tipo valor ---

        public static TheoryData<int, string> RespuestasSinDatos() => new TheoryData<int, string>
        {
            { 200, "" },
            { 200, " \t\r\n" },
            { 200, "\uFEFF" },
            { 200, "\uFEFF \n" },
            { 201, "" },
            { 204, "" },
        };

        [Theory]
        [MemberData(nameof(RespuestasSinDatos))]
        public async Task Un2xxSinDatosDevuelveNullEnUnMetodoQueDevuelveUnModelo(int status, string cuerpo)
        {
            // stats es idempotente y MaxReintentos está en el tope: «sin datos» no es un error y no se reintenta.
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(status, cuerpo));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.MaxReintentos = 10);

            Assert.Null(await cliente.Certificaciones.V1.StatsAsync());
            Assert.Single(transporte.Pedidos);
        }

        [Theory]
        [MemberData(nameof(RespuestasSinDatos))]
        public async Task Un2xxSinDatosDevuelveNullEnMetodosDeTipoValorTextoYLista(int status, string cuerpo)
        {
            var transporte = new TransporteFalso(
                TransporteFalso.Respuesta.Json(status, cuerpo),
                TransporteFalso.Respuesta.Json(status, cuerpo),
                TransporteFalso.Respuesta.Json(status, cuerpo),
                TransporteFalso.Respuesta.Json(status, cuerpo));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o =>
            {
                o.Ambiente = Ambiente.Homologacion;
                o.MaxReintentos = 10;
            });

            bool? anulado = await cliente.Caf.AnularAsync(new CafAnularParametros { rut = "11111111-1", tipoDocumento = 33, inicio = 1, fin = 2 });
            int? olvidados = await cliente.Caf.OlvidarMemoriaAsync(new CafOlvidarMemoriaParametros { rut = "11111111-1" });
            string? caf = await cliente.Caf.DescargarAsync(Descargar());
            IReadOnlyList<Certificacion>? lista = await cliente.Certificaciones.V1.BuscarAsync(
                new CertificacionesV1BuscarParametros { pagina = 1, cantidadPorPagina = 10 });

            Assert.Null(anulado);
            Assert.Null(olvidados);
            Assert.Null(caf);
            Assert.Null(lista);
            // Uno por llamada: caf.descargar no es idempotente, y un «sin datos» no se repite.
            Assert.Equal(4, transporte.Pedidos.Count);
        }

        [Fact]
        public async Task ElJsonNullEsNullEnLaCapaTipadaComoSinDatos()
        {
            var transporte = new TransporteFalso(Respuesta("null"), Respuesta("null"), Respuesta(" null "), Respuesta("\uFEFFnull"));
            using var http = new HttpClient(transporte);
            using var cliente = Cliente(http, o => o.Ambiente = Ambiente.Homologacion);

            Assert.Null(await cliente.Caf.AnularAsync(new CafAnularParametros { rut = "11111111-1", tipoDocumento = 33, inicio = 1, fin = 2 }));
            Assert.Null(await cliente.Certificaciones.V1.StatsAsync());
            Assert.Null(await cliente.Caf.OlvidarMemoriaAsync(new CafOlvidarMemoriaParametros { rut = "11111111-1" }));
            Assert.Null(await cliente.Caf.DescargarAsync(Descargar()));
        }

#if NET6_0_OR_GREATER
        [Fact]
        public void LosMetodosTipadosDevuelvenUnTipoAnulable()
        {
            // Un tipo valor tiene que ser Nullable<T>: con bool, «sin datos» sería un false que nadie distingue.
            var contexto = new NullabilityInfoContext();
            foreach (var metodo in MetodosDeLosGrupos().Values)
            {
                var resultado = metodo.ReturnType.GetGenericArguments().Single();
                if (resultado.IsValueType)
                {
                    Assert.True(Nullable.GetUnderlyingType(resultado) != null, metodo.DeclaringType!.Name + "." + metodo.Name + " devuelve " + resultado.Name);
                }
                else
                {
                    var info = contexto.Create(metodo.ReturnParameter).GenericTypeArguments.Single();
                    Assert.True(info.ReadState == NullabilityState.Nullable, metodo.DeclaringType!.Name + "." + metodo.Name + " no devuelve un tipo anulable");
                }
            }
        }
#endif

        [Fact]
        public void ElComentarioDeAmbienteEsElDelSdkNoElDelContrato()
        {
            // Generated/Parametros.g.cs: el contrato dice «si se omite, opera en producción»; en el SDK es obligatorio.
            var raiz = Path.GetDirectoryName(Path.GetDirectoryName(GeneratorTests.RutaDelContrato()))!;
            var generado = File.ReadAllText(Path.Combine(raiz, "src", "Enrolamiento", "Generated", "Parametros.g.cs"));
            var comentarios = Regex.Matches(generado, @"((?:[ \t]*///[^\n]*\n)+)[ \t]*public Ambiente\? ambiente \{")
                .Cast<Match>().Select(m => m.Groups[1].Value).ToList();

            Assert.Equal(Catalogo.Operaciones.Values.Count(o => o.Ambiente != UbicacionAmbiente.Ninguna), comentarios.Count);
            foreach (var comentario in comentarios)
            {
                Assert.DoesNotContain("opera en producción", comentario);
                Assert.DoesNotContain("se omite", comentario);
                Assert.Contains("Requerido", comentario);
                Assert.Contains("0 = Homologación, 1 = Producción", comentario);
                Assert.Contains("ErrorDeConfiguracion", comentario);
            }
        }

        // --- La forma de la superficie, contra el catálogo ---

        /// <summary>Los métodos <c>…Async</c> públicos de los grupos del cliente, por camino (<c>Certificaciones.V1.StatsAsync</c>).</summary>
        internal static Dictionary<string, MethodInfo> MetodosDeLosGrupos()
        {
            var metodos = new Dictionary<string, MethodInfo>(StringComparer.Ordinal);
            void Recorrer(Type tipo, string camino)
            {
                foreach (var propiedad in tipo.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (!propiedad.PropertyType.Name.StartsWith("Grupo", StringComparison.Ordinal)) continue;
                    Recorrer(propiedad.PropertyType, camino + propiedad.Name + ".");
                }
                if (tipo == typeof(ClienteEnrolamiento)) return;
                foreach (var metodo in tipo.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (metodo.Name.EndsWith("Async", StringComparison.Ordinal)) metodos.Add(camino + metodo.Name, metodo);
                }
            }
            Recorrer(typeof(ClienteEnrolamiento), "");
            return metodos;
        }

        internal static string CaminoDe(Operacion op) =>
            string.Concat(op.Grupo.Select(g => Pascal(g) + ".")) + Pascal(op.Nombre) + "Async";

        private static string ClaseDeParametros(Operacion op) =>
            string.Concat(op.Grupo.Select(Pascal)) + Pascal(op.Nombre) + "Parametros";

        [Fact]
        public void HayUnMetodoAsyncPublicoPorOperacionDelCatalogo()
        {
            var metodos = MetodosDeLosGrupos();

            Assert.Equal(35, Catalogo.Operaciones.Count);
            Assert.Equal(35, metodos.Count);
            Assert.Equal(
                Catalogo.Operaciones.Values.Select(CaminoDe).OrderBy(c => c, StringComparer.Ordinal),
                metodos.Keys.OrderBy(c => c, StringComparer.Ordinal));
            Assert.Contains("Caf.DescargarAsync", metodos.Keys);
            Assert.Contains("Caf.AnulacionMasivaAnularAsync", metodos.Keys);
            Assert.Contains("Certificaciones.V1.ConsultarAsync", metodos.Keys);
        }

        [Fact]
        public void CadaMetodoRecibeSusParametrosLasOpcionesYElToken()
        {
            var metodos = MetodosDeLosGrupos();
            foreach (var op in Catalogo.Operaciones.Values)
            {
                var metodo = metodos[CaminoDe(op)];
                var parametros = metodo.GetParameters();
                Assert.Equal(3, parametros.Length);
                Assert.Equal("Enrolamiento." + ClaseDeParametros(op), parametros[0].ParameterType.FullName);
                Assert.Equal("parametros", parametros[0].Name);
                // Obligatorio solo si la operación tiene requeridos.
                Assert.True(op.Requeridos.Count == 0 == parametros[0].IsOptional, op.Id);
                Assert.Equal(typeof(OpcionesLlamada), parametros[1].ParameterType);
                Assert.True(parametros[1].IsOptional, op.Id);
                Assert.Equal(typeof(CancellationToken), parametros[2].ParameterType);
                Assert.Equal("cancellationToken", parametros[2].Name);
                Assert.True(parametros[2].IsOptional, op.Id);
                Assert.True(metodo.ReturnType.IsGenericType && metodo.ReturnType.GetGenericTypeDefinition() == typeof(Task<>), op.Id);
            }
        }

        [Fact]
        public void CadaClaseDeParametrosTieneLasClavesDeSuOperacionYTodasSonAnulables()
        {
            foreach (var op in Catalogo.Operaciones.Values)
            {
                var tipo = typeof(ClienteEnrolamiento).Assembly.GetType("Enrolamiento." + ClaseDeParametros(op));
                Assert.True(tipo != null, op.Id);
                Assert.True(tipo!.IsPublic && tipo.IsSealed && tipo.GetConstructor(Type.EmptyTypes) != null, op.Id);

                var esperadas = new HashSet<string>(op.ParametrosRuta, StringComparer.Ordinal);
                esperadas.UnionWith(op.ParametrosQuery);
                esperadas.UnionWith(op.CamposCuerpo);
                esperadas.UnionWith(op.Cabeceras.Keys.Select(Pascal));
                if (op.Ambiente != UbicacionAmbiente.Ninguna) esperadas.Add("ambiente");
                var propiedades = tipo.GetProperties(BindingFlags.Public | BindingFlags.Instance);
                Assert.Equal(esperadas.OrderBy(n => n, StringComparer.Ordinal), propiedades.Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));

                foreach (var propiedad in propiedades)
                {
                    Assert.True(propiedad.CanRead && propiedad.CanWrite, op.Id + "." + propiedad.Name);
                    var valor = propiedad.PropertyType.IsValueType;
                    Assert.True(!valor || Nullable.GetUnderlyingType(propiedad.PropertyType) != null, op.Id + "." + propiedad.Name + " no es anulable");
                }
                if (op.Ambiente != UbicacionAmbiente.Ninguna) Assert.Equal(typeof(Ambiente?), tipo.GetProperty("ambiente")!.PropertyType);
            }
        }

        [Fact]
        public void LosNombresDeLasClasesDeParametrosSonLosDeLaGuia()
        {
            var ensamblado = typeof(ClienteEnrolamiento).Assembly;
            Assert.NotNull(ensamblado.GetType("Enrolamiento.CertificacionesV1ConsultarParametros"));
            Assert.NotNull(ensamblado.GetType("Enrolamiento.CafAnulacionMasivaAnularParametros"));
            Assert.Equal(typeof(string), typeof(PortabilidadSesionesParametros).GetProperty("referencia_externa")!.PropertyType);
            Assert.Equal(typeof(string), typeof(CertificacionesV1BuscarParametros).GetProperty("Estapa")!.PropertyType);
            Assert.Equal(typeof(int?), typeof(CafDescargarParametros).GetProperty("tipoDocumento")!.PropertyType);
            Assert.Equal(typeof(long?), typeof(CafDetalleFoliosParametros).GetProperty("folioInicial")!.PropertyType);
            Assert.Equal(typeof(IReadOnlyList<Set>), typeof(CertificacionesV1CrearParametros).GetProperty("Sets")!.PropertyType);
            // respaldos_v1_descargar fija formato=json: no se ofrece.
            Assert.Null(typeof(RespaldosDescargarParametros).GetProperty("formato"));
        }

        [Fact]
        public void ToStringDeLosParametrosEsElNombreDeLaClase()
        {
            Assert.Equal("Enrolamiento.CafDescargarParametros", Descargar().ToString());
        }

        private static TransporteFalso.Respuesta Respuesta(string cuerpo) => TransporteFalso.Respuesta.Json(200, cuerpo);
    }
}
