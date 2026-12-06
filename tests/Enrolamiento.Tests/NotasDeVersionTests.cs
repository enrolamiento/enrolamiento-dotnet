using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Enrolamiento.ReleaseNotes;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// Las notas de una versión salen de su sección del CHANGELOG: <c>tools/ReleaseNotes</c> las extrae para el borrador
    /// de GitHub Release que arma el job <c>github-release</c> de <c>.github/workflows/release.yml</c>, y con
    /// <c>--verificar</c> frena la publicación si el título de la versión no trae su fecha.
    /// </summary>
    public class NotasDeVersionTests
    {
        private static readonly string DePrueba = string.Join("\n", new[]
        {
            "# Registro de cambios",
            "",
            "## Sin publicar",
            "",
            "- Lo que viene.",
            "",
            "## 1.1.0 - Sin publicar",
            "",
            "### Agregado",
            "",
            "- Lo nuevo.",
            "",
            "## 1.0.10 - 2026-11-02",
            "",
            "- La décima.",
            "",
            "## 1.0.1 - 2026-11-01",
            "",
            "### Corregido",
            "",
            "- Lo último del archivo.",
            "",
            "",
        });

        private static string ChangelogReal() =>
            File.ReadAllText(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(GeneratorTests.RutaDelContrato()))!, "CHANGELOG.md"));

        [Fact]
        public void LaUltimaSeccionTerminaAlFinalDelArchivo() =>
            Assert.Equal("### Corregido\n\n- Lo último del archivo.", NotasDeVersion.Notas(DePrueba, "1.0.1"));

        [Fact]
        public void UnaVersionSinPublicarSeExtraeIgualQueUnaConFecha() =>
            Assert.Equal("### Agregado\n\n- Lo nuevo.", NotasDeVersion.Notas(DePrueba, "1.1.0"));

        [Fact]
        public void UnaVersionNoSeConfundeConOtraQueLaTieneDePrefijo()
        {
            Assert.DoesNotContain("La décima", NotasDeVersion.Notas(DePrueba, "1.0.1"));
            Assert.Equal("- La décima.", NotasDeVersion.Notas(DePrueba, "1.0.10"));
        }

        [Fact]
        public void ConFinesDeLineaDeWindows() =>
            Assert.Equal("### Corregido\n\n- Lo último del archivo.", NotasDeVersion.Notas(DePrueba.Replace("\n", "\r\n"), "1.0.1"));

        [Fact]
        public void VersionAusenteLanza()
        {
            Assert.Equal("El CHANGELOG no tiene la versión 9.9.9",
                Assert.Throws<InvalidOperationException>(() => NotasDeVersion.Notas(DePrueba, "9.9.9")).Message);
            Assert.Equal("El CHANGELOG no tiene la versión 1.0",
                Assert.Throws<InvalidOperationException>(() => NotasDeVersion.Notas(DePrueba, "1.0")).Message);
        }

        [Fact]
        public void VerificarPublicableAceptaUnaVersionConFechaYRechazaUnaSinPublicar()
        {
            NotasDeVersion.VerificarPublicable(DePrueba, "1.0.1");
            Assert.Equal("El título de la versión 1.1.0 en el CHANGELOG no trae la fecha: «## 1.1.0 - Sin publicar»",
                Assert.Throws<InvalidOperationException>(() => NotasDeVersion.VerificarPublicable(DePrueba, "1.1.0")).Message);
            Assert.Contains("no trae la fecha",
                Assert.Throws<InvalidOperationException>(() => NotasDeVersion.VerificarPublicable("## 2.0.0\n", "2.0.0")).Message);
            Assert.Equal("El CHANGELOG no tiene la versión 9.9.9",
                Assert.Throws<InvalidOperationException>(() => NotasDeVersion.VerificarPublicable(DePrueba, "9.9.9")).Message);
        }

        [Fact]
        public void PorLineaDeComandosEscribeLasNotasDelChangelogDeLaCarpeta()
        {
            var carpeta = CarpetaConChangelog(DePrueba);
            try
            {
                var (codigo, salida, errores) = Ejecutar(carpeta, "1.1.0");
                Assert.Equal(0, codigo);
                Assert.Equal("### Agregado\n\n- Lo nuevo.\n", salida);
                Assert.Equal("", errores);
            }
            finally
            {
                Directory.Delete(carpeta, true);
            }
        }

        [Fact]
        public void PorLineaDeComandosUnaVersionAusenteSaleConUnoYElErrorEnStderr()
        {
            var carpeta = CarpetaConChangelog(DePrueba);
            try
            {
                var (codigo, salida, errores) = Ejecutar(carpeta, "9.9.9");
                Assert.Equal(1, codigo);
                Assert.Equal("", salida);
                Assert.Contains("El CHANGELOG no tiene la versión 9.9.9", errores);
            }
            finally
            {
                Directory.Delete(carpeta, true);
            }
        }

        [Fact]
        public void VerificarSaleConCeroSinEscribirSiLaVersionTieneFechaYConUnoSiDiceSinPublicar()
        {
            var carpeta = CarpetaConChangelog(DePrueba);
            try
            {
                var bien = Ejecutar(carpeta, "--verificar", "1.0.1");
                Assert.Equal((0, "", ""), bien);
                var mal = Ejecutar(carpeta, "--verificar", "1.1.0");
                Assert.Equal(1, mal.Codigo);
                Assert.Equal("", mal.Salida);
                Assert.Contains("Sin publicar", mal.Errores);
            }
            finally
            {
                Directory.Delete(carpeta, true);
            }
        }

        [Fact]
        public void SinArgumentosOConDemasiadosSaleConDosYElUso()
        {
            var carpeta = CarpetaConChangelog(DePrueba);
            try
            {
                Assert.Equal(2, Ejecutar(carpeta).Codigo);
                Assert.Equal(2, Ejecutar(carpeta, "--verificar").Codigo);
                var (codigo, _, errores) = Ejecutar(carpeta, "1.0.1", "1.0.10");
                Assert.Equal(2, codigo);
                Assert.Contains("Uso:", errores);
            }
            finally
            {
                Directory.Delete(carpeta, true);
            }
        }

        [Fact]
        public void SinChangelogSaleConUno()
        {
            var carpeta = Path.Combine(Path.GetTempPath(), "notas-de-version-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(carpeta);
            try
            {
                var (codigo, salida, errores) = Ejecutar(carpeta, "1.0.1");
                Assert.Equal(1, codigo);
                Assert.Equal("", salida);
                Assert.StartsWith("release-notes: ", errores);
            }
            finally
            {
                Directory.Delete(carpeta, true);
            }
        }

        /// <summary>
        /// Entre versiones, lo nuevo se anota en «## Sin publicar», o en «## X.Y.Z - Sin publicar» si la versión ya
        /// subió y falta etiquetarla; el día de publicar, ese título pasa a ser «## X.Y.Z - AAAA-MM-DD» (RELEASING.md).
        /// La primera sección del CHANGELOG es siempre una de las tres, y X.Y.Z es la versión del paquete.
        /// <c>--verificar</c> rechaza la de «Sin publicar», así que nada se publica sin fecha.
        /// </summary>
        [Fact]
        public void LaPrimeraSeccionDelChangelogRealEsSinPublicarOLaVersionDelPaqueteConFecha()
        {
            var primera = ChangelogReal().Replace("\r\n", "\n").Split('\n').First(l => l.StartsWith("## ", StringComparison.Ordinal));
            Assert.True(primera == "## Sin publicar" ||
                        primera == "## " + ClienteEnrolamiento.VERSION + " - Sin publicar" ||
                        Regex.IsMatch(primera, "^## " + Regex.Escape(ClienteEnrolamiento.VERSION) + @" - \d{4}-\d{2}-\d{2}$"),
                "Primera sección del CHANGELOG: «" + primera + "»");
        }

        private static string CarpetaConChangelog(string changelog)
        {
            var carpeta = Path.Combine(Path.GetTempPath(), "notas-de-version-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(carpeta);
            File.WriteAllText(Path.Combine(carpeta, "CHANGELOG.md"), changelog);
            return carpeta;
        }

        private static (int Codigo, string Salida, string Errores) Ejecutar(string carpeta, params string[] argumentos)
        {
            var salida = new StringWriter { NewLine = "\n" };
            var errores = new StringWriter { NewLine = "\n" };
            var codigo = NotasDeVersion.Ejecutar(argumentos, carpeta, salida, errores);
            return (codigo, salida.ToString(), errores.ToString());
        }
    }
}
