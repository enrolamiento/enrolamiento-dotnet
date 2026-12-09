using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Enrolamiento.ReleaseNotes;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// <c>borradores</c> de <c>tools/ReleaseNotes</c>: qué borradores de GitHub Release publica el flujo
    /// <c>Publish drafts</c> (<c>.github/workflows/publicar-borradores.yml</c>). Sin red: las releases, el
    /// <c>index.json</c> de nuget.org y las etiquetas llegan en archivos. Las versiones son 7.x, que el paquete no tiene.
    /// </summary>
    public sealed class BorradoresTests : IDisposable
    {
        private const string Sha = "be1e599d8649c93bbc3f014d26542e9cd6851338";

        private readonly List<string> archivos = new List<string>();

        public void Dispose()
        {
            foreach (var archivo in archivos) File.Delete(archivo);
        }

        [Fact]
        public void SinBorradoresNoPublicaNadaNiLeeNuget()
        {
            var (codigo, salida, errores) = Correr(
                new[] { Release("v7.2.0", borrador: false), Release("v7.1.2", borrador: false) },
                "esto no es JSON y no se lee",
                new string[0]);

            Assert.Equal(0, codigo);
            Assert.Equal("", salida);
            Assert.Contains("No hay borradores.", errores);
        }

        [Fact]
        public void UnaListaVaciaTampocoPublicaNada()
        {
            var (codigo, salida, _) = Correr(new string[0], "no se lee", new string[0]);

            Assert.Equal(0, codigo);
            Assert.Equal("", salida);
        }

        [Fact]
        public void PublicaElBorradorQueNugetTieneYCuyaEtiquetaExiste()
        {
            var (codigo, salida, errores) = Correr(
                new[] { Release("v7.3.0"), Release("v7.2.0", borrador: false) },
                Indice("7.2.0", "7.3.0"),
                new[] { "v7.3.0", "v7.2.0" });

            Assert.Equal(0, codigo);
            Assert.Equal("v7.3.0\n", salida);
            Assert.Contains("v7.3.0: nuget.org ya la tiene y la etiqueta existe; se publica.", errores);
        }

        [Fact]
        public void DejaElBorradorQueNugetTodaviaNoTiene()
        {
            var (codigo, salida, errores) = Correr(new[] { Release("v7.3.0") }, Indice("7.2.0"), new[] { "v7.3.0" });

            Assert.Equal(0, codigo);
            Assert.Equal("", salida);
            Assert.Contains("v7.3.0: queda como borrador, nuget.org todavía no la tiene.", errores);
        }

        [Fact]
        public void DejaElBorradorSinEtiqueta()
        {
            var (codigo, salida, errores) = Correr(new[] { Release("v7.3.0") }, Indice("7.3.0"), new[] { "v7.2.0" });

            Assert.Equal(0, codigo);
            Assert.Equal("", salida);
            Assert.Contains("la etiqueta no existe en el repositorio", errores);
        }

        [Theory]
        [InlineData("7.3.0")]
        [InlineData("v7.3")]
        [InlineData("v7.3.0-rc.1")]
        [InlineData("v00.3.0")]
        [InlineData("notas")]
        [InlineData("v7.3.0 ")]
        [InlineData("V7.3.0")]
        public void DejaElBorradorCuyaEtiquetaNoEsUnaVersion(string etiqueta)
        {
            var version = etiqueta.TrimStart('v', 'V').Trim();
            var (codigo, salida, errores) = Correr(new[] { Release(etiqueta) }, Indice(version, "7.3.0-rc.1"), new[] { etiqueta });

            Assert.Equal(0, codigo);
            Assert.Equal("", salida);
            Assert.Contains("su etiqueta no es vX.Y.Z", errores);
        }

        [Fact]
        public void DejaElBorradorConOtroTitulo()
        {
            var (codigo, salida, errores) = Correr(
                new[] { "{\"tagName\":\"v7.3.0\",\"name\":\"Versión 7.3.0\",\"isDraft\":true}" },
                Indice("7.3.0"),
                new[] { "v7.3.0" });

            Assert.Equal(0, codigo);
            Assert.Equal("", salida);
            Assert.Contains("su título no es v7.3.0", errores);
        }

        [Fact]
        public void LaVersionDeNugetSeComparaSinLaV()
        {
            var (codigo, salida, _) = Correr(new[] { Release("v7.3.0") }, Indice("v7.3.0"), new[] { "v7.3.0" });

            Assert.Equal(0, codigo);
            Assert.Equal("", salida);
        }

        [Fact]
        public void VariosBorradoresEnElOrdenDeLaLista()
        {
            var (codigo, salida, errores) = Correr(
                new[] { Release("v7.4.0"), Release("v7.3.1"), Release("v7.3.0") },
                Indice("7.3.0", "7.3.1"),
                new[] { "v7.4.0", "v7.3.1", "v7.3.0" });

            Assert.Equal(0, codigo);
            Assert.Equal("v7.3.1\nv7.3.0\n", salida);
            Assert.Contains("v7.4.0: queda como borrador", errores);
        }

        [Fact]
        public void LasEtiquetasSonLasDeGitLsRemote()
        {
            var etiquetas = Sha + "\trefs/tags/v7.3.0x\n" + Sha + "\trefs/tags/v7.3.0^{}\n" + Sha + "\trefs/heads/v7.3.0\nv7.3.0\n";

            var (codigo, salida, errores) = CorrerConTexto("[" + Release("v7.3.0") + "]", Indice("7.3.0"), etiquetas);
            Assert.Equal(0, codigo);
            Assert.Equal("", salida);
            Assert.Contains("la etiqueta no existe", errores);

            (codigo, salida, _) = CorrerConTexto("[" + Release("v7.3.0") + "]", Indice("7.3.0"),
                etiquetas.Replace("\n", "\r\n") + Sha + "\trefs/tags/v7.3.0\r\n");
            Assert.Equal(0, codigo);
            Assert.Equal("v7.3.0\n", salida);
        }

        [Theory]
        [InlineData("no es JSON")]
        [InlineData("{}")]
        [InlineData("{\"versions\":\"7.3.0\"}")]
        [InlineData("[\"7.3.0\"]")]
        public void UnIndiceSinVersionesSaleConDos(string indice)
        {
            var (codigo, salida, errores) = Correr(new[] { Release("v7.3.0") }, indice, new[] { "v7.3.0" });

            Assert.Equal(2, codigo);
            Assert.Equal("", salida);
            Assert.Contains("el index.json de nuget.org no trae la lista versions", errores);
        }

        [Theory]
        [InlineData("no es JSON")]
        [InlineData("{\"tagName\":\"v7.3.0\"}")]
        [InlineData("[{\"tagName\":\"v7.3.0\",\"name\":\"v7.3.0\"}]")]
        [InlineData("[{\"tagName\":\"v7.3.0\",\"name\":\"v7.3.0\",\"isDraft\":\"true\"}]")]
        [InlineData("[1]")]
        public void UnaListaDeReleasesMalFormadaSaleConDos(string releases)
        {
            var (codigo, salida, _) = CorrerConTexto(releases, Indice("7.3.0"), "");

            Assert.Equal(2, codigo);
            Assert.Equal("", salida);
        }

        [Fact]
        public void ArgumentosOArchivosQueFaltanSalenConDos()
        {
            var (codigo, _, errores) = Ejecutar(new[] { "solo-uno.json" });
            Assert.Equal(2, codigo);
            Assert.StartsWith("Uso:", errores);

            var falta = Path.Combine(Path.GetTempPath(), "no-existe-" + Guid.NewGuid().ToString("N"));
            (codigo, _, errores) = Ejecutar(new[] { falta, falta, falta });
            Assert.Equal(2, codigo);
            Assert.Contains("no se pudo leer", errores);
        }

        private static string Release(string etiqueta, bool borrador = true) =>
            "{\"tagName\":\"" + etiqueta + "\",\"name\":\"" + etiqueta + "\",\"isDraft\":" + (borrador ? "true" : "false") + "}";

        private static string Indice(params string[] versiones) =>
            "{\"versions\":[" + string.Join(",", versiones.Select(v => "\"" + v + "\"")) + "]}";

        private (int Codigo, string Salida, string Errores) Correr(string[] releases, string indice, string[] etiquetas) =>
            CorrerConTexto("[" + string.Join(",", releases) + "]", indice,
                string.Concat(etiquetas.Select(e => Sha + "\trefs/tags/" + e + "\n")));

        private (int Codigo, string Salida, string Errores) CorrerConTexto(string releases, string indice, string etiquetas) =>
            Ejecutar(new[] { Archivo(releases), Archivo(indice), Archivo(etiquetas) });

        private string Archivo(string texto)
        {
            var archivo = Path.GetTempFileName();
            File.WriteAllText(archivo, texto);
            archivos.Add(archivo);
            return archivo;
        }

        private static (int Codigo, string Salida, string Errores) Ejecutar(string[] argumentos)
        {
            var salida = new StringWriter { NewLine = "\n" };
            var errores = new StringWriter { NewLine = "\n" };
            var codigo = Borradores.Ejecutar(argumentos, salida, errores);
            return (codigo, salida.ToString(), errores.ToString());
        }
    }
}
