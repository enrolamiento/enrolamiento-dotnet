using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Enrolamiento.Tests.Conformance
{
    /// <summary>
    /// La forma de los vectores de <c>enrolamiento/sdk-conformance</c> que entiende este ejecutor (README de ese
    /// repositorio, «Cómo se leen los vectores»), como <c>test/formato-de-vectores.ts</c> del SDK de Node. Rechaza una
    /// <c>version</c> que no conoce y toda clave que no conoce, en el caso, en <c>entrada</c>, en <c>esperado</c> y en
    /// cada respuesta simulada: un ejecutor que ignorara <c>cuerpoBase64</c> correría el caso con el cuerpo vacío y
    /// pasaría sin probar nada.
    /// </summary>
    internal static class FormatoDeVectores
    {
        /// <summary>Los archivos de casos y las versiones de su formato que este ejecutor entiende. El formato 2 amplía el 1.</summary>
        internal static readonly IReadOnlyDictionary<string, int[]> VersionesConocidas = new Dictionary<string, int[]>
        {
            ["webhooks"] = new[] { 1 },
            ["ambiente"] = new[] { 1 },
            ["parametros"] = new[] { 1 },
            ["errores"] = new[] { 1, 2 },
            ["reintentos"] = new[] { 1, 2 },
        };

        /// <summary>Las versiones del corpus de UTF-8 (<c>utf8-corpus.json</c>) que este ejecutor entiende.</summary>
        internal static readonly int[] VersionesDelCorpus = { 1 };

        private static readonly string[] Llamada = { "operacion", "metodo", "params" };

        /// <summary>Comprueba la raíz de <paramref name="archivo"/> (sin extensión) y devuelve sus casos. Falla ante lo que no conoce.</summary>
        internal static IReadOnlyList<JsonElement> CasosDe(string archivo, JsonElement raiz)
        {
            if (!VersionesConocidas.TryGetValue(archivo, out var conocidas))
            {
                throw new InvalidOperationException($"{archivo}.json: este ejecutor no conoce ese archivo");
            }
            var donde = archivo + ".json";
            ComprobarClaves(donde, raiz, new[] { "version", "casos" });
            var version = raiz.GetProperty("version");
            if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var numero) || !conocidas.Contains(numero))
            {
                throw new InvalidOperationException(
                    $"{donde}: formato {version.GetRawText()}; este ejecutor entiende el {string.Join(" y el ", conocidas)}");
            }
            var casos = raiz.GetProperty("casos");
            if (casos.ValueKind != JsonValueKind.Array || casos.GetArrayLength() == 0)
            {
                throw new InvalidOperationException($"{donde}: no trae casos");
            }
            var lista = casos.EnumerateArray().ToList();
            for (var i = 0; i < lista.Count; i++) ComprobarCaso(archivo, numero, lista[i], i);
            return lista;
        }

        /// <summary>Comprueba el corpus de UTF-8 y devuelve sus casos. Falla ante lo que no conoce.</summary>
        internal static IReadOnlyList<JsonElement> CasosDelCorpus(JsonElement raiz)
        {
            const string donde = "utf8-corpus.json";
            ComprobarClaves(donde, raiz, new[] { "version", "semilla", "casos" });
            var version = raiz.GetProperty("version");
            if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var numero) || !VersionesDelCorpus.Contains(numero))
            {
                throw new InvalidOperationException(
                    $"{donde}: formato {version.GetRawText()}; este ejecutor entiende el {string.Join(" y el ", VersionesDelCorpus)}");
            }
            var casos = raiz.GetProperty("casos");
            if (casos.ValueKind != JsonValueKind.Array || casos.GetArrayLength() == 0)
            {
                throw new InvalidOperationException($"{donde}: no trae casos");
            }
            var lista = casos.EnumerateArray().ToList();
            for (var i = 0; i < lista.Count; i++)
            {
                ComprobarClaves($"{donde}, caso #{i + 1}", lista[i], new[] { "id", "tipo", "bytesBase64", "esperado" });
                BytesDeBase64($"{donde}, caso #{i + 1}", lista[i].GetProperty("bytesBase64"));
            }
            return lista;
        }

        /// <summary>Los bytes de un base64 canónico; falla si no lo es (relleno de más, caracteres fuera del alfabeto).</summary>
        internal static byte[] BytesDeBase64(string donde, JsonElement valor)
        {
            if (valor.ValueKind != JsonValueKind.String) throw new InvalidOperationException($"{donde}: el base64 no es un texto");
            var texto = valor.GetString()!;
            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(texto);
            }
            catch (FormatException)
            {
                throw new InvalidOperationException($"{donde}: no es base64");
            }
            if (Convert.ToBase64String(bytes) != texto) throw new InvalidOperationException($"{donde}: no es base64 canónico");
            return bytes;
        }

        private static void ComprobarCaso(string archivo, int version, JsonElement caso, int indice)
        {
            var nombre = caso.ValueKind == JsonValueKind.Object && caso.TryGetProperty("nombre", out var n) && n.ValueKind == JsonValueKind.String
                ? n.GetString()
                : "#" + indice;
            var donde = $"{archivo}.json, caso «{nombre}»";
            ComprobarClaves(donde, caso, new[] { "nombre", "entrada", "esperado" });
            var entrada = caso.GetProperty("entrada");
            var esperado = caso.GetProperty("esperado");
            switch (archivo)
            {
                case "webhooks":
                {
                    ComprobarClaves($"{donde}, entrada", entrada, new[] { "cuerpoBase64", "cabeceras", "secreto", "ahora" }, new[] { "toleranciaMs" });
                    var valido = EsVerdadero(esperado, "valido");
                    ComprobarClaves($"{donde}, esperado", esperado, valido ? new[] { "valido", "evento" } : new[] { "valido", "error" });
                    return;
                }
                case "ambiente":
                case "parametros":
                {
                    ComprobarClaves($"{donde}, entrada", entrada, Llamada.Concat(new[] { "ambienteDelCliente" }).ToArray());
                    if (EsVerdadero(esperado, "envia"))
                    {
                        ComprobarClaves($"{donde}, esperado", esperado, new[] { "envia", "metodoHttp", "ruta", "query", "cuerpo" }, new[] { "cabeceras" });
                    }
                    else
                    {
                        ComprobarClaves($"{donde}, esperado", esperado, new[] { "envia", "error" }, new[] { "sugerencia" });
                    }
                    return;
                }
                case "errores":
                {
                    ComprobarClaves($"{donde}, entrada", entrada, Llamada.Concat(new[] { "respuesta" }).ToArray());
                    ComprobarRespuesta($"{donde}, respuesta", entrada.GetProperty("respuesta"), version);
                    ComprobarClaves($"{donde}, esperado", esperado, new[]
                    {
                        "clase", "jerarquia", "status", "codigo", "subcodigo", "mensaje", "reintentable", "operacion", "urlDeAyuda",
                    });
                    return;
                }
                case "reintentos":
                {
                    ComprobarClaves($"{donde}, entrada", entrada, Llamada.Concat(new[] { "respuestas" }).ToArray(), new[] { "opcionesDelCliente" });
                    var respuestas = entrada.GetProperty("respuestas");
                    if (respuestas.ValueKind != JsonValueKind.Array) throw new InvalidOperationException($"{donde}: respuestas no es un arreglo");
                    var i = 0;
                    foreach (var respuesta in respuestas.EnumerateArray()) ComprobarRespuesta($"{donde}, respuesta {++i}", respuesta, version);
                    ComprobarClaves($"{donde}, esperado", esperado, new[] { "intentos" }, version == 1 ? new[] { "lanza" } : new[] { "lanza", "datos" });
                    return;
                }
            }
        }

        /// <summary>
        /// Una respuesta simulada: <c>{ "red": true }</c>, o <c>status</c> con <c>cabeceras</c> opcionales y el cuerpo.
        /// En el formato 2 el cuerpo es <c>cuerpo</c> (texto) o <c>cuerpoBase64</c> (bytes), exactamente uno; en el
        /// formato 1, solo <c>cuerpo</c>, opcional.
        /// </summary>
        private static void ComprobarRespuesta(string donde, JsonElement respuesta, int version)
        {
            if (respuesta.ValueKind == JsonValueKind.Object && respuesta.TryGetProperty("red", out var red))
            {
                ComprobarClaves(donde, respuesta, new[] { "red" });
                if (red.ValueKind != JsonValueKind.True) throw new InvalidOperationException($"{donde}: red tiene que ser true");
                return;
            }
            if (version == 1)
            {
                ComprobarClaves(donde, respuesta, new[] { "status" }, new[] { "cabeceras", "cuerpo" });
                return;
            }
            ComprobarClaves(donde, respuesta, new[] { "status" }, new[] { "cabeceras", "cuerpo", "cuerpoBase64" });
            var conTexto = respuesta.TryGetProperty("cuerpo", out _);
            var conBytes = respuesta.TryGetProperty("cuerpoBase64", out var base64);
            if (conTexto == conBytes) throw new InvalidOperationException($"{donde}: una respuesta trae cuerpo o cuerpoBase64, exactamente uno");
            if (conBytes) BytesDeBase64(donde + ", cuerpoBase64", base64);
        }

        private static bool EsVerdadero(JsonElement objeto, string clave) =>
            objeto.ValueKind == JsonValueKind.Object && objeto.TryGetProperty(clave, out var valor) && valor.ValueKind == JsonValueKind.True;

        /// <summary>Falla si <paramref name="objeto"/> no es un objeto, le falta una de <paramref name="obligatorias"/> o trae una clave fuera de las dos listas.</summary>
        private static void ComprobarClaves(string donde, JsonElement objeto, string[] obligatorias, string[]? opcionales = null)
        {
            if (objeto.ValueKind != JsonValueKind.Object) throw new InvalidOperationException($"{donde}: no es un objeto");
            var claves = objeto.EnumerateObject().Select(p => p.Name).ToList();
            var faltan = obligatorias.Where(c => !claves.Contains(c)).ToList();
            if (faltan.Count > 0) throw new InvalidOperationException($"{donde}: faltan claves: {string.Join(", ", faltan)}");
            var conocidas = new HashSet<string>(obligatorias.Concat(opcionales ?? Array.Empty<string>()), StringComparer.Ordinal);
            var desconocidas = claves.Where(c => !conocidas.Contains(c)).ToList();
            if (desconocidas.Count > 0) throw new InvalidOperationException($"{donde}: claves desconocidas: {string.Join(", ", desconocidas)}");
            var repetidas = claves.GroupBy(c => c, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            if (repetidas.Count > 0) throw new InvalidOperationException($"{donde}: claves repetidas: {string.Join(", ", repetidas)}");
        }
    }
}
