using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Enrolamiento.Generator
{
    /// <summary>Dónde va una propiedad de una clase <c>…Parametros</c>.</summary>
    internal enum LugarDelParametro { Ruta, Query, Cabecera, Cuerpo }

    /// <summary>
    /// Una propiedad de la clase <c>…Parametros</c> de una operación. <paramref name="Clave"/> es su clave en el
    /// diccionario del núcleo (el nombre del contrato; de una cabecera, su nombre en camelCase);
    /// <paramref name="Nombre"/>, el de la propiedad (el del contrato; de una cabecera, en PascalCase), e
    /// <paramref name="Identificador"/>, el mismo con <c>@</c> si es palabra reservada. <paramref name="Tipo"/> y
    /// <paramref name="TipoApi"/> ya son anulables. <paramref name="Cabecera"/> es la cabecera HTTP, si va en una.
    /// </summary>
    internal sealed record PropiedadDeParametros(
        string Clave,
        string Nombre,
        string Identificador,
        string Tipo,
        string TipoApi,
        LugarDelParametro Lugar,
        string? Cabecera,
        string? Descripcion);

    /// <summary>
    /// Lo que el SDK necesita de una operación: lo que va a <c>Catalogo.g.cs</c> y, para la capa tipada, su resumen,
    /// las propiedades de su clase <c>…Parametros</c> (ruta, query, cabeceras y cuerpo, en ese orden) y el tipo de su
    /// respuesta 200 (texto de C# y de <c>PublicAPI.Unshipped.txt</c>).
    /// </summary>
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
        IReadOnlyList<KeyValuePair<string, string>> QueryFija,
        string? Resumen,
        IReadOnlyList<PropiedadDeParametros> Propiedades,
        string TipoRespuesta,
        string TipoRespuestaApi);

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
        /// <summary>
        /// La descripción de <c>ambiente</c> en las clases <c>…Parametros</c>: la del SDK, no la del contrato. Markdown,
        /// como el texto del contrato.
        /// </summary>
        private const string DescripcionDeAmbiente =
            "Ambiente del SII. Requerido, aquí o en el `Ambiente` del cliente: 0 = Homologación, 1 = Producción. Si no viene en " +
            "ninguno de los dos, o no es 0 ni 1, la llamada lanza `ErrorDeConfiguracion` antes de enviar nada.";

        private static readonly Regex IdentificadorDeCSharp = new Regex("^[A-Za-z_][A-Za-z0-9_]*$");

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
            RevisarNombresDeTipos(operaciones, esquemas, errores);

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
            var esquemasDelCuerpo = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            if (op.TryGetProperty("requestBody", out var requestBody))
            {
                (delCuerpo, requeridosDelCuerpo, esquemasDelCuerpo) = LeerCuerpo(contrato, id, requestBody, deRuta.Concat(deQuery).ToList(), errores);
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

            var porNombre = todos.ToDictionary(p => Texto(p, "in") + ":" + Texto(p, "name"), p => p, StringComparer.Ordinal);
            var propiedades = new List<PropiedadDeParametros>();
            foreach (var nombre in enRuta)
            {
                AgregarPropiedad(contrato, id, propiedades, nombre, nombre, porNombre["path:" + nombre], LugarDelParametro.Ruta, null, errores);
            }
            foreach (var nombre in enQuery)
            {
                AgregarPropiedad(contrato, id, propiedades, nombre, nombre, porNombre["query:" + nombre], LugarDelParametro.Query, null, errores);
            }
            foreach (var cabecera in cabeceras)
            {
                AgregarPropiedad(contrato, id, propiedades, cabecera.Key, Pascal(cabecera.Key), porNombre["header:" + cabecera.Value],
                    LugarDelParametro.Cabecera, cabecera.Value, errores);
            }
            foreach (var nombre in delCuerpo)
            {
                AgregarPropiedad(contrato, id, propiedades, nombre, nombre, esquemasDelCuerpo[nombre], LugarDelParametro.Cuerpo, null, errores);
            }
            foreach (var repetido in propiedades.GroupBy(p => p.Nombre, StringComparer.Ordinal).Where(g => g.Count() > 1))
            {
                errores.Add($"{id}: dos parámetros darían la propiedad `{repetido.Key}`");
            }
            var respuesta = LeerRespuesta(contrato, id, op, errores);

            if (errores.Count > cantidadDeErrores || reintentable is null || respuesta is null) return null;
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
                (ajuste?.QueryFija ?? new Dictionary<string, string>()).OrderBy(p => p.Key, StringComparer.Ordinal).ToList(),
                Texto(op, "summary"),
                propiedades,
                // Anulable: un 2xx «sin datos» devuelve null (sdk-conformance, GUIDELINES §5), aunque el contrato no lo admita.
                (respuesta with { Anulable = true }).ConNulo,
                (respuesta with { Anulable = true }).ApiConNulo);
        }

        /// <summary>
        /// Agrega la propiedad de un parámetro (o de una propiedad del cuerpo) a la clase <c>…Parametros</c>, con su
        /// tipo anulable: lo que el llamador deja en <see langword="null"/> no se envía. <c>ambiente</c> es siempre
        /// <c>Ambiente?</c> (decisión 2).
        /// </summary>
        private static void AgregarPropiedad(
            JsonElement contrato, string id, List<PropiedadDeParametros> propiedades, string clave, string nombre, JsonElement fuente,
            LugarDelParametro lugar, string? cabecera, List<string> errores)
        {
            var donde = $"{id}, parámetro {nombre}";
            if (!IdentificadorDeCSharp.IsMatch(nombre))
            {
                errores.Add($"{donde}: el nombre no sirve como identificador de C#");
                return;
            }
            string tipo, api;
            if (clave == "ambiente" && lugar != LugarDelParametro.Cuerpo)
            {
                (tipo, api) = ("Ambiente?", "Enrolamiento.Ambiente?");
            }
            else
            {
                // Un parámetro lleva su esquema en `schema`; una propiedad del cuerpo es el esquema.
                var esquema = lugar == LugarDelParametro.Cuerpo ? fuente : fuente.TryGetProperty("schema", out var s) ? s : (JsonElement?)null;
                if (esquema is null)
                {
                    errores.Add($"{donde}: no tiene schema");
                    return;
                }
                var traducido = LectorDeEsquemas.TraducirFuera(contrato, esquema.Value, donde, errores);
                if (traducido is null) return;
                var anulable = traducido with { Anulable = true };
                (tipo, api) = (anulable.ConNulo, anulable.ApiConNulo);
            }
            // El texto del contrato sobre `ambiente` («si se omite, opera en producción») no vale en el SDK, que lo exige
            // (decisión 2): se reemplaza.
            // Sin descripción propia, la del esquema al que apunta con $ref (DatosReiniciar.Paso → ReiniciarProceso).
            var esquemaDeLaPropiedad = lugar == LugarDelParametro.Cuerpo ? fuente : fuente.TryGetProperty("schema", out var s2) ? s2 : default;
            var descripcion = clave == "ambiente" && lugar != LugarDelParametro.Cuerpo
                ? DescripcionDeAmbiente
                : Texto(fuente, "description") ??
                  (lugar != LugarDelParametro.Cuerpo ? Texto(esquemaDeLaPropiedad, "description") : null) ??
                  LectorDeEsquemas.DescripcionReferida(esquemaDeLaPropiedad, Esquemas(contrato));
            propiedades.Add(new PropiedadDeParametros(
                clave,
                nombre,
                LectorDeEsquemas.PalabrasReservadas.Contains(nombre) ? "@" + nombre : nombre,
                tipo,
                api,
                lugar,
                cabecera,
                descripcion));
        }

        /// <summary>
        /// El tipo de la respuesta <c>200</c> <c>application/json</c> (la que Node toma), no anulable en el contrato. Sin
        /// ella, o anulable, la operación no se genera. El método la devuelve anulable: un 2xx «sin datos» es
        /// <see langword="null"/>.
        /// </summary>
        private static LectorDeEsquemas.Tipo? LeerRespuesta(JsonElement contrato, string id, JsonElement op, List<string> errores)
        {
            if (!op.TryGetProperty("responses", out var respuestas) || !respuestas.TryGetProperty("200", out var crudo))
            {
                errores.Add($"{id}: no tiene respuesta 200");
                return null;
            }
            var respuesta = Resolver(contrato, crudo, id, errores);
            if (respuesta is null) return null;
            if (!respuesta.Value.TryGetProperty("content", out var contenido) || !contenido.TryGetProperty("application/json", out var json) ||
                !json.TryGetProperty("schema", out var esquema))
            {
                errores.Add($"{id}: la respuesta 200 no es application/json con schema");
                return null;
            }
            var tipo = LectorDeEsquemas.TraducirFuera(contrato, esquema, $"{id}, respuesta 200", errores);
            if (tipo is null) return null;
            if (tipo.Anulable)
            {
                errores.Add($"{id}: la respuesta 200 admite null, y el método promete un valor");
                return null;
            }
            return tipo;
        }

        /// <summary>
        /// Los tipos de la capa tipada (<c>…Parametros</c> y <c>Grupo…</c>) no pueden llamarse como otro tipo generado,
        /// una propiedad no puede llamarse como su clase (CS0542) y dos operaciones no pueden dar el mismo método
        /// <c>…Async</c> (en PascalCase).
        /// </summary>
        private static void RevisarNombresDeTipos(IReadOnlyList<OperacionLeida> operaciones, EsquemasLeidos esquemas, List<string> errores)
        {
            var tipos = new Dictionary<string, string>(StringComparer.Ordinal);
            void Registrar(string nombre, string origen)
            {
                if (tipos.TryGetValue(nombre, out var otro))
                {
                    if (otro != origen) errores.Add($"{origen}: el tipo {nombre} ya es de {otro}");
                }
                else
                {
                    tipos[nombre] = origen;
                }
            }
            foreach (var e in esquemas.Enums) Registrar(e.Nombre, "esquema " + e.Nombre);
            foreach (var m in esquemas.Modelos) Registrar(m.Nombre, "esquema " + m.Nombre);
            var metodos = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var op in operaciones)
            {
                var metodo = ClaseDeGrupo(op.Grupo) + "." + Pascal(op.Nombre) + "Async";
                if (metodos.TryGetValue(metodo, out var otra)) errores.Add($"{op.Id}: el método {metodo} ya es de {otra}");
                else metodos[metodo] = op.Id;
                var clase = ClaseDeParametros(op);
                Registrar(clase, op.Id);
                foreach (var propiedad in op.Propiedades.Where(p => p.Nombre == clase))
                {
                    errores.Add($"{op.Id}: la propiedad {propiedad.Nombre} se llama como su clase, y C# no lo permite");
                }
                for (var i = 1; i <= op.Grupo.Count; i++) Registrar(ClaseDeGrupo(op.Grupo.Take(i)), "grupo " + string.Join(".", op.Grupo.Take(i)));
            }
        }

        /// <summary>La primera letra en mayúscula: <c>anulacionMasivaAnular</c> → <c>AnulacionMasivaAnular</c>.</summary>
        internal static string Pascal(string nombre) => nombre.Length == 0 ? nombre : char.ToUpperInvariant(nombre[0]) + nombre.Substring(1);

        /// <summary>La clase de parámetros: <c>&lt;Grupo&gt;&lt;Nombre&gt;Parametros</c>, p. ej. <c>CertificacionesV1ConsultarParametros</c>.</summary>
        internal static string ClaseDeParametros(OperacionLeida op) => string.Concat(op.Grupo.Select(Pascal)) + Pascal(op.Nombre) + "Parametros";

        /// <summary>La clase de un grupo: <c>Grupo&lt;Camino&gt;</c>, p. ej. <c>GrupoCertificacionesV1</c>.</summary>
        internal static string ClaseDeGrupo(IEnumerable<string> camino) => "Grupo" + string.Concat(camino.Select(Pascal));

        private static bool EsRequerido(JsonElement parametro) =>
            parametro.TryGetProperty("required", out var requerido) && requerido.ValueKind == JsonValueKind.True;

        /// <summary>
        /// Las propiedades del cuerpo (ordenadas) y, si el cuerpo es obligatorio (<c>required: true</c>), las
        /// obligatorias de su esquema (ordenadas). El cuerpo tiene que ser un objeto JSON con propiedades, y ninguna
        /// puede llamarse como un parámetro de ruta o de query, ni como <c>ambiente</c> sin distinguir mayúsculas.
        /// </summary>
        private static (List<string> Propiedades, List<string> Requeridas, Dictionary<string, JsonElement> Esquemas) LeerCuerpo(
            JsonElement contrato, string id, JsonElement requestBody, IReadOnlyList<string> parametros, List<string> errores)
        {
            var vacio = (new List<string>(), new List<string>(), new Dictionary<string, JsonElement>(StringComparer.Ordinal));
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
            var esquemas = propiedades.ToDictionary(n => n, n => props.GetProperty(n), StringComparer.Ordinal);
            return (propiedades, requeridas, esquemas);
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
            // Los nombres van a clases y métodos de C#: sin el `$` que JavaScript admite.
            if (grupo.Count == 0 || !grupo.All(parte => IdentificadorDeCSharp.IsMatch(parte)))
            {
                errores.Add($"{id}: x-sdk-group {grupoCrudo ?? "(falta)"} no da un grupo válido en el SDK");
            }
            var nombreCrudo = Texto(op, "x-sdk-name");
            var nombre = nombreCrudo is null
                ? ""
                : string.Concat(Regex.Split(nombreCrudo, "[._]").Select((parte, i) =>
                    i == 0 || parte.Length == 0 ? parte : char.ToUpperInvariant(parte[0]) + parte.Substring(1)));
            if (!IdentificadorDeCSharp.IsMatch(nombre))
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

        /// <summary><c>components/schemas</c>, o un elemento sin valor si el contrato no lo tiene.</summary>
        private static JsonElement Esquemas(JsonElement contrato) =>
            contrato.TryGetProperty("components", out var componentes) && componentes.ValueKind == JsonValueKind.Object &&
            componentes.TryGetProperty("schemas", out var esquemas)
                ? esquemas
                : default;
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
