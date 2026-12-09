using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Enrolamiento.Tests.Fakes;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// Las invariantes de U1 y U3 (plan «Unicode mal formado», «Puertas de calidad»), como propiedades sobre entradas
    /// generadas con una semilla fija: identidad sobre UTF-8 válido, salida bien formada, no más U+FFFD que bytes
    /// inválidos, idempotencia, y una clasificación que nunca lanza fuera de <see cref="EnrolamientoError"/> ni deja
    /// <c>Mensaje</c> vacío o mal formado. Un generador sembrado y no FsCheck: es determinista, corre igual en
    /// <c>net8.0</c> y en <c>net48</c> y no suma FSharp.Core a las pruebas de .NET Framework. Si una propiedad falla,
    /// el mensaje trae la entrada.
    /// </summary>
    public class PropiedadesUnicodeTests
    {
        private const int Semilla = 20261209;
        private const int Iteraciones = 3000;

        /// <summary>Los bytes de borde de la tabla 3-7, para que los bytes al azar caigan seguido en los casos difíciles.</summary>
        private static readonly byte[] Bordes =
        {
            0x00, 0x22, 0x41, 0x5C, 0x7B, 0x7D, 0x7F, 0x80, 0x8F, 0x90, 0x9F, 0xA0, 0xBF, 0xC0, 0xC1, 0xC2, 0xDF, 0xE0,
            0xE1, 0xEC, 0xED, 0xEE, 0xEF, 0xF0, 0xF1, 0xF3, 0xF4, 0xF5, 0xFF,
        };

        private static byte[] BytesAlAzar(Random azar)
        {
            var bytes = new byte[azar.Next(0, 33)];
            for (var i = 0; i < bytes.Length; i++)
            {
                bytes[i] = azar.Next(3) == 0 ? (byte)azar.Next(256) : Bordes[azar.Next(Bordes.Length)];
            }
            return bytes;
        }

        private static string TextoValidoAlAzar(Random azar)
        {
            var texto = new StringBuilder();
            var largo = azar.Next(0, 20);
            for (var i = 0; i < largo; i++)
            {
                int punto;
                switch (azar.Next(5))
                {
                    case 0: punto = azar.Next(0, 0x80); break;
                    case 1: punto = azar.Next(0x80, 0x800); break;
                    case 2: punto = azar.Next(0x800, 0xD800); break;
                    case 3: punto = azar.Next(0xE000, 0x10000); break;
                    default: punto = azar.Next(0x10000, 0x110000); break;
                }
                texto.Append(char.ConvertFromUtf32(punto));
            }
            return texto.ToString();
        }

        private static string Hex(byte[] bytes) => BitConverter.ToString(bytes);

        internal static bool EstaBienFormado(string texto)
        {
            for (var i = 0; i < texto.Length; i++)
            {
                if (char.IsHighSurrogate(texto[i]) && i + 1 < texto.Length && char.IsLowSurrogate(texto[i + 1])) i++;
                else if (char.IsSurrogate(texto[i])) return false;
            }
            return true;
        }

        [Fact]
        public void IdentidadSobreUtf8Valido()
        {
            var azar = new Random(Semilla);
            for (var n = 0; n < Iteraciones; n++)
            {
                var texto = TextoValidoAlAzar(azar);
                Assert.Equal(texto, Utf8.Decodificar(Encoding.UTF8.GetBytes(texto)));
            }
        }

        [Fact]
        public void LaSalidaEstaBienFormadaYNoEsMasLargaQueLaEntrada()
        {
            var azar = new Random(Semilla + 1);
            for (var n = 0; n < Iteraciones; n++)
            {
                var bytes = BytesAlAzar(azar);
                var texto = Utf8.Decodificar(bytes);
                Assert.True(EstaBienFormado(texto), Hex(bytes));
                Assert.True(texto.Length <= bytes.Length, Hex(bytes));
            }
        }

        /// <summary>
        /// Cada carácter que no es U+FFFD sale de una secuencia válida de su largo en UTF-8, y cada U+FFFD de al menos
        /// un byte: los U+FFFD no pasan de los bytes que no formaron un carácter. Sin la secuencia <c>EF BF BD</c> (un
        /// U+FFFD válido) en la entrada, para poder contarlos.
        /// </summary>
        [Fact]
        public void NoHayMasU_FFFDQueBytesInvalidos()
        {
            var azar = new Random(Semilla + 2);
            var probados = 0;
            while (probados < Iteraciones)
            {
                var bytes = BytesAlAzar(azar);
                if (Hex(bytes).Contains("EF-BF-BD")) continue;
                probados++;
                var texto = Utf8.Decodificar(bytes);
                var reemplazos = texto.Count(c => c == '\uFFFD');
                var validos = Encoding.UTF8.GetByteCount(texto.Replace("\uFFFD", ""));
                Assert.True(reemplazos <= bytes.Length - validos, Hex(bytes));
                Assert.True(reemplazos >= (bytes.Length - validos + 3) / 4, Hex(bytes));
            }
        }

        [Fact]
        public void DecodificarEsIdempotente()
        {
            var azar = new Random(Semilla + 3);
            for (var n = 0; n < Iteraciones; n++)
            {
                var bytes = BytesAlAzar(azar);
                var texto = Utf8.Decodificar(bytes);
                Assert.Equal(texto, Utf8.Decodificar(Encoding.UTF8.GetBytes(texto)));
            }
        }

        private static readonly string[] PiezasDeJson =
        {
            "\"", "\\", "\\u", "\\ud800", "\\udbff", "\\udc00", "\\uDFFF", "\\ud83d", "\\ude00", "\\u0041", "\\\\", "\\\"", "d800", "u",
            "a", "{", "}", "[", "]", ":", ",", "1", " ", "null", "\\n", "\\uFFFD", "\\u12",
        };

        private static string JsonAlAzar(Random azar)
        {
            var texto = new StringBuilder();
            var piezas = azar.Next(0, 16);
            for (var i = 0; i < piezas; i++) texto.Append(PiezasDeJson[azar.Next(PiezasDeJson.Length)]);
            // La mitad de las veces, dentro de un texto JSON, para que lo leído sea JSON seguido.
            return azar.Next(2) == 0 ? texto.ToString() : "{\"k\":\"" + texto + "\"}";
        }

        private static bool EsJson(string texto)
        {
            try
            {
                using var documento = JsonDocument.Parse(texto);
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        private static readonly Regex EscapeDeSurrogate = new Regex(@"\\u[dD][89abcdefABCDEF]", RegexOptions.CultureInvariant);

        /// <summary>
        /// El escáner no cambia el largo ni la estructura (un JSON sigue siéndolo, y lo que no lo era tampoco), es
        /// idempotente, no toca un texto sin escapes de surrogate, y lo que lee el parser después está bien formado.
        /// </summary>
        [Fact]
        public void ElEscanerConservaLaEstructuraYEsIdempotente()
        {
            var azar = new Random(Semilla + 4);
            var json = 0;
            for (var n = 0; n < Iteraciones; n++)
            {
                var texto = JsonAlAzar(azar);
                var salida = EscanerJson.SinSurrogatesSueltos(texto);
                Assert.Equal(texto.Length, salida.Length);
                Assert.Equal(salida, EscanerJson.SinSurrogatesSueltos(salida));
                if (!EscapeDeSurrogate.IsMatch(texto)) Assert.Same(texto, salida);
                var esJson = EsJson(texto);
                Assert.True(esJson == EsJson(salida), texto);
                if (!esJson) continue;
                json++;
                var datos = Assert.NotNull(Json.Leer(texto));
                foreach (var cadena in Cadenas(datos)) Assert.True(EstaBienFormado(cadena), texto);
            }
            Assert.True(json > Iteraciones / 10, "pocos casos JSON: " + json);
        }

        private static IEnumerable<string> Cadenas(JsonElement valor)
        {
            switch (valor.ValueKind)
            {
                case JsonValueKind.String:
                    yield return valor.GetString()!;
                    break;
                case JsonValueKind.Object:
                    foreach (var propiedad in valor.EnumerateObject())
                    {
                        yield return propiedad.Name;
                        foreach (var cadena in Cadenas(propiedad.Value)) yield return cadena;
                    }
                    break;
                case JsonValueKind.Array:
                    foreach (var elemento in valor.EnumerateArray())
                    {
                        foreach (var cadena in Cadenas(elemento)) yield return cadena;
                    }
                    break;
            }
        }

        private static readonly int[] Statuses = { 200, 201, 204, 400, 401, 403, 404, 409, 422, 429, 500, 502, 503, 504 };

        private static byte[] CuerpoAlAzar(Random azar)
        {
            var basura = BytesAlAzar(azar);
            var json = Encoding.UTF8.GetBytes(JsonAlAzar(azar));
            switch (azar.Next(6))
            {
                case 0: return basura;
                case 1: return json;
                case 2: return Concatenar(Encoding.UTF8.GetBytes("{\"Message\":\""), basura, Encoding.UTF8.GetBytes("\"}"));
                case 3: return Concatenar(Encoding.UTF8.GetBytes("CERT_ERROR:"), basura);
                case 4: return Concatenar(new byte[] { 0xEF, 0xBB, 0xBF }, json);
                default: return Concatenar(Encoding.UTF8.GetBytes("{\"Message\":"), json, Encoding.UTF8.GetBytes("}"));
            }
        }

        private static byte[] Concatenar(params byte[][] partes) => partes.SelectMany(p => p).ToArray();

        /// <summary>
        /// Por el camino real (transporte falso, cliente y capa tipada): con cualquier cuerpo y cualquier status, la
        /// llamada termina bien o lanza un <see cref="EnrolamientoError"/>; un <see cref="ErrorDeApi"/> trae un
        /// <c>Mensaje</c> que no está en blanco y que, como <c>Codigo</c> y <c>Subcodigo</c>, está bien formado.
        /// </summary>
        [Fact]
        public async Task LaClasificacionNuncaLanzaFueraDeLaJerarquiaNiDejaMensajeVacio()
        {
            var azar = new Random(Semilla + 5);
            const int casos = 1500;
            var entradas = new List<(int Status, byte[] Cuerpo, string? Codigo)>();
            for (var n = 0; n < casos; n++)
            {
                var codigo = azar.Next(4) == 0 ? (azar.Next(2) == 0 ? "CERT_ERROR" : " ") : null;
                entradas.Add((Statuses[azar.Next(Statuses.Length)], CuerpoAlAzar(azar), codigo));
            }
            var transporte = new TransporteFalso(entradas.Select(e => TransporteFalso.Respuesta.ConBytes(e.Status, e.Cuerpo,
                e.Codigo is null ? null : new Dictionary<string, string> { ["X-Codigo-Error"] = e.Codigo })).ToArray());
            using var http = new HttpClient(transporte);
            using var cliente = new ClienteEnrolamiento(new OpcionesCliente
            {
                Usuario = "11111111-1",
                Apikey = "apikey-de-prueba",
                MaxReintentos = 0,
                HttpClient = http,
            });
            var parametros = new Dictionary<string, object?> { ["rut"] = "11111111-1" };
            foreach (var entrada in entradas)
            {
                var donde = entrada.Status + " " + Hex(entrada.Cuerpo);
                try
                {
                    var respuesta = await cliente.EnviarAsync("certificaciones_v1_consultar", parametros, null, CancellationToken.None);
                    Assert.InRange(respuesta.Status, 200, 299);
                    try
                    {
                        ClienteEnrolamiento.LeerRespuesta<Certificacion>("certificaciones_v1_consultar", respuesta);
                        ClienteEnrolamiento.LeerRespuesta<Estadisticas>("certificaciones_v1_stats", respuesta);
                    }
                    catch (ErrorDeApi error)
                    {
                        Revisar(error, donde);
                    }
                }
                catch (Exception error)
                {
                    Assert.True(error is EnrolamientoError, donde + ": " + error.GetType().Name);
                    if (error is ErrorDeApi deApi) Revisar(deApi, donde);
                }
            }
            Assert.Equal(casos, transporte.Pedidos.Count);
        }

        private static void Revisar(ErrorDeApi error, string donde)
        {
            Assert.True(ClasificadorDeErrores.Recortar(error.Mensaje).Length > 0, donde);
            Assert.True(EstaBienFormado(error.Mensaje), donde);
            Assert.True(error.Codigo is null || EstaBienFormado(error.Codigo), donde);
            Assert.True(error.Subcodigo is null || EstaBienFormado(error.Subcodigo), donde);
            Assert.True(EstaBienFormado(error.Cuerpo), donde);
        }
    }
}
