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
    /// tarda menos de 2 s, y menos de 6 veces lo que tarda el mismo cuerpo con la cuarta parte del tamaño (más 100 ms
    /// de margen para el ruido de una medida corta): el tiempo es lineal, sin retrocesos. Con tiempo lineal, cuatro
    /// veces el tamaño es cuatro veces el tiempo; con tiempo cuadrático, dieciséis.
    /// <para>
    /// Cada cuerpo se compara consigo mismo, no con el ASCII válido: el camino de ASCII está vectorizado, y cuánto
    /// más rápido es que el de bytes mal formados depende de la máquina, no de que el tiempo sea lineal.
    /// </para>
    /// </summary>
    [Collection(RendimientoCollection.Nombre)]
    public class RendimientoUnicodeTests
    {
        private const int Tamano = 10 * 1024 * 1024;
        private const int Cuarto = Tamano / 4;
        private readonly ITestOutputHelper _salida;

        public RendimientoUnicodeTests(ITestOutputHelper salida)
        {
            _salida = salida;
        }

        private static byte[] Repetido(byte valor, int tamano)
        {
            var bytes = new byte[tamano];
            for (var i = 0; i < bytes.Length; i++) bytes[i] = valor;
            return bytes;
        }

        /// <summary>
        /// Un texto JSON de <paramref name="tamano"/> bytes: ASCII, o con un <c>\ud800</c> cada 100 caracteres en el
        /// primer 95 % (10⁵ en los 10 MB).
        /// </summary>
        private static byte[] TextoJson(bool conSurrogates, int tamano)
        {
            var texto = new StringBuilder(tamano);
            texto.Append('"');
            var bloque = conSurrogates ? @"\ud800" + new string('x', 94) : new string('x', 100);
            var bloques = (int)(100000L * tamano / Tamano);
            for (var i = 0; i < bloques; i++) texto.Append(bloque);
            while (texto.Length < tamano - 1) texto.Append('x');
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

        /// <summary>Los cuerpos que se miden: cada uno se arma con el tamaño que se le pida.</summary>
        private static readonly Dictionary<string, Func<int, byte[]>> Casos = new Dictionary<string, Func<int, byte[]>>
        {
            ["ASCII válido"] = tamano => TextoJson(false, tamano),
            ["todo 80"] = tamano => Repetido(0x80, tamano),
            ["todo C2"] = tamano => Repetido(0xC2, tamano),
            ["10^5 escapes \\ud800"] = tamano => TextoJson(true, tamano),
        };

        private static void EsLineal(string que, long entero, long cuarto)
        {
            Assert.True(entero < 2000, $"{que}: {entero} ms");
            Assert.True(
                entero < 6 * cuarto + 100,
                $"{que}: {entero} ms con 10 MB, más de 6 veces lo que tarda con 2,5 MB ({cuarto} ms)");
        }

        [Theory]
        [InlineData(200)]
        [InlineData(500)]
        public async Task DiezMegasSonLineales(int status)
        {
            foreach (var caso in Casos)
            {
                var cuarto = await Medir(status, caso.Value(Cuarto));
                var entero = await Medir(status, caso.Value(Tamano));
                _salida.WriteLine($"{status}, {caso.Key}: {entero} ms con 10 MB, {cuarto} ms con 2,5 MB");
                EsLineal(caso.Key, entero, cuarto);
            }
        }

        /// <summary>El decodificador y el escáner solos, sin el resto del camino.</summary>
        [Fact]
        public void ElDecodificadorYElEscanerSolos()
        {
            foreach (var caso in Casos)
            {
                var chico = caso.Value(Cuarto);
                var grande = caso.Value(Tamano);
                var cuarto = Medir(() => Utf8.Decodificar(chico));
                var entero = Medir(() => Utf8.Decodificar(grande));
                _salida.WriteLine($"decodificar, {caso.Key}: {entero} ms con 10 MB, {cuarto} ms con 2,5 MB");
                EsLineal("decodificar, " + caso.Key, entero, cuarto);
            }
            foreach (var conSurrogates in new[] { false, true })
            {
                var chico = Encoding.ASCII.GetString(TextoJson(conSurrogates, Cuarto));
                var grande = Encoding.ASCII.GetString(TextoJson(conSurrogates, Tamano));
                var cuarto = Medir(() => EscanerJson.SinSurrogatesSueltos(chico));
                var entero = Medir(() => EscanerJson.SinSurrogatesSueltos(grande));
                var que = conSurrogates ? "escáner, con surrogates" : "escáner, sin surrogates";
                _salida.WriteLine($"{que}: {entero} ms con 10 MB, {cuarto} ms con 2,5 MB");
                EsLineal(que, entero, cuarto);
            }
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
