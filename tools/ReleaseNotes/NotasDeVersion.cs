using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Enrolamiento.ReleaseNotes
{
    /// <summary>
    /// Las notas de una versión: su sección del <c>CHANGELOG.md</c>, sin el título <c>## X.Y.Z - …</c>, hasta el
    /// próximo <c>## </c>. El job <c>release</c> de <c>.github/workflows/release.yml</c> las usa de cuerpo del
    /// borrador de GitHub Release; el job <c>checks</c> las saca y corre antes <c>--verificar</c>, que frena la
    /// publicación si el título de la versión no trae su fecha. Es lo mismo que <c>scripts/notas-de-version.mjs</c> del SDK de Node.
    /// <code>
    /// dotnet run --project tools/ReleaseNotes -- 0.1.0 &gt; notas.md
    /// dotnet run --project tools/ReleaseNotes -- --verificar 0.1.0
    /// </code>
    /// Lee <c>CHANGELOG.md</c> de la carpeta actual. Si la versión no está, escribe el error en stderr y sale con 1.
    /// La sección <c>## Sin publicar</c> de arriba, vacía entre versiones, no es de ninguna versión: no se la busca.
    /// <c>preparar X.Y.Z</c>, que deja lista una versión para publicar, está en <see cref="Preparacion"/>, y
    /// <c>borradores</c>, qué borradores de GitHub Release se publican, en <see cref="Borradores"/>.
    /// </summary>
    internal static class NotasDeVersion
    {
        private const string Uso = "Uso: dotnet run --project tools/ReleaseNotes -- [--verificar] <versión>\n" +
            "     dotnet run --project tools/ReleaseNotes -- preparar X.Y.Z [--fecha AAAA-MM-DD] [--linea-base X.Y.Z]\n" +
            "     dotnet run --project tools/ReleaseNotes -- borradores <releases.json> <index.json> <etiquetas.txt>";

        private static readonly Regex TituloConFecha = new Regex(@"^## \S+ - \d{4}-\d{2}-\d{2}$");

        /// <summary>
        /// La sección <c>## &lt;version&gt; …</c> del CHANGELOG, sin su título y sin líneas en blanco al principio ni
        /// al final, con fines de línea <c>\n</c>. El texto después de la versión (la fecha o «Sin publicar») no importa.
        /// </summary>
        public static string Notas(string changelog, string version)
        {
            var lineas = Lineas(changelog);
            var inicio = BuscarTitulo(lineas, version);
            var fin = lineas.FindIndex(inicio + 1, l => l.StartsWith("## ", StringComparison.Ordinal));
            if (fin == -1) fin = lineas.Count;
            var seccion = lineas.Skip(inicio + 1).Take(fin - inicio - 1).ToList();
            while (seccion.Count > 0 && seccion[0].Trim().Length == 0) seccion.RemoveAt(0);
            while (seccion.Count > 0 && seccion[seccion.Count - 1].Trim().Length == 0) seccion.RemoveAt(seccion.Count - 1);
            return string.Join("\n", seccion);
        }

        /// <summary>
        /// Lanza si el título de la versión en el CHANGELOG no es <c>## &lt;version&gt; - AAAA-MM-DD</c>: una versión
        /// que todavía dice «Sin publicar», o sin fecha, no se publica.
        /// </summary>
        public static void VerificarPublicable(string changelog, string version)
        {
            var lineas = Lineas(changelog);
            var titulo = lineas[BuscarTitulo(lineas, version)];
            if (!TituloConFecha.IsMatch(titulo.TrimEnd()))
            {
                throw new InvalidOperationException("El título de la versión " + version + " en el CHANGELOG no trae la fecha: «" + titulo.Trim() + "»");
            }
        }

        /// <summary>La línea de comandos: 0 si todo bien, 1 si falla la versión o el archivo, 2 si los argumentos no sirven.</summary>
        public static int Ejecutar(IReadOnlyList<string> argumentos, string carpeta, TextWriter salida, TextWriter errores)
        {
            var lista = argumentos.ToList();
            var verificar = lista.Count > 0 && lista[0] == "--verificar";
            if (verificar) lista.RemoveAt(0);
            if (lista.Count != 1)
            {
                errores.WriteLine(Uso);
                return 2;
            }
            try
            {
                var changelog = File.ReadAllText(Path.Combine(carpeta, "CHANGELOG.md"));
                if (verificar) VerificarPublicable(changelog, lista[0]);
                else salida.Write(Notas(changelog, lista[0]) + "\n");
                return 0;
            }
            catch (Exception error) when (error is InvalidOperationException || error is IOException || error is UnauthorizedAccessException)
            {
                errores.WriteLine("release-notes: " + error.Message);
                return 1;
            }
        }

        private static List<string> Lineas(string changelog) => changelog.Replace("\r\n", "\n").Split('\n').ToList();

        private static int BuscarTitulo(List<string> lineas, string version)
        {
            var titulo = "## " + version;
            var inicio = lineas.FindIndex(l => l == titulo || l.StartsWith(titulo + " ", StringComparison.Ordinal));
            if (inicio == -1) throw new InvalidOperationException("El CHANGELOG no tiene la versión " + version);
            return inicio;
        }
    }
}
