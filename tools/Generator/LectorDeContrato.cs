using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Enrolamiento.Generator
{
    /// <summary>Lo que el SDK necesita de una operación; es lo que va a <c>Catalogo.g.cs</c>.</summary>
    internal sealed record OperacionLeida(
        string Id,
        string MetodoHttp,
        string Ruta,
        IReadOnlyList<string> ParametrosRuta,
        IReadOnlyList<string> ParametrosQuery,
        IReadOnlyList<KeyValuePair<string, string>> Cabeceras,
        IReadOnlyList<string> CamposCuerpo,
        IReadOnlyList<string> Requeridos,
        string Ambiente,
        bool Idempotente,
        IReadOnlyList<string> Automatico,
        IReadOnlyList<string> Manual,
        IReadOnlyList<string> Nunca,
        IReadOnlyList<string> Grupo,
        string Nombre,
        IReadOnlyList<KeyValuePair<string, string>> QueryFija);

    /// <summary>El contrato leído: su versión, sus operaciones (ordenadas por <c>operationId</c>) y sus esquemas.</summary>
    internal sealed record ContratoLeido(string Version, IReadOnlyList<OperacionLeida> Operaciones, EsquemasLeidos Esquemas);

    /// <summary>
    /// Lee el contrato OpenAPI como lo hace <c>scripts/generate.mjs</c> del SDK de Node: las operaciones sin alias
    /// (las que traen <c>x-alias-de</c> se saltan, como en Node), ordenadas por <c>operationId</c>.
    /// Junta todo lo que no sabe traducir y lo lanza en un solo <see cref="ContratoInvalidoException"/>.
    /// </summary>
    internal static class LectorDeContrato
    {
        private static readonly string[] Metodos = { "get", "post", "put", "delete" };
        private static readonly Regex Identificador = new Regex("^[A-Za-z_$][A-Za-z0-9_$]*$");
        private static readonly Regex ParametroDeRuta = new Regex("\\{([^}]+)\\}");

        internal static ContratoLeido Leer(JsonElement contrato, IReadOnlyDictionary<string, Override> overrides)
        {
            var errores = new List<string>();
            var version = contrato.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object &&
                info.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()!
                : null;
            if (version is null) errores.Add("info.version no es un texto");

            var operaciones = new List<OperacionLeida>();
            // Todas las operaciones vistas, también las que no se pudieron leer: para revisar los overrides.
            var vistas = new HashSet<string>(StringComparer.Ordinal);
            if (contrato.TryGetProperty("paths", out var rutas) && rutas.ValueKind == JsonValueKind.Object)
            {
                foreach (var ruta in rutas.EnumerateObject())
                {
                    if (ruta.Value.ValueKind != JsonValueKind.Object) continue;
                    foreach (var metodo in ruta.Value.EnumerateObject())
                    {
                        var op = metodo.Value;
                        if (op.ValueKind != JsonValueKind.Object || !op.TryGetProperty("operationId", out var id) ||
                            id.ValueKind != JsonValueKind.String) continue;
                        // Un alias es la misma acción que otra operación: no tiene método propio (Node hace lo mismo).
                        if (op.TryGetProperty("x-alias-de", out _)) continue;
                        if (!Metodos.Contains(metodo.Name))
                        {
                            errores.Add($"{id.GetString()}: método {metodo.Name.ToUpperInvariant()} no soportado");
                            continue;
                        }
                        vistas.Add(id.GetString()!);
                        overrides.TryGetValue(id.GetString()!, out var ajuste);
                        var leida = LeerOperacion(contrato, id.GetString()!, metodo.Name.ToUpperInvariant(), ruta.Name, ruta.Value, op, ajuste, errores);
                        if (leida != null) operaciones.Add(leida);
                    }
                }
            }
            else
            {
                errores.Add("paths no es un objeto");
            }
            operaciones.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var op in operaciones)
            {
                if (!ids.Add(op.Id)) errores.Add($"{op.Id}: el operationId está repetido");
            }
            foreach (var id in overrides.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                if (!vistas.Contains(id)) errores.Add($"{id}: el override nombra una operación que no existe en el contrato (o es un alias)");
            }
            RevisarMetodos(operaciones, errores);
            var esquemas = LectorDeEsquemas.Leer(contrato, errores);

            if (errores.Count > 0) throw new ContratoInvalidoException(errores);
            return new ContratoLeido(version!, operaciones, esquemas);
        }

        private static OperacionLeida? LeerOperacion(
            JsonElement contrato, string id, string metodo, string ruta, JsonElement item, JsonElement op, Override? ajuste, List<string> errores)
        {
            var cantidadDeErrores = errores.Count;

            // Los parámetros de la operación pisan a los del path item con el mismo nombre y lugar, en su posición.
            var claves = new List<string>();
            var parametros = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var fuente in new[] { item, op })
            {
                if (!fuente.TryGetProperty("parameters", out var lista) || lista.ValueKind != JsonValueKind.Array) continue;
                foreach (var crudo in lista.EnumerateArray())
                {
                    var p = Resolver(contrato, crudo, id, errores);
                    if (p is null || Texto(p.Value, "name") is not string nombre || Texto(p.Value, "in") is not string lugar) continue;
                    var clave = lugar + ":" + nombre;
                    if (!parametros.ContainsKey(clave)) claves.Add(clave);
                    parametros[clave] = p.Value;
                }
            }
            var todos = claves.Select(c => parametros[c]).ToList();
            var deRuta = new HashSet<string>(todos.Where(p => Texto(p, "in") == "path").Select(p => Texto(p, "name")!), StringComparer.Ordinal);
            var deQuery = todos.Where(p => Texto(p, "in") == "query").Select(p => Texto(p, "name")!).ToList();

            var enRuta = ParametroDeRuta.Matches(ruta).Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            foreach (var nombre in enRuta)
            {
                if (!deRuta.Contains(nombre)) errores.Add($"{id}: {{{nombre}}} está en la ruta pero no es un parámetro de ruta");
            }
            foreach (var nombre in deRuta)
            {
                if (!enRuta.Contains(nombre)) errores.Add($"{id}: el parámetro de ruta `{nombre}` no está en {ruta}");
            }

            var quitar = ajuste?.QuitarDeQuery ?? Array.Empty<string>();
            foreach (var nombre in quitar)
            {
                if (!deQuery.Contains(nombre)) errores.Add($"{id}: el override quita `{nombre}` de la query, pero no es un parámetro de query");
            }
            var enQuery = deQuery.Where(n => !quitar.Contains(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();

            var ambienteEnRuta = deRuta.Contains("ambiente");
            var ambienteEnQuery = deQuery.Contains("ambiente");
            if (ambienteEnRuta && ambienteEnQuery) errores.Add($"{id}: `ambiente` está en la ruta y en la query");
            var ambiente = ambienteEnRuta ? "Ruta" : ambienteEnQuery ? "Query" : "Ninguna";
            if (op.TryGetProperty("x-sdk-ambiente-obligatorio", out var obligatorio) && obligatorio.ValueKind == JsonValueKind.True && ambiente == "Ninguna")
            {
                errores.Add($"{id}: x-sdk-ambiente-obligatorio sin un parámetro `ambiente`");
            }

            var delCuerpo = new List<string>();
            var requeridosDelCuerpo = new List<string>();
            if (op.TryGetProperty("requestBody", out var requestBody))
            {
                (delCuerpo, requeridosDelCuerpo) = LeerCuerpo(contrato, id, requestBody, deRuta.Concat(deQuery).ToList(), errores);
            }

            var cabeceras = LeerCabeceras(id, todos.Where(p => Texto(p, "in") == "header").Select(p => Texto(p, "name")!).ToList(),
                deRuta.Concat(deQuery).Concat(delCuerpo).ToList(), errores);
            var cabeceraDe = cabeceras.ToDictionary(c => c.Value, c => c.Key, StringComparer.Ordinal);

            var reintentable = LeerReintentable(id, op, errores);
            var (grupo, nombreDelMetodo) = LeerMetodo(id, op, errores);

            var requeridos = new List<string>(enRuta.Where(n => n != "ambiente"));
            requeridos.AddRange(todos
                .Where(p => Texto(p, "in") == "query" && EsRequerido(p))
                .Select(p => Texto(p, "name")!)
                .Where(n => n != "ambiente" && !quitar.Contains(n))
                .OrderBy(n => n, StringComparer.Ordinal));
            requeridos.AddRange(todos
                .Where(p => Texto(p, "in") == "header" && EsRequerido(p) && cabeceraDe.ContainsKey(Texto(p, "name")!))
                .Select(p => cabeceraDe[Texto(p, "name")!])
                .OrderBy(n => n, StringComparer.Ordinal));
            requeridos.AddRange(requeridosDelCuerpo);

            if (errores.Count > cantidadDeErrores || reintentable is null) return null;
            return new OperacionLeida(
                id,
                metodo,
                ruta,
                enRuta,
                enQuery,
                cabeceras,
                delCuerpo,
                requeridos,
                ambiente,
                op.TryGetProperty("x-idempotente", out var idempotente) && idempotente.ValueKind == JsonValueKind.True,
                reintentable.Value.Automatico,
                reintentable.Value.Manual,
                reintentable.Value.Nunca,
                grupo,
                nombreDelMetodo,
                (ajuste?.QueryFija ?? new Dictionary<string, string>()).OrderBy(p => p.Key, StringComparer.Ordinal).ToList());
        }

        private static bool EsRequerido(JsonElement parametro) =>
            parametro.TryGetProperty("required", out var requerido) && requerido.ValueKind == JsonValueKind.True;

        /// <summary>
        /// Las propiedades del cuerpo (ordenadas) y, si el cuerpo es obligatorio (<c>required: true</c>), las
        /// obligatorias de su esquema (ordenadas). El cuerpo tiene que ser un objeto JSON con propiedades, y ninguna
        /// puede llamarse como un parámetro de ruta o de query, ni como <c>ambiente</c> sin distinguir mayúsculas.
        /// </summary>
        private static (List<string> Propiedades, List<string> Requeridas) LeerCuerpo(
            JsonElement contrato, string id, JsonElement requestBody, IReadOnlyList<string> parametros, List<string> errores)
        {
            var vacio = (new List<string>(), new List<string>());
            var cuerpo = Resolver(contrato, requestBody, id, errores);
            if (cuerpo is null) return vacio;
            if (!cuerpo.Value.TryGetProperty("content", out var contenido) || !contenido.TryGetProperty("application/json", out var json) ||
                !json.TryGetProperty("schema", out var crudo))
            {
                errores.Add($"{id}: el cuerpo no es application/json");
                return vacio;
            }
            var esquema = Resolver(contrato, crudo, id, errores);
            if (esquema is null) return vacio;
            if (Texto(esquema.Value, "type") != "object")
            {
                errores.Add($"{id}: el cuerpo no es un objeto");
                return vacio;
            }
            var propiedades = esquema.Value.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object
                ? props.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToList()
                : new List<string>();
            if (propiedades.Count == 0) errores.Add($"{id}: el cuerpo no tiene propiedades");
            foreach (var nombre in propiedades)
            {
                if (parametros.Contains(nombre)) errores.Add($"{id}: la propiedad del cuerpo `{nombre}` se llama como un parámetro de ruta o de query");
                if (string.Equals(nombre, "ambiente", StringComparison.OrdinalIgnoreCase))
                {
                    errores.Add($"{id}: la propiedad del cuerpo `{nombre}` se llama como `ambiente` (sin distinguir mayúsculas)");
                }
            }
            var requeridas = new List<string>();
            if (cuerpo.Value.TryGetProperty("required", out var obligatorio) && obligatorio.ValueKind == JsonValueKind.True &&
                esquema.Value.TryGetProperty("required", out var lista) && lista.ValueKind == JsonValueKind.Array)
            {
                requeridas = lista.EnumerateArray()
                    .Where(r => r.ValueKind == JsonValueKind.String && propiedades.Contains(r.GetString()!))
                    .Select(r => r.GetString()!)
                    .OrderBy(n => n, StringComparer.Ordinal)
                    .ToList();
            }
            return (propiedades, requeridas);
        }

        /// <summary>
        /// Los parámetros de cabecera, por su nombre en el SDK: la cabecera sin <c>X-</c> inicial, en camelCase
        /// (<c>X-Consultar-Sii</c> → <c>consultarSii</c>), ordenados. Ese nombre no puede chocar con otro parámetro.
        /// </summary>
        private static List<KeyValuePair<string, string>> LeerCabeceras(string id, IReadOnlyList<string> cabeceras, IReadOnlyList<string> otros, List<string> errores)
        {
            var pares = new List<KeyValuePair<string, string>>();
            foreach (var cabecera in cabeceras)
            {
                var sinX = Regex.Replace(cabecera, "^x-", "", RegexOptions.IgnoreCase);
                var nombre = string.Concat(Regex.Split(sinX, "[-_]+")
                    .Where(parte => parte.Length > 0)
                    .Select((parte, i) =>
                    {
                        var minusculas = parte.ToLowerInvariant();
                        return i == 0 ? minusculas : char.ToUpperInvariant(minusculas[0]) + minusculas.Substring(1);
                    }));
                if (!Identificador.IsMatch(nombre))
                {
                    errores.Add($"{id}: la cabecera {cabecera} no da un nombre válido en el SDK ({nombre})");
                }
                else if (otros.Contains(nombre) || pares.Any(p => p.Key == nombre))
                {
                    errores.Add($"{id}: la cabecera {cabecera} se llamaría `{nombre}`, como otro parámetro o propiedad del cuerpo");
                }
                else
                {
                    pares.Add(new KeyValuePair<string, string>(nombre, cabecera));
                }
            }
            return pares.OrderBy(p => p.Key, StringComparer.Ordinal).ToList();
        }

        /// <summary>Las tres listas de <c>x-reintentable</c>.</summary>
        private static (List<string> Automatico, List<string> Manual, List<string> Nunca)? LeerReintentable(string id, JsonElement op, List<string> errores)
        {
            var listas = new List<List<string>>();
            foreach (var nombre in new[] { "automatico", "manual", "nunca" })
            {
                if (!op.TryGetProperty("x-reintentable", out var valor) || valor.ValueKind != JsonValueKind.Object ||
                    !valor.TryGetProperty(nombre, out var lista) || lista.ValueKind != JsonValueKind.Array ||
                    lista.EnumerateArray().Any(c => c.ValueKind != JsonValueKind.String))
                {
                    errores.Add($"{id}: x-reintentable.{nombre} no es una lista de textos");
                    return null;
                }
                listas.Add(lista.EnumerateArray().Select(c => c.GetString()!).ToList());
            }
            return (listas[0], listas[1], listas[2]);
        }

        /// <summary>
        /// El grupo (<c>x-sdk-group</c> partido en sus puntos) y el nombre (<c>x-sdk-name</c> en camelCase, sin puntos
        /// ni guiones bajos), como en Node.
        /// </summary>
        private static (List<string> Grupo, string Nombre) LeerMetodo(string id, JsonElement op, List<string> errores)
        {
            var grupoCrudo = Texto(op, "x-sdk-group");
            var grupo = grupoCrudo is null ? new List<string>() : grupoCrudo.Split('.').ToList();
            if (grupo.Count == 0 || !grupo.All(parte => Identificador.IsMatch(parte)))
            {
                errores.Add($"{id}: x-sdk-group {grupoCrudo ?? "(falta)"} no da un grupo válido en el SDK");
            }
            var nombreCrudo = Texto(op, "x-sdk-name");
            var nombre = nombreCrudo is null
                ? ""
                : string.Concat(Regex.Split(nombreCrudo, "[._]").Select((parte, i) =>
                    i == 0 || parte.Length == 0 ? parte : char.ToUpperInvariant(parte[0]) + parte.Substring(1)));
            if (!Identificador.IsMatch(nombre))
            {
                errores.Add($"{id}: x-sdk-name {nombreCrudo ?? "(falta)"} no da un nombre de método válido en el SDK");
            }
            return (grupo, nombre);
        }

        /// <summary>
        /// Dos operaciones no pueden dar el mismo método, ni un método llamarse como un grupo del mismo nivel.
        /// </summary>
        private static void RevisarMetodos(IReadOnlyList<OperacionLeida> operaciones, List<string> errores)
        {
            var metodos = new Dictionary<string, string>(StringComparer.Ordinal);
            var grupos = new HashSet<string>(StringComparer.Ordinal);
            foreach (var op in operaciones)
            {
                for (var i = 1; i <= op.Grupo.Count; i++) grupos.Add(string.Join(".", op.Grupo.Take(i)));
                var camino = string.Join(".", op.Grupo.Concat(new[] { op.Nombre }));
                if (metodos.TryGetValue(camino, out var otra)) errores.Add($"{op.Id}: el método {camino} ya es de {otra}");
                else metodos[camino] = op.Id;
            }
            foreach (var metodo in metodos.OrderBy(m => m.Key, StringComparer.Ordinal))
            {
                if (grupos.Contains(metodo.Key)) errores.Add($"{metodo.Value}: el método {metodo.Key} se llama como un grupo");
            }
        }

        /// <summary>Sigue un <c>$ref</c> local (<c>#/...</c>) hasta el objeto que nombra; anota el error si no existe.</summary>
        private static JsonElement? Resolver(JsonElement contrato, JsonElement valor, string contexto, List<string> errores)
        {
            for (var saltos = 0; valor.ValueKind == JsonValueKind.Object && valor.TryGetProperty("$ref", out var referencia); saltos++)
            {
                var texto = referencia.GetString() ?? "";
                if (!texto.StartsWith("#/", StringComparison.Ordinal) || saltos > 20)
                {
                    errores.Add($"{contexto}: no se puede resolver {texto}");
                    return null;
                }
                JsonElement? actual = contrato;
                foreach (var parte in texto.Substring(2).Split('/').Select(p => p.Replace("~1", "/").Replace("~0", "~")))
                {
                    actual = actual.Value.ValueKind == JsonValueKind.Object && actual.Value.TryGetProperty(parte, out var hijo) ? hijo : (JsonElement?)null;
                    if (actual is null) break;
                }
                if (actual is null)
                {
                    errores.Add($"{contexto}: {texto} no existe");
                    return null;
                }
                valor = actual.Value;
            }
            return valor;
        }

        private static string? Texto(JsonElement objeto, string propiedad) =>
            objeto.ValueKind == JsonValueKind.Object && objeto.TryGetProperty(propiedad, out var valor) && valor.ValueKind == JsonValueKind.String
                ? valor.GetString()
                : null;
    }

    /// <summary>El contrato tiene algo que el generador no sabe traducir; el mensaje lista cada problema.</summary>
    internal sealed class ContratoInvalidoException : Exception
    {
        internal ContratoInvalidoException(IReadOnlyList<string> errores)
            : base("El contrato no se puede generar:\n- " + string.Join("\n- ", errores.Distinct()))
        {
        }
    }
}
