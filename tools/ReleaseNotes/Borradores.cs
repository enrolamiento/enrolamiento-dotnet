using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Enrolamiento.ReleaseNotes
{
    /// <summary>
    /// <c>borradores</c>: qué borradores de GitHub Release se pueden publicar, los de una versión que nuget.org ya tiene
    /// y cuya etiqueta existe. Lo usa el flujo <c>Publish drafts</c> (<c>.github/workflows/publicar-borradores.yml</c>),
    /// que baja los tres datos y publica lo que esto escribe; no usa la red ni cambia nada.
    /// <code>
    /// dotnet run --project tools/ReleaseNotes -c Release -- borradores &lt;releases.json&gt; &lt;index.json&gt; &lt;etiquetas.txt&gt;
    /// </code>
    /// <list type="bullet">
    /// <item><c>releases.json</c>: la salida de <c>gh release list --json tagName,name,isDraft</c>.</item>
    /// <item><c>index.json</c>: <c>https://api.nuget.org/v3-flatcontainer/enrolamiento/index.json</c>.</item>
    /// <item><c>etiquetas.txt</c>: la salida de <c>git ls-remote --tags --refs</c> (<c>&lt;sha&gt;\trefs/tags/&lt;etiqueta&gt;</c>
    /// por línea).</item>
    /// </list>
    /// Escribe en la salida la etiqueta de cada borrador que se puede publicar, una por línea, y en la de error por qué
    /// deja cada uno de los demás. Un borrador se publica solo si su etiqueta es <c>vX.Y.Z</c>, su título es el mismo
    /// <c>vX.Y.Z</c> (los que crea <c>release.yml</c>), nuget.org tiene la versión <c>X.Y.Z</c> y la etiqueta existe en el
    /// repositorio. Sale con 0 aunque no haya nada que publicar, y con 2 si faltan argumentos o un archivo no se puede
    /// leer o no tiene la forma esperada.
    /// </summary>
    internal static class Borradores
    {
        internal const string Uso =
            "Uso: dotnet run --project tools/ReleaseNotes -c Release -- borradores <releases.json> <index.json> <etiquetas.txt>";

        private static readonly Regex Version = new Regex(@"^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$");
        private static readonly Regex LineaDeEtiqueta = new Regex(@"^[0-9a-f]{40,64}\trefs/tags/([^\s^]+)$");

        public static int Ejecutar(IReadOnlyList<string> argumentos, TextWriter salida, TextWriter errores)
        {
            if (argumentos.Count != 3)
            {
                errores.WriteLine(Uso);
                return 2;
            }
            List<(string Etiqueta, string Titulo)> borradores;
            HashSet<string> versiones;
            HashSet<string> etiquetas;
            try
            {
                borradores = DeLaLista(Leer(argumentos[0]));
                versiones = borradores.Count == 0 ? new HashSet<string>() : EnNuget(Leer(argumentos[1]));
                etiquetas = Etiquetas(Leer(argumentos[2]));
            }
            catch (InvalidOperationException error)
            {
                errores.WriteLine("borradores: " + error.Message);
                return 2;
            }
            if (borradores.Count == 0)
            {
                errores.WriteLine("No hay borradores.");
                return 0;
            }
            foreach (var (etiqueta, titulo) in borradores)
            {
                var motivo = MotivoParaDejarlo(etiqueta, titulo, versiones, etiquetas);
                if (motivo == null)
                {
                    salida.WriteLine(etiqueta);
                    errores.WriteLine(etiqueta + ": nuget.org ya la tiene y la etiqueta existe; se publica.");
                }
                else
                {
                    errores.WriteLine(etiqueta + ": queda como borrador, " + motivo + ".");
                }
            }
            return 0;
        }

        /// <summary>Por qué un borrador no se publica todavía, o null si se puede publicar.</summary>
        internal static string? MotivoParaDejarlo(string etiqueta, string titulo, ISet<string> versiones, ISet<string> etiquetas)
        {
            if (!Version.IsMatch(etiqueta))
            {
                return "su etiqueta no es vX.Y.Z";
            }
            if (titulo != etiqueta)
            {
                return "su título no es " + etiqueta;
            }
            if (!versiones.Contains(etiqueta.Substring(1)))
            {
                return "nuget.org todavía no la tiene";
            }
            if (!etiquetas.Contains(etiqueta))
            {
                return "la etiqueta no existe en el repositorio";
            }
            return null;
        }

        /// <summary>Los borradores, como pares etiqueta y título, en el orden del archivo.</summary>
        internal static List<(string Etiqueta, string Titulo)> DeLaLista(string json)
        {
            var borradores = new List<(string, string)>();
            try
            {
                using var documento = JsonDocument.Parse(json);
                if (documento.RootElement.ValueKind != JsonValueKind.Array)
                {
                    throw new InvalidOperationException("la lista de releases no es un arreglo JSON.");
                }
                foreach (var release in documento.RootElement.EnumerateArray())
                {
                    if (release.ValueKind != JsonValueKind.Object
                        || !release.TryGetProperty("tagName", out var etiqueta) || etiqueta.ValueKind != JsonValueKind.String
                        || !release.TryGetProperty("name", out var titulo) || titulo.ValueKind != JsonValueKind.String
                        || !release.TryGetProperty("isDraft", out var borrador)
                        || (borrador.ValueKind != JsonValueKind.True && borrador.ValueKind != JsonValueKind.False))
                    {
                        throw new InvalidOperationException("un release de la lista no trae tagName, name e isDraft.");
                    }
                    if (borrador.GetBoolean())
                    {
                        borradores.Add((etiqueta.GetString()!, titulo.GetString()!));
                    }
                }
            }
            catch (JsonException)
            {
                throw new InvalidOperationException("la lista de releases no es un arreglo JSON.");
            }
            return borradores;
        }

        /// <summary>
        /// Las versiones del paquete en nuget.org (<c>versions</c> del <c>index.json</c>, en minúsculas y normalizadas:
        /// <c>0.2.0</c>), también las ocultas de la búsqueda.
        /// </summary>
        internal static HashSet<string> EnNuget(string json)
        {
            const string Mensaje = "el index.json de nuget.org no trae la lista versions.";
            try
            {
                using var documento = JsonDocument.Parse(json);
                if (documento.RootElement.ValueKind != JsonValueKind.Object
                    || !documento.RootElement.TryGetProperty("versions", out var versiones)
                    || versiones.ValueKind != JsonValueKind.Array)
                {
                    throw new InvalidOperationException(Mensaje);
                }
                return new HashSet<string>(versiones.EnumerateArray()
                    .Where(v => v.ValueKind == JsonValueKind.String)
                    .Select(v => v.GetString()!), StringComparer.Ordinal);
            }
            catch (JsonException)
            {
                throw new InvalidOperationException(Mensaje);
            }
        }

        /// <summary>Las etiquetas del repositorio, de las líneas <c>&lt;sha&gt;\trefs/tags/&lt;etiqueta&gt;</c> de <c>git ls-remote</c>.</summary>
        internal static HashSet<string> Etiquetas(string texto) =>
            new HashSet<string>(texto.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None)
                .Select(linea => LineaDeEtiqueta.Match(linea))
                .Where(coincidencia => coincidencia.Success)
                .Select(coincidencia => coincidencia.Groups[1].Value), StringComparer.Ordinal);

        private static string Leer(string archivo)
        {
            try
            {
                return File.ReadAllText(archivo);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
            {
                throw new InvalidOperationException("no se pudo leer " + archivo + ".");
            }
        }
    }
}
