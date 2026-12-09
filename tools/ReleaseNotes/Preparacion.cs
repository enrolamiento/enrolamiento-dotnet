using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Enrolamiento.ReleaseNotes
{
    /// <summary>
    /// <c>preparar X.Y.Z</c>: el paso 1 de <c>RELEASING.md</c> en el árbol de trabajo, sin commitear.
    /// <code>
    /// dotnet run --project tools/ReleaseNotes -c Release -- preparar 0.3.0
    /// </code>
    /// <list type="bullet">
    /// <item>Sube la versión en los archivos que la llevan (<see cref="ConVersion"/>).</item>
    /// <item>Cambia <c>## Sin publicar</c> por <c>## X.Y.Z - AAAA-MM-DD</c> (hoy, en UTC) y deja arriba una sección
    /// <c>## Sin publicar</c> vacía.</item>
    /// <item>Pasa la API de los dos <c>PublicAPI.Unshipped.txt</c> a <c>PublicAPI.Shipped.txt</c>: <c>#nullable enable</c>
    /// una vez arriba y el resto en orden ordinal (el de <c>LC_ALL=C sort</c> y el del generador); una línea
    /// <c>*REMOVED*</c> borra de Shipped la línea que nombra y no se copia. Los dos Unshipped quedan con solo
    /// <c>#nullable enable</c>, que es lo que escribe <c>tools/Generator</c> cuando todo lo generado ya está en Shipped.</item>
    /// <item>Pone en <c>PackageValidationBaselineVersion</c> la última versión estable publicada en nuget.org, o la de
    /// <c>--linea-base</c>.</item>
    /// </list>
    /// Antes de escribir comprueba todo; si algo falla, no toca ningún archivo.
    /// </summary>
    internal static class Preparacion
    {
        internal const string Uso =
            "Uso: dotnet run --project tools/ReleaseNotes -c Release -- preparar X.Y.Z [--fecha AAAA-MM-DD] [--linea-base X.Y.Z]";

        /// <summary>Las versiones de <c>Enrolamiento</c> en nuget.org, también las ocultas de la búsqueda.</summary>
        internal const string IndiceDeNuget = "https://api.nuget.org/v3-flatcontainer/enrolamiento/index.json";

        private const string Changelog = "CHANGELOG.md";
        private const string Props = "Directory.Build.props";
        private const string Proyecto = "src/Enrolamiento/Enrolamiento.csproj";
        private const string Shipped = "src/Enrolamiento/PublicAPI.Shipped.txt";
        private const string UnshippedManual = "src/Enrolamiento/PublicAPI.Unshipped.txt";
        private const string UnshippedGenerado = "src/Enrolamiento/Generated/PublicAPI.Unshipped.txt";
        private const string Nullable = "#nullable enable";
        private const string Quitada = "*REMOVED*";
        private const string SinPublicar = "## Sin publicar";

        private static readonly Regex Semver = new Regex(@"^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$");
        private static readonly Regex VersionDelPaquete = new Regex("<VersionDelPaquete>([^<]*)</VersionDelPaquete>");
        private static readonly Regex LineaBase = new Regex("<PackageValidationBaselineVersion>[^<]*</PackageValidationBaselineVersion>");

        /// <summary>
        /// Los archivos que llevan la versión del paquete, con el texto que la rodea: cada uno tiene que aparecer una
        /// sola vez con la versión actual. Las pruebas y <c>tests/PackageTest</c> fallan si no coinciden.
        /// </summary>
        internal static readonly (string Ruta, string Antes, string Despues)[] ConVersion =
        {
            (Props, "<VersionDelPaquete>", "</VersionDelPaquete>"),
            ("src/Enrolamiento/ClienteEnrolamiento.cs", "public static readonly string VERSION = \"", "\";"),
            ("tests/Enrolamiento.Tests/ConstantesTests.cs", "Assert.Equal(\"", "\", ClienteEnrolamiento.VERSION);"),
            ("tests/Enrolamiento.Tests/PedidoTests.cs", "\"enrolamiento-dotnet/", "\""),
        };

        /// <summary>La línea de comandos: 0 si preparó la versión, 1 si algo no se puede (sin tocar nada), 2 si los argumentos no sirven.</summary>
        /// <param name="consultarNuget">Devuelve el JSON de <see cref="IndiceDeNuget"/>; solo se llama sin <c>--linea-base</c>.</param>
        public static int Ejecutar(IReadOnlyList<string> argumentos, string carpeta, TextWriter salida, TextWriter errores,
            Func<string> consultarNuget, Func<DateTime> ahoraUtc)
        {
            string? version = null, fecha = null, lineaBase = null;
            for (var i = 0; i < argumentos.Count; i++)
            {
                var argumento = argumentos[i];
                if ((argumento == "--fecha" || argumento == "--linea-base") && i + 1 < argumentos.Count)
                {
                    if (argumento == "--fecha") fecha = argumentos[++i];
                    else lineaBase = argumentos[++i];
                }
                else if (version == null && !argumento.StartsWith("--", StringComparison.Ordinal))
                {
                    version = argumento;
                }
                else
                {
                    errores.WriteLine(Uso);
                    return 2;
                }
            }
            if (version == null)
            {
                errores.WriteLine(Uso);
                return 2;
            }
            try
            {
                var resumen = Preparar(carpeta, version, fecha ?? ahoraUtc().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    lineaBase, consultarNuget);
                foreach (var linea in resumen) salida.WriteLine(linea);
                return 0;
            }
            catch (Exception error) when (error is InvalidOperationException || error is IOException || error is UnauthorizedAccessException)
            {
                errores.WriteLine("preparar: " + error.Message);
                return 1;
            }
        }

        /// <summary>Prepara la versión en <paramref name="carpeta"/> y devuelve el resumen de lo que cambió.</summary>
        internal static List<string> Preparar(string carpeta, string version, string fecha, string? lineaBase, Func<string> consultarNuget)
        {
            ExigirSemver(version, "La versión");
            if (!DateTime.TryParseExact(fecha, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                throw new InvalidOperationException("La fecha «" + fecha + "» no es AAAA-MM-DD.");
            }

            var archivos = new Dictionary<string, string>(StringComparer.Ordinal);
            string Leer(string ruta)
            {
                if (!archivos.TryGetValue(ruta, out var texto))
                {
                    texto = File.ReadAllText(Path.Combine(carpeta, ruta));
                    archivos[ruta] = texto;
                }
                return texto;
            }
            var nuevos = new Dictionary<string, string>(StringComparer.Ordinal);

            // La versión actual y la nueva.
            var encontradas = VersionDelPaquete.Matches(Leer(Props));
            if (encontradas.Count != 1)
            {
                throw new InvalidOperationException(Props + " tiene " + encontradas.Count + " <VersionDelPaquete>; se esperaba uno.");
            }
            var actual = encontradas[0].Groups[1].Value;
            ExigirSemver(actual, "VersionDelPaquete (" + Props + ")");
            if (Comparar(version, actual) <= 0)
            {
                throw new InvalidOperationException("La versión " + version + " no es mayor que VersionDelPaquete, " + actual + ".");
            }

            // El CHANGELOG.
            nuevos[Changelog] = FecharChangelog(Leer(Changelog), version, fecha);

            // La versión en cada archivo que la lleva.
            foreach (var (ruta, antes, despues) in ConVersion)
            {
                var texto = nuevos.TryGetValue(ruta, out var yaCambiado) ? yaCambiado : Leer(ruta);
                var buscado = antes + actual + despues;
                var veces = Contar(texto, buscado);
                if (veces != 1)
                {
                    throw new InvalidOperationException(ruta + " tiene " + veces + " veces «" + buscado + "»; se esperaba una. " +
                        "¿Cambió la versión a mano, o el archivo? Corrija la lista ConVersion de tools/ReleaseNotes/Preparacion.cs.");
                }
                nuevos[ruta] = texto.Replace(buscado, antes + version + despues);
            }

            // La API pública.
            var (shipped, agregadas, quitadas) = PasarApi(Leer(Shipped), Leer(UnshippedManual), Leer(UnshippedGenerado));
            nuevos[Shipped] = shipped;
            nuevos[UnshippedManual] = Nullable + "\n";
            nuevos[UnshippedGenerado] = Nullable + "\n";

            // La línea base: lo último, porque puede ir a la red.
            var proyecto = Leer(Proyecto);
            var bases = LineaBase.Matches(proyecto);
            if (bases.Count != 1)
            {
                throw new InvalidOperationException(Proyecto + " tiene " + bases.Count + " <PackageValidationBaselineVersion>; se esperaba uno.");
            }
            var origen = "--linea-base";
            if (lineaBase == null)
            {
                lineaBase = UltimaEstable(consultarNuget());
                origen = "la última estable en nuget.org";
            }
            ExigirSemver(lineaBase, "La línea base");
            if (Comparar(lineaBase, version) > 0)
            {
                throw new InvalidOperationException("La línea base " + lineaBase + " es mayor que la versión " + version + ".");
            }
            nuevos[Proyecto] = LineaBase.Replace(proyecto,
                "<PackageValidationBaselineVersion>" + lineaBase + "</PackageValidationBaselineVersion>");

            // Todo comprobado: recién ahora se escribe.
            var utf8 = new UTF8Encoding(false);
            foreach (var archivo in nuevos.Where(a => a.Value != archivos[a.Key]))
            {
                File.WriteAllText(Path.Combine(carpeta, archivo.Key), archivo.Value, utf8);
            }

            return new List<string>
            {
                "Versión " + version + " preparada (antes " + actual + "), sin commitear:",
                "- " + string.Join(", ", ConVersion.Select(c => c.Ruta)) + ": " + version + ".",
                "- " + Changelog + ": «## " + version + " - " + fecha + "», con «" + SinPublicar + "» vacía arriba.",
                "- " + Shipped + ": " + agregadas + " líneas nuevas y " + quitadas + " quitadas; los dos PublicAPI.Unshipped.txt, vacíos.",
                "- PackageValidationBaselineVersion: " + lineaBase + " (" + origen + ").",
                "Revise el diff, corra `dotnet run --project tools/Generator -- generate --check` y commitee (RELEASING.md).",
            };
        }

        /// <summary>
        /// El CHANGELOG con <c>## Sin publicar</c> cambiado por <c>## X.Y.Z - fecha</c> y una sección
        /// <c>## Sin publicar</c> vacía arriba. Falla si la versión ya está, si no hay <c>## Sin publicar</c> o si está
        /// vacía.
        /// </summary>
        internal static string FecharChangelog(string changelog, string version, string fecha)
        {
            var nl = changelog.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
            var lineas = changelog.Replace("\r\n", "\n").Split('\n').ToList();
            var titulo = "## " + version;
            if (lineas.Any(l => l.TrimEnd() == titulo || l.StartsWith(titulo + " ", StringComparison.Ordinal)))
            {
                throw new InvalidOperationException("El CHANGELOG ya tiene la versión " + version + ".");
            }
            var inicio = lineas.FindIndex(l => l.TrimEnd() == SinPublicar);
            if (inicio == -1)
            {
                throw new InvalidOperationException("El CHANGELOG no tiene la sección «" + SinPublicar + "», donde se anota lo que trae la versión.");
            }
            var fin = lineas.FindIndex(inicio + 1, l => l.StartsWith("## ", StringComparison.Ordinal));
            if (fin == -1) fin = lineas.Count;
            if (lineas.Skip(inicio + 1).Take(fin - inicio - 1).All(l => l.Trim().Length == 0))
            {
                throw new InvalidOperationException("La sección «" + SinPublicar + "» del CHANGELOG está vacía: no hay nada que publicar.");
            }
            lineas.InsertRange(inicio + 1, new[] { "", titulo + " - " + fecha });
            return string.Join(nl, lineas);
        }

        /// <summary>
        /// <c>PublicAPI.Shipped.txt</c> con lo de los dos Unshipped: <c>#nullable enable</c> arriba, una línea
        /// <c>*REMOVED*</c> borra la que nombra, el resto en orden ordinal y sin repetidos.
        /// </summary>
        internal static (string Shipped, int Agregadas, int Quitadas) PasarApi(string shipped, string manual, string generado)
        {
            var enviadas = new HashSet<string>(Lineas(shipped), StringComparer.Ordinal);
            var pendientes = Lineas(manual).Concat(Lineas(generado)).ToList();
            var quitadas = 0;
            foreach (var quitada in pendientes.Where(l => l.StartsWith(Quitada, StringComparison.Ordinal)))
            {
                var nombrada = quitada.Substring(Quitada.Length);
                if (!enviadas.Remove(nombrada))
                {
                    throw new InvalidOperationException("Un PublicAPI.Unshipped.txt quita «" + nombrada + "», que no está en " + Shipped + ".");
                }
                quitadas++;
            }
            var agregadas = 0;
            foreach (var nueva in pendientes.Where(l => !l.StartsWith(Quitada, StringComparison.Ordinal)))
            {
                if (enviadas.Add(nueva)) agregadas++;
            }
            var ordenadas = enviadas.ToList();
            ordenadas.Sort(string.CompareOrdinal);
            var texto = new StringBuilder(Nullable + "\n");
            foreach (var linea in ordenadas) texto.Append(linea).Append('\n');
            return (texto.ToString(), agregadas, quitadas);
        }

        /// <summary>La mayor versión estable (sin sufijo) del <c>index.json</c> de nuget.org.</summary>
        internal static string UltimaEstable(string indice)
        {
            List<string> estables;
            try
            {
                using var documento = JsonDocument.Parse(indice);
                estables = documento.RootElement.GetProperty("versions").EnumerateArray()
                    .Select(v => v.GetString() ?? "")
                    .Where(v => Semver.IsMatch(v))
                    .ToList();
            }
            catch (Exception error) when (error is JsonException || error is KeyNotFoundException || error is InvalidOperationException)
            {
                throw new InvalidOperationException("La respuesta de " + IndiceDeNuget + " no es la lista de versiones: " + error.Message);
            }
            if (estables.Count == 0) throw new InvalidOperationException("nuget.org no tiene ninguna versión estable de Enrolamiento.");
            estables.Sort(Comparar);
            return estables[estables.Count - 1];
        }

        /// <summary>Compara dos versiones X.Y.Z por sus números (sin ceros a la izquierda: el más largo es el mayor).</summary>
        internal static int Comparar(string a, string b)
        {
            var x = a.Split('.');
            var y = b.Split('.');
            for (var i = 0; i < 3; i++)
            {
                var c = x[i].Length != y[i].Length ? x[i].Length.CompareTo(y[i].Length) : string.CompareOrdinal(x[i], y[i]);
                if (c != 0) return Math.Sign(c);
            }
            return 0;
        }

        private static void ExigirSemver(string version, string que)
        {
            if (!Semver.IsMatch(version))
            {
                throw new InvalidOperationException(que + " «" + version + "» no es X.Y.Z (sin «v» ni sufijos).");
            }
        }

        private static IEnumerable<string> Lineas(string texto) =>
            texto.Replace("\r\n", "\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l != Nullable);

        private static int Contar(string texto, string buscado)
        {
            var veces = 0;
            for (var i = texto.IndexOf(buscado, StringComparison.Ordinal); i >= 0; i = texto.IndexOf(buscado, i + buscado.Length, StringComparison.Ordinal)) veces++;
            return veces;
        }
    }
}
