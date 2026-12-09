using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Enrolamiento.ReleaseNotes;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// <c>preparar X.Y.Z</c> de <c>tools/ReleaseNotes</c>, el paso 1 de <c>RELEASING.md</c>: sube la versión, fecha el
    /// CHANGELOG dejando arriba un <c>## Sin publicar</c> vacío, pasa la API a <c>PublicAPI.Shipped.txt</c> y pone la
    /// línea base del paquete. Si algo no se puede, no toca ningún archivo. Ninguna prueba va a la red.
    /// </summary>
    public class PreparacionTests
    {
        private const string Fecha = "2026-12-24";

        private static Dictionary<string, string> Repositorio() => new Dictionary<string, string>
        {
            ["CHANGELOG.md"] = Texto(
                "# Registro de cambios",
                "",
                "## Sin publicar",
                "",
                "### Agregado",
                "",
                "- Lo nuevo.",
                "",
                "## 1.2.0 - 2026-11-01",
                "",
                "- La anterior.",
                ""),
            ["Directory.Build.props"] = Texto(
                "<Project>",
                "  <PropertyGroup>",
                "    <SystemTextJsonVersion>10.0.15</SystemTextJsonVersion>",
                "    <VersionDelPaquete>1.2.0</VersionDelPaquete>",
                "  </PropertyGroup>",
                "</Project>",
                ""),
            ["src/Enrolamiento/ClienteEnrolamiento.cs"] = Texto(
                "public static readonly string VERSION = \"1.2.0\";",
                "public static readonly string VERSION_DEL_CONTRATO = \"1.2.0\";",
                ""),
            ["tests/Enrolamiento.Tests/ConstantesTests.cs"] = Texto(
                "Assert.Equal(\"1.2.0\", ClienteEnrolamiento.VERSION);",
                "Assert.Equal(\"1.2.0\", ClienteEnrolamiento.VERSION_DEL_CONTRATO);",
                ""),
            ["tests/Enrolamiento.Tests/PedidoTests.cs"] = Texto(
                "Assert.Equal(\"enrolamiento-dotnet/1.2.0\", pedido.Cabecera(\"User-Agent\"));",
                ""),
            ["src/Enrolamiento/Enrolamiento.csproj"] = Texto(
                "<Project>",
                "  <PropertyGroup>",
                "    <PackageValidationBaselineVersion>1.1.0</PackageValidationBaselineVersion>",
                "  </PropertyGroup>",
                "</Project>",
                ""),
            ["src/Enrolamiento/PublicAPI.Shipped.txt"] = Texto(
                "#nullable enable",
                "Enrolamiento.B",
                "Enrolamiento.Z.get -> int",
                ""),
            ["src/Enrolamiento/PublicAPI.Unshipped.txt"] = Texto(
                "#nullable enable",
                "Enrolamiento.a",
                "*REMOVED*Enrolamiento.Z.get -> int",
                "Enrolamiento.Z.get -> long",
                ""),
            ["src/Enrolamiento/Generated/PublicAPI.Unshipped.txt"] = Texto(
                "#nullable enable",
                "Enrolamiento.C",
                "Enrolamiento.B_",
                ""),
        };

        [Fact]
        public void PreparaLaVersionEnTodosLosArchivos()
        {
            using var repo = new RepoDePrueba(Repositorio());
            var (codigo, salida, errores) = repo.Ejecutar("1.3.0", "--fecha", Fecha, "--linea-base", "1.2.0");

            Assert.Equal("", errores);
            Assert.Equal(0, codigo);
            Assert.Contains("Versión 1.3.0 preparada (antes 1.2.0)", salida);
            Assert.Contains("1 quitadas", salida);
            var antes = Repositorio();
            var despues = repo.Leer();
            Assert.Equal(Texto(
                "# Registro de cambios",
                "",
                "## Sin publicar",
                "",
                "## 1.3.0 - 2026-12-24",
                "",
                "### Agregado",
                "",
                "- Lo nuevo.",
                "",
                "## 1.2.0 - 2026-11-01",
                "",
                "- La anterior.",
                ""), despues["CHANGELOG.md"]);
            Assert.Equal(antes["Directory.Build.props"].Replace("1.2.0", "1.3.0"), despues["Directory.Build.props"]);
            // Solo VERSION: la versión del contrato es otra, aunque hoy coincida.
            Assert.Equal(Texto(
                "public static readonly string VERSION = \"1.3.0\";",
                "public static readonly string VERSION_DEL_CONTRATO = \"1.2.0\";",
                ""), despues["src/Enrolamiento/ClienteEnrolamiento.cs"]);
            Assert.Equal(Texto(
                "Assert.Equal(\"1.3.0\", ClienteEnrolamiento.VERSION);",
                "Assert.Equal(\"1.2.0\", ClienteEnrolamiento.VERSION_DEL_CONTRATO);",
                ""), despues["tests/Enrolamiento.Tests/ConstantesTests.cs"]);
            Assert.Equal(antes["tests/Enrolamiento.Tests/PedidoTests.cs"].Replace("1.2.0", "1.3.0"), despues["tests/Enrolamiento.Tests/PedidoTests.cs"]);
            Assert.Equal(antes["src/Enrolamiento/Enrolamiento.csproj"].Replace("1.1.0", "1.2.0"), despues["src/Enrolamiento/Enrolamiento.csproj"]);
            // Orden ordinal, el de LC_ALL=C sort: las mayúsculas y el '_' antes que las minúsculas.
            Assert.Equal(Texto(
                "#nullable enable",
                "Enrolamiento.B",
                "Enrolamiento.B_",
                "Enrolamiento.C",
                "Enrolamiento.Z.get -> long",
                "Enrolamiento.a",
                ""), despues["src/Enrolamiento/PublicAPI.Shipped.txt"]);
            Assert.Equal("#nullable enable\n", despues["src/Enrolamiento/PublicAPI.Unshipped.txt"]);
            Assert.Equal("#nullable enable\n", despues["src/Enrolamiento/Generated/PublicAPI.Unshipped.txt"]);
        }

        /// <summary>El CHANGELOG que deja <c>preparar</c>, con la sección vacía arriba, sirve para las notas y para <c>--verificar</c>.</summary>
        [Fact]
        public void LaSeccionSinPublicarVaciaNoMolestaALasNotas()
        {
            using var repo = new RepoDePrueba(Repositorio());
            Assert.Equal(0, repo.Ejecutar("1.3.0", "--fecha", Fecha, "--linea-base", "1.2.0").Codigo);
            var changelog = repo.Leer()["CHANGELOG.md"];

            Assert.Equal("### Agregado\n\n- Lo nuevo.", NotasDeVersion.Notas(changelog, "1.3.0"));
            Assert.Equal("- La anterior.", NotasDeVersion.Notas(changelog, "1.2.0"));
            NotasDeVersion.VerificarPublicable(changelog, "1.3.0");
            NotasDeVersion.VerificarPublicable(changelog, "1.2.0");
        }

        [Theory]
        [InlineData("v1.3.0")]
        [InlineData("1.3")]
        [InlineData("1.3.0.0")]
        [InlineData("1.3.0-beta.1")]
        [InlineData("1.3.0+abc")]
        [InlineData("01.3.0")]
        [InlineData("1.3.x")]
        public void UnaVersionMalFormadaNoTocaNada(string version) =>
            FallaSinTocarNada(Repositorio(), "no es X.Y.Z (sin «v» ni sufijos)", version, "--linea-base", "1.2.0");

        [Theory]
        [InlineData("1.2.0")]
        [InlineData("1.1.9")]
        [InlineData("0.9.0")]
        public void UnaVersionQueNoEsMayorNoTocaNada(string version) =>
            FallaSinTocarNada(Repositorio(), "no es mayor que VersionDelPaquete, 1.2.0", version, "--linea-base", "1.2.0");

        [Fact]
        public void UnaVersionMayorPorSusNumerosYNoPorSuTexto()
        {
            var repo = Repositorio();
            foreach (var ruta in Preparacion.ConVersion.Select(c => c.Ruta))
            {
                repo[ruta] = repo[ruta].Replace("\"1.2.0\"", "\"1.9.0\"").Replace(">1.2.0<", ">1.9.0<").Replace("/1.2.0", "/1.9.0");
            }
            using var carpeta = new RepoDePrueba(repo);
            Assert.Equal(0, carpeta.Ejecutar("1.10.0", "--fecha", Fecha, "--linea-base", "1.9.0").Codigo);
            Assert.Contains("<VersionDelPaquete>1.10.0</VersionDelPaquete>", carpeta.Leer()["Directory.Build.props"]);
        }

        [Fact]
        public void SinLaSeccionSinPublicarNoTocaNada()
        {
            var repo = Repositorio();
            repo["CHANGELOG.md"] = repo["CHANGELOG.md"].Replace("## Sin publicar", "## Próxima");
            FallaSinTocarNada(repo, "no tiene la sección «## Sin publicar»", "1.3.0", "--linea-base", "1.2.0");
        }

        [Theory]
        [InlineData("## Sin publicar\n\n## 1.2.0 - 2026-11-01\n")]
        [InlineData("## Sin publicar\n  \n\n## 1.2.0 - 2026-11-01\n")]
        [InlineData("# Registro\n\n## Sin publicar\n")]
        [InlineData("# Registro\n\n## Sin publicar")]
        public void ConLaSeccionSinPublicarVaciaNoTocaNada(string changelog)
        {
            var repo = Repositorio();
            repo["CHANGELOG.md"] = changelog;
            FallaSinTocarNada(repo, "«## Sin publicar» del CHANGELOG está vacía", "1.3.0", "--linea-base", "1.2.0");
        }

        [Theory]
        [InlineData("## 1.3.0 - 2026-11-30")]
        [InlineData("## 1.3.0")]
        [InlineData("## 1.3.0 - Sin publicar")]
        public void UnaVersionQueYaEstaEnElChangelogNoTocaNada(string titulo)
        {
            var repo = Repositorio();
            repo["CHANGELOG.md"] = repo["CHANGELOG.md"].Replace("## 1.2.0 - 2026-11-01", titulo + "\n\n## 1.2.0 - 2026-11-01");
            FallaSinTocarNada(repo, "El CHANGELOG ya tiene la versión 1.3.0.", "1.3.0", "--linea-base", "1.2.0");
        }

        [Fact]
        public void UnaVersionQueEmpiezaIgualNoEsLaMisma()
        {
            var repo = Repositorio();
            repo["CHANGELOG.md"] = repo["CHANGELOG.md"].Replace("## 1.2.0 - 2026-11-01", "## 1.3.00 - 2026-11-01");
            using var carpeta = new RepoDePrueba(repo);
            Assert.Equal(0, carpeta.Ejecutar("1.3.0", "--fecha", Fecha, "--linea-base", "1.2.0").Codigo);
        }

        [Fact]
        public void UnArchivoSinLaVersionActualNoTocaNada()
        {
            var repo = Repositorio();
            const string Constantes = "tests/Enrolamiento.Tests/ConstantesTests.cs";
            repo[Constantes] = repo[Constantes].Replace("\"1.2.0\", ClienteEnrolamiento.VERSION)", "\"1.1.0\", ClienteEnrolamiento.VERSION)");
            FallaSinTocarNada(repo, "tests/Enrolamiento.Tests/ConstantesTests.cs tiene 0 veces", "1.3.0", "--linea-base", "1.2.0");
        }

        [Fact]
        public void UnRemovedDeUnaLineaQueNoEstaEnShippedNoTocaNada()
        {
            var repo = Repositorio();
            repo["src/Enrolamiento/Generated/PublicAPI.Unshipped.txt"] += "*REMOVED*Enrolamiento.NoEsta\n";
            FallaSinTocarNada(repo, "quita «Enrolamiento.NoEsta», que no está en src/Enrolamiento/PublicAPI.Shipped.txt", "1.3.0", "--linea-base", "1.2.0");
        }

        [Fact]
        public void SinLineaBaseLaPideANugetYTomaLaMayorEstable()
        {
            using var repo = new RepoDePrueba(Repositorio());
            var consultas = 0;
            var (codigo, salida, errores) = repo.Ejecutar(() =>
            {
                consultas++;
                return "{\"versions\":[\"1.0.0\",\"1.2.0\",\"1.1.0\",\"1.3.0-rc.1\"]}";
            }, "1.3.0", "--fecha", Fecha);

            Assert.Equal((0, ""), (codigo, errores));
            Assert.Equal(1, consultas);
            Assert.Contains("PackageValidationBaselineVersion: 1.2.0 (la última estable en nuget.org)", salida);
            Assert.Contains("<PackageValidationBaselineVersion>1.2.0</PackageValidationBaselineVersion>", repo.Leer()["src/Enrolamiento/Enrolamiento.csproj"]);
        }

        [Fact]
        public void ConLineaBaseNoVaANuget()
        {
            using var repo = new RepoDePrueba(Repositorio());
            var (codigo, _, errores) = repo.Ejecutar(() => throw new InvalidOperationException("no debía ir a la red"),
                "1.3.0", "--fecha", Fecha, "--linea-base", "1.2.0");
            Assert.Equal((0, ""), (codigo, errores));
        }

        [Fact]
        public void SiNugetNoRespondeNoTocaNada() =>
            FallaSinTocarNada(Repositorio(), "sin red", () => throw new InvalidOperationException("sin red"), "1.3.0");

        [Fact]
        public void UnaLineaBaseMalFormadaOMayorQueLaVersionNoTocaNada()
        {
            FallaSinTocarNada(Repositorio(), "La línea base «v1.2.0» no es X.Y.Z", "1.3.0", "--linea-base", "v1.2.0");
            FallaSinTocarNada(Repositorio(), "La línea base 1.4.0 es mayor que la versión 1.3.0.", "1.3.0", "--linea-base", "1.4.0");
        }

        [Fact]
        public void UnaFechaMalFormadaNoTocaNada()
        {
            FallaSinTocarNada(Repositorio(), "La fecha «24-12-2026» no es AAAA-MM-DD.", "1.3.0", "--fecha", "24-12-2026", "--linea-base", "1.2.0");
            FallaSinTocarNada(Repositorio(), "La fecha «2026-02-30» no es AAAA-MM-DD.", "1.3.0", "--fecha", "2026-02-30", "--linea-base", "1.2.0");
        }

        [Fact]
        public void SinFechaUsaElDiaDeHoyEnUtc()
        {
            using var repo = new RepoDePrueba(Repositorio());
            var salida = new StringWriter { NewLine = "\n" };
            var errores = new StringWriter { NewLine = "\n" };
            var codigo = Preparacion.Ejecutar(new[] { "1.3.0", "--linea-base", "1.2.0" }, repo.Carpeta, salida, errores,
                () => throw new InvalidOperationException("no debía ir a la red"),
                () => new DateTime(2027, 1, 31, 23, 59, 0, DateTimeKind.Utc));
            Assert.Equal(0, codigo);
            Assert.Contains("\n## 1.3.0 - 2027-01-31\n", repo.Leer()["CHANGELOG.md"]);
        }

        [Fact]
        public void ConArgumentosQueNoSirvenSaleConDosYElUso()
        {
            using var repo = new RepoDePrueba(Repositorio());
            foreach (var argumentos in new[]
            {
                Array.Empty<string>(),
                new[] { "--fecha", Fecha },
                new[] { "1.3.0", "1.4.0" },
                new[] { "1.3.0", "--fecha" },
                new[] { "1.3.0", "--otra", "x" },
            })
            {
                var (codigo, salida, errores) = repo.Ejecutar(argumentos);
                Assert.Equal(2, codigo);
                Assert.Equal("", salida);
                Assert.StartsWith("Uso: ", errores);
            }
            Assert.Equal(Repositorio(), repo.Leer());
        }

        [Fact]
        public void LaMayorEstableDelIndiceDeNuget()
        {
            Assert.Equal("0.10.0", Preparacion.UltimaEstable("{\"versions\":[\"0.9.0\",\"0.10.0\",\"0.10.1-rc.1\",\"0.2.0\"]}"));
            Assert.Contains("ninguna versión estable",
                Assert.Throws<InvalidOperationException>(() => Preparacion.UltimaEstable("{\"versions\":[\"1.0.0-rc.1\"]}")).Message);
            foreach (var mala in new[] { "<html>", "{}", "[]", "{\"versions\":{}}", "{\"versions\":[1]}" })
            {
                Assert.StartsWith("La respuesta de https://api.nuget.org/v3-flatcontainer/enrolamiento/index.json no es la lista de versiones",
                    Assert.Throws<InvalidOperationException>(() => Preparacion.UltimaEstable(mala)).Message);
            }
        }

        [Fact]
        public void LasVersionesSeComparanPorSusNumeros()
        {
            Assert.True(Preparacion.Comparar("0.10.0", "0.9.9") > 0);
            Assert.True(Preparacion.Comparar("1.0.0", "0.99.99") > 0);
            Assert.True(Preparacion.Comparar("2.0.10", "2.0.9") > 0);
            Assert.True(Preparacion.Comparar("2.0.9", "2.0.10") < 0);
            Assert.Equal(0, Preparacion.Comparar("3.4.5", "3.4.5"));
            Assert.True(Preparacion.Comparar("123456789012345678901.0.0", "9.0.0") > 0);
        }

        /// <summary>
        /// <c>PublicAPI.Shipped.txt</c> ya está como lo deja <c>preparar</c>: si no, el próximo paso reordenaría líneas
        /// que no cambiaron.
        /// </summary>
        [Fact]
        public void ElShippedDelRepositorioYaEstaEnOrdenOrdinal()
        {
            var shipped = File.ReadAllText(Path.Combine(Raiz(), "src", "Enrolamiento", "PublicAPI.Shipped.txt"));
            Assert.Equal(shipped, Preparacion.PasarApi(shipped, "#nullable enable\n", "#nullable enable\n").Shipped);
        }

        /// <summary>
        /// Los archivos de verdad del repositorio se pueden preparar: si alguien cambia cómo se escribe la versión en
        /// uno de ellos, esto falla ahora y no el día de publicar.
        /// </summary>
        [Fact]
        public void LosArchivosDelRepositorioSePuedenPreparar()
        {
            var raiz = Raiz();
            var copia = Repositorio().Keys.ToDictionary(r => r, r => File.ReadAllText(Path.Combine(raiz, r)));
            var actual = ClienteEnrolamiento.VERSION;
            var partes = actual.Split('.');
            var siguiente = partes[0] + "." + partes[1] + "." + (int.Parse(partes[2]) + 1);
            copia["CHANGELOG.md"] = copia["CHANGELOG.md"].Replace("## Sin publicar\n", "## Sin publicar\n\n- Algo nuevo.\n");
            using var repo = new RepoDePrueba(copia);

            var (codigo, _, errores) = repo.Ejecutar(siguiente, "--fecha", Fecha, "--linea-base", actual);

            Assert.Equal((0, ""), (codigo, errores));
            var despues = repo.Leer();
            foreach (var (ruta, antes, tras) in Preparacion.ConVersion)
            {
                Assert.Contains(antes + siguiente + tras, despues[ruta]);
            }
            Assert.Contains("## Sin publicar\n\n## " + siguiente + " - " + Fecha + "\n\n- Algo nuevo.\n", despues["CHANGELOG.md"]);
            Assert.Contains("<PackageValidationBaselineVersion>" + actual + "</PackageValidationBaselineVersion>", despues["src/Enrolamiento/Enrolamiento.csproj"]);
        }

        private static void FallaSinTocarNada(Dictionary<string, string> archivos, string mensaje, params string[] argumentos) =>
            FallaSinTocarNada(archivos, mensaje, () => throw new InvalidOperationException("no debía ir a la red"), argumentos);

        private static void FallaSinTocarNada(Dictionary<string, string> archivos, string mensaje, Func<string> nuget, params string[] argumentos)
        {
            using var repo = new RepoDePrueba(archivos);
            var (codigo, salida, errores) = repo.Ejecutar(nuget, argumentos);
            Assert.Equal(1, codigo);
            Assert.Equal("", salida);
            Assert.StartsWith("preparar: ", errores);
            Assert.Contains(mensaje, errores);
            Assert.Equal(archivos, repo.Leer());
        }

        private static string Raiz() => Path.GetDirectoryName(Path.GetDirectoryName(GeneratorTests.RutaDelContrato()))!;

        private static string Texto(params string[] lineas) => string.Join("\n", lineas);

        /// <summary>Una carpeta temporal con los archivos que toca <c>preparar</c>; se borra al terminar.</summary>
        private sealed class RepoDePrueba : IDisposable
        {
            private readonly List<string> rutas;

            public RepoDePrueba(Dictionary<string, string> archivos)
            {
                Carpeta = Path.Combine(Path.GetTempPath(), "preparar-" + Guid.NewGuid().ToString("N"));
                rutas = archivos.Keys.ToList();
                foreach (var archivo in archivos)
                {
                    var ruta = Path.Combine(Carpeta, archivo.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
                    File.WriteAllText(ruta, archivo.Value);
                }
            }

            public string Carpeta { get; }

            public Dictionary<string, string> Leer() => rutas.ToDictionary(r => r, r => File.ReadAllText(Path.Combine(Carpeta, r)));

            public (int Codigo, string Salida, string Errores) Ejecutar(params string[] argumentos) =>
                Ejecutar(() => throw new InvalidOperationException("no debía ir a la red"), argumentos);

            public (int Codigo, string Salida, string Errores) Ejecutar(Func<string> nuget, params string[] argumentos)
            {
                var salida = new StringWriter { NewLine = "\n" };
                var errores = new StringWriter { NewLine = "\n" };
                var codigo = Preparacion.Ejecutar(argumentos, Carpeta, salida, errores, nuget,
                    () => new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc));
                return (codigo, salida.ToString(), errores.ToString());
            }

            public void Dispose() => Directory.Delete(Carpeta, true);
        }
    }
}
