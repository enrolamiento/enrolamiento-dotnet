using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// Los bloques de código del README no se pudren: cada bloque <c>csharp</c> es, tal cual, una región
    /// <c>#region readme</c> de <c>samples/</c> (proyectos que compila <c>Enrolamiento.sln</c>), y el bloque <c>xml</c>
    /// de los <i>binding redirects</i> es el de <c>tests/PackageTest/app.config</c>, que la CI de Windows ejecuta en net48.
    /// </summary>
    public class ReadmeTests
    {
        private static readonly Regex UsingDirectiva = new Regex(@"^using [A-Za-z0-9_.]+;$");

        private static string Raiz() => Path.GetDirectoryName(Path.GetDirectoryName(GeneratorTests.RutaDelContrato()))!;

        private static string Leer(string ruta) => File.ReadAllText(ruta).Replace("\r\n", "\n");

        private static IReadOnlyList<string> Bloques(string lenguaje) =>
            Regex.Matches(Leer(Path.Combine(Raiz(), "README.md")), "^```" + lenguaje + "\n(.*?)\n```$", RegexOptions.Singleline | RegexOptions.Multiline)
                .Cast<Match>().Select(m => m.Groups[1].Value).ToList();

        /// <summary>Quita la sangría común a las líneas que no están vacías.</summary>
        private static string SinSangria(IEnumerable<string> lineas)
        {
            var lista = lineas.ToList();
            var sangria = lista.Where(l => l.Trim().Length > 0).Select(l => l.Length - l.TrimStart(' ').Length).DefaultIfEmpty(0).Min();
            return string.Join("\n", lista.Select(l => l.Trim().Length == 0 ? "" : l.Substring(sangria)));
        }

        private sealed class Region
        {
            public Region(string archivo, string texto, IReadOnlyCollection<string> usings)
            {
                Archivo = archivo;
                Texto = texto;
                Usings = usings;
            }

            public string Archivo { get; }
            public string Texto { get; }
            public IReadOnlyCollection<string> Usings { get; }
        }

        private static IReadOnlyList<Region> Regiones()
        {
            var regiones = new List<Region>();
            var carpeta = Path.Combine(Raiz(), "samples");
            foreach (var archivo in Directory.EnumerateFiles(carpeta, "*.cs", SearchOption.AllDirectories))
            {
                var partes = archivo.Substring(carpeta.Length).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (partes.Contains("bin") || partes.Contains("obj")) continue;
                var lineas = Leer(archivo).Split('\n');
                var usings = lineas.Where(l => UsingDirectiva.IsMatch(l)).ToList();
                for (var i = 0; i < lineas.Length; i++)
                {
                    if (lineas[i].Trim() != "#region readme") continue;
                    var fin = Array.FindIndex(lineas, i + 1, l => l.Trim() == "#endregion");
                    Assert.True(fin > i, archivo + ": «#region readme» sin «#endregion».");
                    regiones.Add(new Region(archivo, SinSangria(lineas.Skip(i + 1).Take(fin - i - 1)), usings));
                    i = fin;
                }
            }
            return regiones;
        }

        /// <summary>El bloque sin sus directivas <c>using</c> del comienzo, y esas directivas.</summary>
        private static (string Codigo, IReadOnlyList<string> Usings) Separar(string bloque)
        {
            var lineas = bloque.Split('\n').ToList();
            var usings = new List<string>();
            while (lineas.Count > 0 && (UsingDirectiva.IsMatch(lineas[0]) || lineas[0].Length == 0))
            {
                if (lineas[0].Length > 0) usings.Add(lineas[0]);
                lineas.RemoveAt(0);
            }
            return (string.Join("\n", lineas), usings);
        }

        [Fact]
        public void CadaBloqueDeCSharpDelReadmeEsUnaRegionCompilada()
        {
            var bloques = Bloques("csharp");
            Assert.NotEmpty(bloques);
            var regiones = Regiones();
            foreach (var bloque in bloques)
            {
                var (codigo, usings) = Separar(bloque);
                var region = regiones.FirstOrDefault(r => r.Texto == codigo);
                Assert.True(region != null, "Este bloque del README no es ninguna región «#region readme» de samples/:\n" + bloque);
                var faltan = usings.Except(region!.Usings).ToList();
                Assert.True(faltan.Count == 0, region.Archivo + " no tiene " + string.Join(", ", faltan) + ", que el README muestra.");
            }
        }

        [Fact]
        public void CadaRegionDeSamplesEstaEnElReadme()
        {
            var codigos = Bloques("csharp").Select(b => Separar(b).Codigo).ToList();
            var regiones = Regiones();
            Assert.NotEmpty(regiones);
            foreach (var region in regiones)
            {
                Assert.True(codigos.Contains(region.Texto), region.Archivo + " tiene una región que el README no muestra:\n" + region.Texto);
            }
        }

        [Fact]
        public void LaTablaDeMetodosDelReadmeEsLaDelCliente()
        {
            var esperadas = new List<string>();
            void Recorrer(Type tipo, string camino)
            {
                const BindingFlags Publicos = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
                var metodos = tipo.GetMethods(Publicos).Select(m => m.Name).Where(n => n.EndsWith("Async", StringComparison.Ordinal))
                    .OrderBy(n => n, StringComparer.Ordinal).ToList();
                if (metodos.Count > 0) esperadas.Add("| `" + camino + "` | " + string.Join(", ", metodos.Select(n => "`" + n + "`")) + " |");
                foreach (var propiedad in tipo.GetProperties(Publicos).Where(p => p.PropertyType.Name.StartsWith("Grupo", StringComparison.Ordinal)))
                {
                    Recorrer(propiedad.PropertyType, camino.Length == 0 ? propiedad.Name : camino + "." + propiedad.Name);
                }
            }
            Recorrer(typeof(ClienteEnrolamiento), "");
            var filas = Leer(Path.Combine(Raiz(), "README.md")).Split('\n').Where(l => l.StartsWith("| `", StringComparison.Ordinal) && l.Contains("Async`")).ToList();
            Assert.Equal(34, esperadas.Sum(f => Regex.Matches(f, "Async`").Count));
            Assert.Equal(esperadas.OrderBy(f => f, StringComparer.Ordinal), filas.OrderBy(f => f, StringComparer.Ordinal));
        }

        [Fact]
        public void LosBindingRedirectsDelReadmeSonLosDelAppConfigDelPackageTest()
        {
            var appConfig = Leer(Path.Combine(Raiz(), "tests", "PackageTest", "app.config"));
            var inicio = appConfig.IndexOf("  <runtime>", StringComparison.Ordinal);
            var fin = appConfig.IndexOf("</runtime>", StringComparison.Ordinal) + "</runtime>".Length;
            Assert.True(inicio >= 0 && fin > inicio, "tests/PackageTest/app.config no tiene <runtime>.");
            var runtime = SinSangria(appConfig.Substring(inicio, fin - inicio).Split('\n'));
            Assert.Contains(runtime, Bloques("xml"));
        }

        /// <summary>
        /// El README es también el del paquete en nuget.org (<c>PackageReadmeFile</c>), que borra los enlaces relativos
        /// y deja los <c>#ancla</c> (con los identificadores de GitHub): cada enlace es una URL <c>https://</c> o el ancla
        /// de un título del mismo README.
        /// </summary>
        [Fact]
        public void LosEnlacesDelReadmeSirvenTambienEnNuGet()
        {
            var readme = Leer(Path.Combine(Raiz(), "README.md"));
            var sinCodigo = Regex.Replace(readme, "^```.*?^```$", "", RegexOptions.Singleline | RegexOptions.Multiline);
            var anclas = Regex.Matches(sinCodigo, "^#+ (.+)$", RegexOptions.Multiline).Cast<Match>()
                .Select(m => "#" + Regex.Replace(Regex.Replace(m.Groups[1].Value.Trim().ToLowerInvariant(), @"[^\w\- ]", ""), " ", "-"))
                .ToList();
            var enlaces = Regex.Matches(sinCodigo, @"\]\(([^)\s]+)\)").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            Assert.NotEmpty(enlaces);
            foreach (var enlace in enlaces)
            {
                Assert.True(enlace.StartsWith("https://", StringComparison.Ordinal) || anclas.Contains(enlace),
                    "README.md: el enlace «" + enlace + "» no es https:// ni el ancla de un título del README.");
            }
            Assert.DoesNotContain("<a href", sinCodigo);
            Assert.DoesNotContain("<img", sinCodigo);
        }
    }
}
