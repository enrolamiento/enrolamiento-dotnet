using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// El decodificador propio (<see cref="Utf8"/>), regla U1: un U+FFFD por subparte maximal (Unicode, capítulo 3,
    /// tabla 3-7). Los esperados de <see cref="CadaBordeDeLaTabla37"/> salen de <c>bytes.decode('utf-8', 'replace')</c>
    /// de Python, el oráculo de sdk-conformance.
    /// </summary>
    public class Utf8Tests
    {
        [Theory]
        [InlineData("00", "0000")]
        [InlineData("7F", "007F")]
        [InlineData("80", "FFFD")]
        [InlineData("BF", "FFFD")]
        [InlineData("C0", "FFFD")]
        [InlineData("C1", "FFFD")]
        [InlineData("F5", "FFFD")]
        [InlineData("FF", "FFFD")]
        [InlineData("C2 80", "0080")]
        [InlineData("DF BF", "07FF")]
        [InlineData("C2 7F", "FFFD 007F")]
        [InlineData("C2 C0", "FFFD FFFD")]
        [InlineData("C2", "FFFD")]
        [InlineData("E0 A0 80", "0800")]
        [InlineData("E0 9F 80", "FFFD FFFD FFFD")]
        [InlineData("E0 BF BF", "0FFF")]
        [InlineData("E0 C0", "FFFD FFFD")]
        [InlineData("E0 A0", "FFFD")]
        [InlineData("E0 A0 7F", "FFFD 007F")]
        [InlineData("E1 80 80", "1000")]
        [InlineData("EC BF BF", "CFFF")]
        [InlineData("ED 80 80", "D000")]
        [InlineData("ED 9F BF", "D7FF")]
        [InlineData("ED A0 80", "FFFD FFFD FFFD")]
        [InlineData("ED BF BF", "FFFD FFFD FFFD")]
        [InlineData("EE 80 80", "E000")]
        [InlineData("EF BF BF", "FFFF")]
        [InlineData("EF BB BF", "FEFF")]
        [InlineData("EF BB", "FFFD")]
        [InlineData("E1 7F", "FFFD 007F")]
        [InlineData("E1 80 7F", "FFFD 007F")]
        [InlineData("E1 80 C0", "FFFD FFFD")]
        [InlineData("E1 C0 80", "FFFD FFFD FFFD")]
        [InlineData("F0 90 80 80", "10000")]
        [InlineData("F0 8F BF BF", "FFFD FFFD FFFD FFFD")]
        [InlineData("F0 BF BF BF", "3FFFF")]
        [InlineData("F0 C0", "FFFD FFFD")]
        [InlineData("F1 80 80 80", "40000")]
        [InlineData("F3 BF BF BF", "FFFFF")]
        [InlineData("F4 80 80 80", "100000")]
        [InlineData("F4 8F BF BF", "10FFFF")]
        [InlineData("F4 90 80 80", "FFFD FFFD FFFD FFFD")]
        [InlineData("F4 7F", "FFFD 007F")]
        [InlineData("F0 90 80", "FFFD")]
        [InlineData("F0 90", "FFFD")]
        [InlineData("F1 80 80 41", "FFFD 0041")]
        [InlineData("F4 8F BF 7F", "FFFD 007F")]
        [InlineData("F4 8F BF C0", "FFFD FFFD")]
        [InlineData("F8 88 80 80 80", "FFFD FFFD FFFD FFFD FFFD")]
        [InlineData("C0 AF", "FFFD FFFD")]
        [InlineData("E0 80 AF", "FFFD FFFD FFFD")]
        [InlineData("E2 82", "FFFD")]
        [InlineData("E2 82 41", "FFFD 0041")]
        [InlineData("F0 9F 98", "FFFD")]
        [InlineData("F0 9F 98 80", "1F600")]
        [InlineData("61 F1 80 80 E1 80 C2 62 80 63 80 BF 64", "0061 FFFD FFFD FFFD 0062 FFFD 0063 FFFD FFFD 0064")]
        [InlineData("80 80 80", "FFFD FFFD FFFD")]
        [InlineData("C2 C2 80", "FFFD 0080")]
        [InlineData("E2 E2 82 AC", "FFFD 20AC")]
        [InlineData("41 C3 B1 E2 82 AC F0 9F 98 80 42", "0041 00F1 20AC 1F600 0042")]
        public void CadaBordeDeLaTabla37(string bytes, string esperado)
        {
            var entrada = bytes.Split(' ').Select(b => Convert.ToByte(b, 16)).ToArray();
            var puntos = esperado.Split(' ').Select(p => Convert.ToInt32(p, 16)).ToArray();

            Assert.Equal(puntos, Conformance.CorpusUtf8Tests.CodePoints(Utf8.Decodificar(entrada)));
        }

        [Fact]
        public void LaTabla38DeUnicode()
        {
            var bytes = new byte[] { 0x61, 0xF1, 0x80, 0x80, 0xE1, 0x80, 0xC2, 0x62, 0x80, 0x63, 0x80, 0xBF, 0x64 };
            Assert.Equal("a\uFFFD\uFFFD\uFFFDb\uFFFDc\uFFFD\uFFFDd", Utf8.Decodificar(bytes));
        }

        [Fact]
        public void UnCuerpoVacioEsUnTextoVacio()
        {
            Assert.Equal("", Utf8.Decodificar(Array.Empty<byte>()));
        }

        [Fact]
        public void ElBomSeConserva()
        {
            Assert.Equal("\uFEFF{}", Utf8.Decodificar(new byte[] { 0xEF, 0xBB, 0xBF, 0x7B, 0x7D }));
        }

        /// <summary>Cada byte suelto, de 00 a FF: ASCII es su carácter, y todo lo demás un solo U+FFFD.</summary>
        [Fact]
        public void CadaByteSuelto()
        {
            for (var b = 0; b < 256; b++)
            {
                Assert.Equal(b < 0x80 ? ((char)b).ToString() : "\uFFFD", Utf8.Decodificar(new[] { (byte)b }));
            }
        }

        /// <summary>
        /// Todos los pares de bytes, y todas las secuencias de tres y de cuatro que empiezan con un byte inicial de la
        /// tabla 3-7 y siguen con bytes de borde, contra el <c>UTF8Encoding</c> de .NET (Core), que sí reemplaza por
        /// subparte maximal. En .NET Framework, que no lo garantiza, no hay contra qué comparar: la prueba no corre ahí.
        /// </summary>
        [Fact]
        public void CoincideConElUtf8EncodingDeDotNetCore()
        {
            if (RuntimeInformation.FrameworkDescription.StartsWith(".NET Framework", StringComparison.Ordinal)) return;
            var referencia = new UTF8Encoding(false, false);
            var bordes = new byte[] { 0x00, 0x41, 0x7F, 0x80, 0x8F, 0x90, 0x9F, 0xA0, 0xBF, 0xC0, 0xC1, 0xC2, 0xDF, 0xE0, 0xED, 0xEF, 0xF0, 0xF4, 0xF5, 0xFF };
            for (var a = 0; a < 256; a++)
            {
                for (var b = 0; b < 256; b++)
                {
                    var par = new[] { (byte)a, (byte)b };
                    Assert.Equal(referencia.GetString(par), Utf8.Decodificar(par));
                }
                if (a < 0xC2) continue;
                foreach (var b in bordes)
                {
                    foreach (var c in bordes)
                    {
                        var tres = new[] { (byte)a, b, c };
                        Assert.Equal(referencia.GetString(tres), Utf8.Decodificar(tres));
                        foreach (var d in bordes)
                        {
                            var cuatro = new[] { (byte)a, b, c, d };
                            Assert.Equal(referencia.GetString(cuatro), Utf8.Decodificar(cuatro));
                        }
                    }
                }
            }
        }

        /// <summary>Cada code point válido, codificado con <see cref="Encoding.UTF8"/>, vuelve igual (cada 7, y los bordes).</summary>
        [Fact]
        public void CadaCodePointValidoVuelveIgual()
        {
            var puntos = Enumerable.Range(0, 0x110000 / 7).Select(i => i * 7)
                .Concat(new[] { 0x7F, 0x80, 0x7FF, 0x800, 0xD7FF, 0xE000, 0xFFFD, 0xFEFF, 0xFFFF, 0x10000, 0x10FFFF })
                .Where(p => p < 0xD800 || p > 0xDFFF);
            foreach (var punto in puntos)
            {
                var texto = char.ConvertFromUtf32(punto);
                Assert.Equal(texto, Utf8.Decodificar(Encoding.UTF8.GetBytes(texto)));
            }
        }

        [Fact]
        public void ElCharsetNoCuenta()
        {
            // E9 es «é» en latin1, pero el SDK siempre lee UTF-8 (lo prueba también el vector con charset=iso-8859-1).
            Assert.Equal("Caf\uFFFD", Utf8.Decodificar(new byte[] { 0x43, 0x61, 0x66, 0xE9 }));
        }
    }
}
