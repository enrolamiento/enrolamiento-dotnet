using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Enrolamiento.Tests.Fakes;
using Xunit;
using Xunit.Abstractions;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// Las pruebas de tiempo corren solas: ninguna otra prueba compite por la máquina mientras se mide.
    /// </summary>
    [CollectionDefinition(Nombre, DisableParallelization = true)]
    public class RendimientoCollection
    {
        public const string Nombre = "Rendimiento";
    }

    /// <summary>
    /// Cuerpos de 10 MB por el camino real (transporte falso, cliente, U1, U2, U3 y la clasificación): todo <c>80</c>,
    /// todo <c>C2</c>, ASCII válido y un texto JSON con 10⁵ escapes <c>\ud800</c>. Cada uno, como 2xx y como 500,
    /// tarda menos de 2 s y menos de 3 veces el ASCII válido del mismo status (más 100 ms de margen para el ruido de
    /// una medida corta): el tiempo es lineal, sin retrocesos.
    /// </summary>
    [Collection(RendimientoCollection.Nombre)]
    public class RendimientoUnicodeTests
    {
        private const int Tamano = 10 * 1024 * 1024;
        private readonly ITestOutputHelper _salida;

        public RendimientoUnicodeTests(ITestOutputHelper salida)
        {
            _salida = salida;
        }

        private static byte[] Repetido(byte valor)
        {
            var bytes = new byte[Tamano];
            for (var i = 0; i < bytes.Length; i++) bytes[i] = valor;
            return bytes;
        }

        /// <summary>Un texto JSON de 10 MB: ASCII, o con un <c>\ud800</c> cada 100 caracteres (10⁵ en total).</summary>
        private static byte[] TextoJson(bool conSurrogates)
        {
            var texto = new StringBuilder(Tamano);
            texto.Append('"');
            var bloque = conSurrogates ? @"\ud800" + new string('x', 94) : new string('x', 100);
            for (var i = 0; i < 100000; i++) texto.Append(bloque);
            while (texto.Length < Tamano - 1) texto.Append('x');
            texto.Append('"');
            return Encoding.ASCII.GetBytes(texto.ToString());
        }

        private static async Task<long> Medir(int status, byte[] cuerpo)
        {
            var mejor = long.MaxValue;
            for (var vuelta = 0; vuelta < 3; vuelta++)
            {
                var transporte = new TransporteFalso(TransporteFalso.Respuesta.ConBytes(status, cuerpo));
                using var http = new HttpClient(transporte);
                using var cliente = new ClienteEnrolamiento(new OpcionesCliente
                {
                    Usuario = "11111111-1",
                    Apikey = "apikey-de-prueba",
                    MaxReintentos = 0,
                    TimeoutMs = 60000,
                    HttpClient = http,
                });
                var reloj = Stopwatch.StartNew();
                try
                {
                    var respuesta = await cliente.EnviarAsync(
                        "certificaciones_v1_consultar", new Dictionary<string, object?> { ["rut"] = "11111111-1" }, null, CancellationToken.None);
                    Assert.NotNull(respuesta.Datos);
                }
                catch (ErrorDeApi error)
                {
                    Assert.NotEmpty(error.Mensaje);
                }
                reloj.Stop();
                mejor = Math.Min(mejor, reloj.ElapsedMilliseconds);
            }
            return mejor;
        }

        [Theory]
        [InlineData(200)]
        [InlineData(500)]
        public async Task DiezMegasSonLineales(int status)
        {
            var ascii = await Medir(status, TextoJson(false));
            var casos = new Dictionary<string, byte[]>
            {
                ["todo 80"] = Repetido(0x80),
                ["todo C2"] = Repetido(0xC2),
                ["10^5 escapes \\ud800"] = TextoJson(true),
            };
            _salida.WriteLine($"{status}, ASCII válido: {ascii} ms");
            Assert.True(ascii < 2000, $"ASCII válido: {ascii} ms");
            foreach (var caso in casos)
            {
                var ms = await Medir(status, caso.Value);
                _salida.WriteLine($"{status}, {caso.Key}: {ms} ms");
                Assert.True(ms < 2000, $"{caso.Key}: {ms} ms");
                Assert.True(ms < 3 * ascii + 100, $"{caso.Key}: {ms} ms, más de 3 veces el ASCII válido ({ascii} ms)");
            }
        }

        /// <summary>El decodificador y el escáner solos, sin el resto del camino.</summary>
        [Fact]
        public void ElDecodificadorYElEscanerSolos()
        {
            var ascii = Medir(() => Utf8.Decodificar(TextoJson(false)));
            foreach (var bytes in new[] { Repetido(0x80), Repetido(0xC2), TextoJson(true) })
            {
                var ms = Medir(() => Utf8.Decodificar(bytes));
                Assert.True(ms < 2000 && ms < 3 * ascii + 100, $"decodificar: {ms} ms; ASCII válido: {ascii} ms");
            }
            var conSurrogates = Encoding.ASCII.GetString(TextoJson(true));
            var sinSurrogates = Encoding.ASCII.GetString(TextoJson(false));
            var base_ = Medir(() => EscanerJson.SinSurrogatesSueltos(sinSurrogates));
            var escaneo = Medir(() => EscanerJson.SinSurrogatesSueltos(conSurrogates));
            _salida.WriteLine($"escáner: {escaneo} ms; sin surrogates: {base_} ms");
            Assert.True(escaneo < 2000 && escaneo < 3 * base_ + 100, $"escáner: {escaneo} ms; sin surrogates: {base_} ms");
        }

        private static long Medir(Action accion)
        {
            var mejor = long.MaxValue;
            for (var vuelta = 0; vuelta < 3; vuelta++)
            {
                var reloj = Stopwatch.StartNew();
                accion();
                mejor = Math.Min(mejor, reloj.ElapsedMilliseconds);
            }
            return mejor;
        }
    }
}
