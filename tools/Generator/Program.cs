using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace Enrolamiento.Generator
{
    /// <summary>
    /// El generador del SDK. Comandos, desde la raíz del repositorio:
    /// <list type="bullet">
    /// <item><c>dotnet run --project tools/Generator -- pull [--from &lt;archivo&gt;]</c>: baja el contrato publicado
    /// (o lo lee de un archivo) y lo escribe en <c>contract/openapi.json</c>, con las claves ordenadas.</item>
    /// <item><c>dotnet run --project tools/Generator -- generate [--check]</c>: escribe
    /// <c>src/Enrolamiento/Generated/*.g.cs</c> y <c>src/Enrolamiento/Generated/PublicAPI.Unshipped.txt</c> (lo público
    /// de lo generado) desde <c>contract/openapi.json</c>. Con <c>--check</c> no escribe:
    /// sale con 1 si lo generado difiere de lo que hay en el repositorio.</item>
    /// </list>
    /// </summary>
    internal static class Program
    {
        private const string UrlDelContrato = "https://developers.enrolamiento.cl/openapi.json";
        private const string Uso =
            "Uso:\n" +
            "  dotnet run --project tools/Generator -- pull [--from <archivo>]\n" +
            "  dotnet run --project tools/Generator -- generate [--check]";

        private static async Task<int> Main(string[] args)
        {
            try
            {
                var raiz = BuscarRaiz();
                switch (args.FirstOrDefault())
                {
                    case "pull":
                        return await Pull(raiz, args.Skip(1).ToList()).ConfigureAwait(false);
                    case "generate":
                        return Generate(raiz, args.Skip(1).ToList());
                    default:
                        Console.Error.WriteLine(Uso);
                        return 2;
                }
            }
            catch (Exception error) when (error is ContratoInvalidoException || error is IOException || error is JsonException ||
                                          error is HttpRequestException || error is TaskCanceledException || error is InvalidOperationException)
            {
                Console.Error.WriteLine("generator: " + error.Message);
                return 1;
            }
        }

        /// <summary>La raíz del repositorio: la primera carpeta, desde la actual hacia arriba, con <c>contract/openapi.json</c> y <c>src/Enrolamiento</c>.</summary>
        private static string BuscarRaiz()
        {
            for (var carpeta = new DirectoryInfo(Directory.GetCurrentDirectory()); carpeta != null; carpeta = carpeta.Parent)
            {
                if (Directory.Exists(Path.Combine(carpeta.FullName, "src", "Enrolamiento")) &&
                    Directory.Exists(Path.Combine(carpeta.FullName, "contract")))
                {
                    return carpeta.FullName;
                }
            }
            throw new InvalidOperationException("corra el generador desde el repositorio enrolamiento-dotnet (no se encontró contract/ ni src/Enrolamiento/).");
        }

        private static async Task<int> Pull(string raiz, IReadOnlyList<string> args)
        {
            var desde = Opcion(args, "--from");
            string texto;
            if (desde != null)
            {
                texto = await File.ReadAllTextAsync(desde).ConfigureAwait(false);
            }
            else
            {
                var url = Environment.GetEnvironmentVariable("CONTRACT_URL") is { Length: > 0 } otra ? otra : UrlDelContrato;
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                using var respuesta = await http.GetAsync(url).ConfigureAwait(false);
                if ((int)respuesta.StatusCode != 200)
                {
                    throw new InvalidOperationException($"{url} respondió {(int)respuesta.StatusCode}, se esperaba 200");
                }
                texto = await respuesta.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
            using var contrato = JsonDocument.Parse(texto, new JsonDocumentOptions { MaxDepth = 256 });
            var raizJson = contrato.RootElement;
            var openapi = raizJson.ValueKind == JsonValueKind.Object && raizJson.TryGetProperty("openapi", out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()!
                : null;
            if (openapi is null || !(openapi == "3.1" || openapi.StartsWith("3.1.", StringComparison.Ordinal)))
            {
                throw new InvalidOperationException($"{desde ?? "el contrato publicado"} no es un contrato OpenAPI 3.1 (openapi: {openapi ?? "null"})");
            }
            var destino = Path.Combine(raiz, "contract", "openapi.json");
            await File.WriteAllTextAsync(destino, JsonComoNode.Escribir(raizJson), new UTF8Encoding(false)).ConfigureAwait(false);
            var version = raizJson.TryGetProperty("info", out var info) && info.TryGetProperty("version", out var ver) ? ver.ToString() : "?";
            Console.WriteLine($"contract/openapi.json escrito (versión {version}). Ahora corra `{EscritorCSharp.Comando}`.");
            return 0;
        }

        private static int Generate(string raiz, IReadOnlyList<string> args)
        {
            var comprobar = args.Contains("--check");
            using var documento = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(raiz, "contract", "openapi.json")),
                new JsonDocumentOptions { MaxDepth = 256 });
            var contrato = LectorDeContrato.Leer(documento.RootElement, Overrides.PorOperacion);
            var enviado = Path.Combine(raiz, "src", "Enrolamiento", "PublicAPI.Shipped.txt");
            var enviadas = File.Exists(enviado)
                ? new HashSet<string>(File.ReadAllLines(enviado).Select(l => l.Trim()), StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            var archivos = EscritorCSharp.Escribir(contrato, enviadas);
            var carpeta = Path.Combine(raiz, "src", "Enrolamiento", "Generated");
            var sobrantes = Directory.Exists(carpeta)
                ? Directory.GetFiles(carpeta, "*.g.cs").Select(Path.GetFileName).Where(n => !archivos.ContainsKey(n!)).Select(n => n!).OrderBy(n => n, StringComparer.Ordinal).ToList()
                : new List<string>();

            if (comprobar)
            {
                var distintos = new List<string>();
                foreach (var archivo in archivos)
                {
                    var ruta = Path.Combine(carpeta, archivo.Key);
                    // El fin de línea no cuenta: git puede escribir \r\n en Windows.
                    if (!File.Exists(ruta) || File.ReadAllText(ruta).Replace("\r\n", "\n") != archivo.Value) distintos.Add(archivo.Key);
                }
                distintos.AddRange(sobrantes.Select(n => n + " (sobra)"));
                if (distintos.Count == 0)
                {
                    Console.WriteLine($"src/Enrolamiento/Generated/ está al día con el contrato {contrato.Version}.");
                    return 0;
                }
                Console.Error.WriteLine(
                    $"src/Enrolamiento/Generated/ no corresponde al contrato {contrato.Version}: " + string.Join(", ", distintos) +
                    $". Corra `{EscritorCSharp.Comando}` y commitee el resultado.");
                return 1;
            }

            Directory.CreateDirectory(carpeta);
            foreach (var archivo in archivos) File.WriteAllText(Path.Combine(carpeta, archivo.Key), archivo.Value, new UTF8Encoding(false));
            foreach (var sobrante in sobrantes) File.Delete(Path.Combine(carpeta, sobrante));
            Console.WriteLine($"{archivos.Count} archivos generados en src/Enrolamiento/Generated/ desde el contrato {contrato.Version}.");
            return 0;
        }

        private static string? Opcion(IReadOnlyList<string> args, string nombre)
        {
            var i = args.ToList().IndexOf(nombre);
            if (i < 0) return null;
            if (i + 1 >= args.Count) throw new InvalidOperationException($"{nombre} necesita la ruta de un archivo");
            return args[i + 1];
        }
    }
}
