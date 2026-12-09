using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Enrolamiento
{
    /// <summary>Cómo el SDK lee y escribe el JSON de la API.</summary>
    internal static class Json
    {
        /// <summary>
        /// Las opciones de <see cref="JsonSerializer"/> del SDK, para los modelos de <c>Generated/Modelos.g.cs</c> y los
        /// valores del cuerpo:
        /// <list type="bullet">
        /// <item>Sin política de nombres y distinguiendo mayúsculas: las claves son las del contrato tal cual (decisión 1).</item>
        /// <item>Sin convertidores: los enums se leen y escriben como número, que es lo de omisión. Un entero que el
        /// contrato no lista se conserva (<c>(EstadoCertificacion)7</c>) y vuelve a salir como <c>7</c>.</item>
        /// <item>Las claves que el modelo no tiene se ignoran: la API puede agregar campos.</item>
        /// <item>Una propiedad <c>null</c> no se escribe, como Node omite <c>undefined</c>: en los modelos, <c>null</c>
        /// es «no vino» o «no lo envíe».</item>
        /// <item>Los caracteres no ASCII se escriben tal cual, como Node: el JSON va a la API, no a una página.</item>
        /// </list>
        /// </summary>
        internal static readonly JsonSerializerOptions Opciones = new JsonSerializerOptions
        {
            PropertyNamingPolicy = null,
            PropertyNameCaseInsensitive = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
    
        /// <summary>
        /// Lee <paramref name="texto"/> (ya decodificado con <see cref="Utf8"/> y sin el BOM inicial que se ignora) como
        /// un solo valor JSON completo, con las reglas U3 y U5 de sdk-conformance (GUIDELINES §5, «Unicode mal
        /// formado»), o devuelve <see langword="null"/> si no es JSON. Nunca lanza.
        /// <list type="bullet">
        /// <item>U3: antes del parser, <see cref="EscanerJson.SinSurrogatesSueltos"/> cambia cada surrogate escapado sin
        /// pareja por U+FFFD, en textos y claves.</item>
        /// <item>U5: <c>NaN</c>, <c>Infinity</c> y <c>-Infinity</c> no son JSON (el lector de System.Text.Json los
        /// rechaza). Con una clave repetida gana la última, entera, en el lugar de la primera (como <c>JSON.parse</c>):
        /// <c>{"a":{"b":1},"a":{"c":2}}</c> es <c>{"a":{"c":2}}</c>. No depende de cómo trate las repetidas cada
        /// versión de System.Text.Json: el valor devuelto ya no las tiene.</item>
        /// <item>Un U+FEFF al comienzo (un segundo BOM) no es JSON, aunque el parser lo saltaría.</item>
        /// <item>Hasta 64 niveles de anidación, sin comentarios ni comas finales: las opciones de omisión.</item>
        /// </list>
        /// </summary>
        internal static JsonElement? Leer(string texto)
        {
            if (texto.Length > 0 && texto[0] == '\uFEFF') return null;
            // El texto de Utf8 está bien formado, y el escáner solo cambia escapes: Encoding.UTF8 no reemplaza nada.
            var bytes = Encoding.UTF8.GetBytes(EscanerJson.SinSurrogatesSueltos(texto));
            JsonDocument documento;
            try
            {
                documento = JsonDocument.Parse(bytes);
            }
            catch (JsonException)
            {
                return null;
            }
            using (documento)
            {
                var raiz = documento.RootElement;
                return TieneClavesRepetidas(raiz) ? SinClavesRepetidas(raiz) : raiz.Clone();
            }
        }

        private static bool TieneClavesRepetidas(JsonElement valor)
        {
            switch (valor.ValueKind)
            {
                case JsonValueKind.Object:
                    var vistas = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var propiedad in valor.EnumerateObject())
                    {
                        if (!vistas.Add(propiedad.Name) || TieneClavesRepetidas(propiedad.Value)) return true;
                    }
                    return false;
                case JsonValueKind.Array:
                    foreach (var elemento in valor.EnumerateArray())
                    {
                        if (TieneClavesRepetidas(elemento)) return true;
                    }
                    return false;
                default:
                    return false;
            }
        }

        /// <summary><paramref name="valor"/> reescrito sin claves repetidas: la última gana, en el lugar de la primera.</summary>
        private static JsonElement SinClavesRepetidas(JsonElement valor)
        {
            using var memoria = new MemoryStream();
            using (var escritor = new Utf8JsonWriter(memoria, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                Escribir(escritor, valor);
            }
            using var documento = JsonDocument.Parse(memoria.ToArray());
            return documento.RootElement.Clone();
        }

        private static void Escribir(Utf8JsonWriter escritor, JsonElement valor)
        {
            switch (valor.ValueKind)
            {
                case JsonValueKind.Object:
                    var orden = new List<string>();
                    var ultimo = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                    foreach (var propiedad in valor.EnumerateObject())
                    {
                        if (!ultimo.ContainsKey(propiedad.Name)) orden.Add(propiedad.Name);
                        ultimo[propiedad.Name] = propiedad.Value;
                    }
                    escritor.WriteStartObject();
                    foreach (var clave in orden)
                    {
                        escritor.WritePropertyName(clave);
                        Escribir(escritor, ultimo[clave]);
                    }
                    escritor.WriteEndObject();
                    return;
                case JsonValueKind.Array:
                    escritor.WriteStartArray();
                    foreach (var elemento in valor.EnumerateArray()) Escribir(escritor, elemento);
                    escritor.WriteEndArray();
                    return;
                default:
                    valor.WriteTo(escritor);
                    return;
            }
        }
    }
}
