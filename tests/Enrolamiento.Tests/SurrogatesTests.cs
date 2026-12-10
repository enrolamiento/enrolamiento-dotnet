using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Enrolamiento.Tests.Fakes;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// La regla U3 (surrogates escapados sin pareja → U+FFFD) en el escáner (<see cref="EscanerJson"/>), en la lectura
    /// del JSON (<see cref="Json.Leer"/>, con U5) y por el camino real: el 2xx del diccionario, la capa tipada y el
    /// <c>Message</c> del framework.
    /// </summary>
    public class SurrogatesTests
    {
        // Las filas de la fase 3 del plan (las de Node 0.8.0): el JSON que llega y el texto que se lee.
        [Theory]
        [InlineData(@"""a\ud800b""", "a\uFFFDb")]                       // alto suelto
        [InlineData(@"""a\udc00b""", "a\uFFFDb")]                       // bajo suelto
        [InlineData(@"""a\udc00\ud800b""", "a\uFFFD\uFFFDb")]           // invertidos: dos sueltos
        [InlineData(@"""ab\ud800""", "ab\uFFFD")]                       // alto al final
        [InlineData(@"""\ud800A""", "\uFFFDA")]                         // alto y una A
        [InlineData(@"""\ud800\u0041""", "\uFFFDA")]                    // alto y otro escape que no es bajo
        [InlineData(@"""\ud800\\udc00""", "\uFFFD\\udc00")]             // alto y el texto literal \udc00
        [InlineData(@"""\ud800\ud800""", "\uFFFD\uFFFD")]               // dos altos
        [InlineData(@"""\ud800\ud83d\ude00""", "\uFFFD\U0001F600")]     // alto suelto y un par
        [InlineData(@"""\ud83d\ude00""", "\U0001F600")]                 // par válido
        [InlineData(@"""\uD800""", "\uFFFD")]                           // mayúsculas
        [InlineData(@"""\uD83D\uDE00""", "\U0001F600")]                 // par en mayúsculas
        [InlineData(@"""\uDbFf\uDcFf""", "\U0010FCFF")]                 // par con mayúsculas y minúsculas
        [InlineData(@"""\uDBFF\uDFFF""", "\U0010FFFF")]                 // el último par
        [InlineData(@"""\uD7FF\uE000""", "\uD7FF\uE000")]               // los vecinos de los surrogates no cambian
        [InlineData(@"""\\ud800""", "\\ud800")]                         // barra escapada: texto literal
        [InlineData(@"""\\\ud800""", "\\\uFFFD")]                       // barra escapada y después un escape
        [InlineData(@"""\""\ud800""", "\"\uFFFD")]                      // comilla escapada: sigue en la cadena
        [InlineData(@"""\n\ud800\t""", "\n\uFFFD\t")]                   // tras otros escapes
        public void UnTextoDelJson(string json, string esperado)
        {
            var datos = Assert.NotNull(Json.Leer(json));
            Assert.Equal(esperado, datos.GetString());
        }

        [Fact]
        public void UnaClave()
        {
            var datos = Assert.NotNull(Json.Leer(@"{""a\ud800"":1,""\udc00"":2}"));
            Assert.Equal(new[] { "a\uFFFD", "\uFFFD" }, datos.EnumerateObject().Select(p => p.Name));
        }

        [Fact]
        public void ClavesQueQuedanIgualesGanaLaUltimaEnElLugarDeLaPrimera()
        {
            var datos = Assert.NotNull(Json.Leer(@"{""\ud800"":1,""b"":2,""\udc00"":3}"));
            Assert.Equal(new[] { "\uFFFD", "b" }, datos.EnumerateObject().Select(p => p.Name));
            Assert.Equal(3, datos.GetProperty("\uFFFD").GetInt32());
        }

        [Fact]
        public void Anidado()
        {
            var datos = Assert.NotNull(Json.Leer(@"[{""a"":[""x\udc00"",{""b\ud800"":""\ud800"",""c"":[[[""\udfff""]]]}]},""\ud800"",1,null]"));
            Assert.Equal(@"[{""a"":[""x\uFFFD"",{""b\uFFFD"":""\uFFFD"",""c"":[[[""\uFFFD""]]]}]},""\uFFFD"",1,null]",
                JsonSerializer.Serialize(datos, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Default }));
        }

        [Theory]
        [InlineData(@"{""a"":1,""a"":2}", @"{""a"":2}")]
        [InlineData(@"{""a"":{""b"":1},""a"":{""c"":2}}", @"{""a"":{""c"":2}}")]
        [InlineData(@"{""a"":1,""b"":2,""a"":3}", @"{""a"":3,""b"":2}")]
        [InlineData(@"[{""x"":[{""y"":1,""y"":[1,2]}]}]", @"[{""x"":[{""y"":[1,2]}]}]")]
        [InlineData(@"{""a"":""\u00f1"",""a"":""ñ€😀""}", @"{""a"":""ñ€😀""}")]
        public void ConUnaClaveRepetidaGanaLaUltimaEntera(string json, string esperado)
        {
            var datos = Assert.NotNull(Json.Leer(json));
            using var documento = JsonDocument.Parse(esperado);
            Assert.True(Conformance.Vectores.IgualJson(documento.RootElement, datos), datos.GetRawText());
            // El mismo orden de claves, sin repetidas: la última gana en el lugar de la primera.
            Assert.Equal(Claves(documento.RootElement), Claves(datos));
        }

        private static IEnumerable<string> Claves(JsonElement valor) => valor.ValueKind switch
        {
            JsonValueKind.Object => valor.EnumerateObject().SelectMany(p => new[] { p.Name }.Concat(Claves(p.Value))).ToList(),
            JsonValueKind.Array => valor.EnumerateArray().SelectMany(Claves).ToList(),
            _ => Enumerable.Empty<string>(),
        };

        [Theory]
        [InlineData("NaN")]
        [InlineData("Infinity")]
        [InlineData("-Infinity")]
        [InlineData(@"{""a"":NaN}")]
        [InlineData(@"[1,Infinity]")]
        [InlineData(@"""\ud80""")]          // escape cortado: lo rechaza el parser
        [InlineData(@"""\u""")]
        [InlineData(@"""\ud800")]           // cadena sin cerrar
        [InlineData(@"\ud800")]             // fuera de una cadena
        [InlineData("\uFEFF{}")]            // un BOM que queda (el segundo)
        [InlineData("{} {}")]
        [InlineData("{\"a\":1,}")]
        [InlineData("// x\n{}")]
        public void LoQueNoEsJson(string texto)
        {
            Assert.Null(Json.Leer(texto));
        }

        [Fact]
        public void HastaSesentaYCuatroNivelesDeAnidacion()
        {
            Assert.NotNull(Json.Leer(new string('[', 64) + new string(']', 64)));
            Assert.Null(Json.Leer(new string('[', 65) + new string(']', 65)));
        }

        [Theory]
        [InlineData("")]
        [InlineData("{}")]
        [InlineData(@"{""a"":""\u0041\n\\ud800""}")]
        [InlineData(@"""\ud83d\ude00""")]
        [InlineData(@"\ud800")]                 // fuera de una cadena no se toca
        [InlineData(@"""\ud80")]               // escape cortado al final
        [InlineData(@"""\u""")]
        [InlineData(@"""\")]
        [InlineData(@"""\ud80G""")]             // G no es un dígito hexadecimal
        [InlineData(@"""\uD80g\uDG00""")]
        [InlineData(@"""\ud80""\ud800")]          // la comilla corta el escape y cierra la cadena: lo que sigue queda fuera
        public void ElEscanerNoTocaLoQueNoEsUnSurrogateSuelto(string json)
        {
            Assert.Same(json, EscanerJson.SinSurrogatesSueltos(json));
        }

        [Theory]
        [InlineData(@"""\ud800""", @"""\uFFFD""")]
        [InlineData(@"""\udfff""", @"""\uFFFD""")]
        [InlineData(@"""\ud800\udbff""", @"""\uFFFD\uFFFD""")]
        [InlineData(@"""\ud800\ud800\udc00""", @"""\uFFFD\ud800\udc00""")]
        [InlineData(@"{""k"":""v""}""\ud800""", @"{""k"":""v""}""\uFFFD""")]  // la cadena empieza tras cerrar otra
        [InlineData(@"""\ud800""\ud800", @"""\uFFFD""\ud800")]                 // tras cerrar la cadena, fuera
        [InlineData(@"""\ud800\udc0""", @"""\uFFFD\udc0""")]                   // un bajo cortado no hace par
        [InlineData(@"""\ud800\x""", @"""\uFFFD\x""")]
        [InlineData(@"""\ud800\u""", @"""\uFFFD\u""")]                         // alto y un escape cortado
        [InlineData(@"""\u12\ud800""", @"""\u12\uFFFD""")]                      // tras un escape cortado, el siguiente se lee
        [InlineData(@"""\ud900""", @"""\uFFFD""")]   // dígitos de borde: un 9
        [InlineData(@"""\udaff""", @"""\uFFFD""")]   // dígitos de borde: una a
        [InlineData(@"""\uDA00""", @"""\uFFFD""")]   // dígitos de borde: una A
        [InlineData(@"""\uDBFF\uDBFF""", @"""\uFFFD\uFFFD""")]   // dígitos de borde: una F
        [InlineData(@"""\ud800", @"""\uFFFD")]   // el escape justo al final del texto
        public void ElEscanerCambiaSoloElEscape(string json, string esperado)
        {
            Assert.Equal(esperado, EscanerJson.SinSurrogatesSueltos(json));
        }

        private static ClienteEnrolamiento Cliente(TransporteFalso transporte, int maxReintentos = 0) =>
            new ClienteEnrolamiento(new OpcionesCliente
            {
                Usuario = "11111111-1",
                Apikey = "apikey-de-prueba",
                MaxReintentos = maxReintentos,
                HttpClient = new HttpClient(transporte),
            });

        [Fact]
        public async Task UnDosXxConUnSurrogateSueltoEsExitoEnElDiccionario()
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(200, @"{""Rut"":""11111111-1"",""CampoNuevo"":{""Nota"":""x\ud800""}}"));
            using var cliente = Cliente(transporte);

            var respuesta = await cliente.EnviarAsync(
                "certificaciones_v1_consultar", new Dictionary<string, object?> { ["rut"] = "11111111-1" }, null, CancellationToken.None);

            var datos = Assert.NotNull(respuesta.Datos);
            Assert.Equal("x\uFFFD", datos.GetProperty("CampoNuevo").GetProperty("Nota").GetString());
        }

        [Fact]
        public async Task LaCapaTipadaLeeUnSurrogateSueltoComoU_FFFD()
        {
            // En 0.1.1 era ErrorDeApi con el texto propio «cuerpo ilegible»: GetString() no decodifica un surrogate suelto.
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(200, @"{""CodigoError"":""1\ud800"",""Comentario"":""a\udc00\ud800b""}"));
            using var cliente = Cliente(transporte);

            var certificacion = await cliente.Certificaciones.V1.ConsultarAsync(new CertificacionesV1ConsultarParametros { rut = "11111111-1" });

            Assert.Equal("1\uFFFD", certificacion!.CodigoError);
            Assert.Equal("a\uFFFD\uFFFDb", certificacion!.Comentario);
        }

        [Fact]
        public async Task LaCapaTipadaIgnoraUnSurrogateSueltoEnUnCampoQueNoLee()
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(200, @"{""Total"":3,""Nuevo"":""\ud800""}"));
            using var cliente = Cliente(transporte);

            Assert.Equal(3, (await cliente.Certificaciones.V1.StatsAsync())!.Total);
        }

        [Fact]
        public async Task LaCapaTipadaConClavesQueQuedanIgualesTomaLaUltima()
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(200,
                @"{""Total"":1,""PorEstado"":{""\ud800"":1,""\udc00"":2},""Total"":2}"));
            using var cliente = Cliente(transporte);

            var estadisticas = await cliente.Certificaciones.V1.StatsAsync();

            Assert.Equal(2, estadisticas!.Total);
            Assert.Equal(new Dictionary<string, int> { ["\uFFFD"] = 2 }, estadisticas.PorEstado);
        }

        [Fact]
        public async Task LaCapaTipadaConUnObjetoRepetidoTomaElUltimoEntero()
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(200,
                @"{""PorEstado"":{""a"":1},""PorEstado"":{""b"":2}}"));
            using var cliente = Cliente(transporte);

            var estadisticas = await cliente.Certificaciones.V1.StatsAsync();

            Assert.Equal(new Dictionary<string, int> { ["b"] = 2 }, estadisticas!.PorEstado);
        }

        [Theory]
        [InlineData(401, typeof(ErrorDeAutenticacion))]
        [InlineData(404, typeof(ErrorDeFramework))]
        [InlineData(500, typeof(ErrorDeFramework))]
        public async Task ElMessageDelFrameworkConUnSurrogateSuelto(int status, System.Type clase)
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(status, @"{""Message"":""a\ud800b\\ud800""}"));
            using var cliente = Cliente(transporte);

            var error = await Assert.ThrowsAnyAsync<ErrorDeApi>(() => cliente.EnviarAsync(
                "certificaciones_v1_consultar", new Dictionary<string, object?> { ["rut"] = "11111111-1" }, null, CancellationToken.None));

            Assert.IsType(clase, error);
            Assert.Equal("a\uFFFDb\\ud800", error.Mensaje);
            Assert.Equal(@"{""Message"":""a\ud800b\\ud800""}", error.Cuerpo);
        }

        [Fact]
        public void ConMessageRepetidoGanaElUltimo()
        {
            var cabeceras = new Dictionary<string, string>();
            Assert.Equal("dos", ClasificadorDeErrores.Clasificar("op", 500, cabeceras, @"{""Message"":""uno"",""Message"":""dos""}").Mensaje);
            // El último no es texto: no es un error del framework.
            Assert.IsType<ErrorDeNegocio>(ClasificadorDeErrores.Clasificar("op", 500, cabeceras, @"{""Message"":""uno"",""Message"":1}"));
        }

        [Theory]
        [InlineData(@"{""Message"":""\ud80""}")]   // escape cortado: no es JSON, sigue como texto plano
        [InlineData(@"{""Message"":NaN}")]
        public void UnMessageQueNoEsJsonSeLeeComoTexto(string cuerpo)
        {
            var error = Assert.IsType<ErrorDeNegocio>(ClasificadorDeErrores.Clasificar("op", 500, new Dictionary<string, string>(), cuerpo));
            Assert.Equal(cuerpo, error.Mensaje);
        }

        [Theory]
        [InlineData(@"""\ud80""")]
        [InlineData("NaN")]
        [InlineData(@"{""a"":Infinity}")]
        public async Task UnDosXxConUnEscapeCortadoOConstantesSigueSiendoNoJson(string cuerpo)
        {
            var transporte = new TransporteFalso(TransporteFalso.Respuesta.Json(200, cuerpo));
            using var cliente = Cliente(transporte, maxReintentos: 3);

            var error = await Assert.ThrowsAsync<ErrorDeApi>(() => cliente.Certificaciones.V1.StatsAsync());

            Assert.Equal(PedidoTests.NoJson2xx, error.Mensaje);
            Assert.Single(transporte.Pedidos);
        }
    }
}
