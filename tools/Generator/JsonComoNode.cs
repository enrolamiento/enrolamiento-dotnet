using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Enrolamiento.Generator
{
    /// <summary>
    /// Escribe JSON como <c>JSON.stringify(ordenarClaves(valor), null, 2)</c> de <c>scripts/pull-contract.mjs</c> en
    /// el SDK de Node: dos espacios de sangría, claves ordenadas y sin escapar lo que no es ASCII. Así la copia del
    /// contrato es la misma en los dos repositorios y el diff entre versiones muestra solo lo que cambió.
    /// </summary>
    internal static class JsonComoNode
    {
        internal static string Escribir(JsonElement valor)
        {
            var texto = new StringBuilder();
            Escribir(texto, valor, "");
            return texto.Append('\n').ToString();
        }

        private static void Escribir(StringBuilder texto, JsonElement valor, string sangria)
        {
            var interior = sangria + "  ";
            switch (valor.ValueKind)
            {
                case JsonValueKind.Object:
                    var propiedades = Ordenar(valor.EnumerateObject().GroupBy(p => p.Name).Select(g => g.Last())).ToList();
                    if (propiedades.Count == 0)
                    {
                        texto.Append("{}");
                        return;
                    }
                    texto.Append("{\n");
                    for (var i = 0; i < propiedades.Count; i++)
                    {
                        texto.Append(interior);
                        Cadena(texto, propiedades[i].Name);
                        texto.Append(": ");
                        Escribir(texto, propiedades[i].Value, interior);
                        texto.Append(i + 1 < propiedades.Count ? ",\n" : "\n");
                    }
                    texto.Append(sangria).Append('}');
                    return;
                case JsonValueKind.Array:
                    var elementos = valor.EnumerateArray().ToList();
                    if (elementos.Count == 0)
                    {
                        texto.Append("[]");
                        return;
                    }
                    texto.Append("[\n");
                    for (var i = 0; i < elementos.Count; i++)
                    {
                        texto.Append(interior);
                        Escribir(texto, elementos[i], interior);
                        texto.Append(i + 1 < elementos.Count ? ",\n" : "\n");
                    }
                    texto.Append(sangria).Append(']');
                    return;
                case JsonValueKind.String:
                    Cadena(texto, valor.GetString()!);
                    return;
                default:
                    texto.Append(valor.GetRawText());
                    return;
            }
        }

        /// <summary>
        /// El orden de las claves de un objeto de JavaScript tras ordenarlas: primero las que son índices de arreglo
        /// (<c>"200"</c>), por valor numérico; después las demás, por código de carácter.
        /// </summary>
        private static IEnumerable<JsonProperty> Ordenar(IEnumerable<JsonProperty> propiedades)
        {
            var lista = propiedades.ToList();
            var indices = lista.Where(p => EsIndice(p.Name)).OrderBy(p => uint.Parse(p.Name, CultureInfo.InvariantCulture));
            var resto = lista.Where(p => !EsIndice(p.Name)).OrderBy(p => p.Name, System.StringComparer.Ordinal);
            return indices.Concat(resto);
        }

        private static bool EsIndice(string nombre) =>
            nombre.Length > 0 && nombre.All(c => c >= '0' && c <= '9') && (nombre == "0" || nombre[0] != '0') &&
            uint.TryParse(nombre, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n != uint.MaxValue;

        /// <summary>Un texto como lo escribe <c>JSON.stringify</c>.</summary>
        private static void Cadena(StringBuilder texto, string valor)
        {
            texto.Append('"');
            for (var i = 0; i < valor.Length; i++)
            {
                var c = valor[i];
                switch (c)
                {
                    case '"': texto.Append("\\\""); break;
                    case '\\': texto.Append("\\\\"); break;
                    case '\b': texto.Append("\\b"); break;
                    case '\f': texto.Append("\\f"); break;
                    case '\n': texto.Append("\\n"); break;
                    case '\r': texto.Append("\\r"); break;
                    case '\t': texto.Append("\\t"); break;
                    default:
                        var surrogateSuelto = char.IsSurrogate(c) &&
                            !(char.IsHighSurrogate(c) && i + 1 < valor.Length && char.IsLowSurrogate(valor[i + 1])) &&
                            !(char.IsLowSurrogate(c) && i > 0 && char.IsHighSurrogate(valor[i - 1]));
                        if (c < 0x20 || surrogateSuelto) texto.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else texto.Append(c);
                        break;
                }
            }
            texto.Append('"');
        }
    }
}
