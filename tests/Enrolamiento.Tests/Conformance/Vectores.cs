using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Enrolamiento.Tests.Conformance
{
    /// <summary>
    /// Lee los vectores de <c>enrolamiento/sdk-conformance</c> desde la carpeta de la variable
    /// <c>ENROLAMIENTO_VECTORES</c> (la carpeta <c>vectors</c> de ese repositorio, en la etiqueta <c>vectors-v1</c>).
    /// Si la variable falta, o el archivo no está, lanza: las pruebas de conformidad fallan, nunca se saltan.
    /// </summary>
    internal static class Vectores
    {
        internal const string Variable = "ENROLAMIENTO_VECTORES";

        /// <summary>
        /// Devuelve la raíz de <c>&lt;ENROLAMIENTO_VECTORES&gt;/&lt;archivo&gt;.json</c> (<c>{ version, casos }</c>).
        /// <paramref name="archivo"/> va sin extensión: <c>"webhooks"</c>, <c>"errores"</c>, etc. El elemento es
        /// independiente del documento (se puede guardar).
        /// </summary>
        internal static JsonElement Cargar(string archivo)
        {
            var carpeta = Environment.GetEnvironmentVariable(Variable);
            if (string.IsNullOrWhiteSpace(carpeta))
            {
                throw new InvalidOperationException(
                    $"Falta la variable {Variable}: defínala con la carpeta vectors de enrolamiento/sdk-conformance " +
                    $"en la etiqueta vectors-v1, por ejemplo `{Variable}=$HOME/projects/dx-wt/sdk-conformance/vectors " +
                    "dotnet test`. Las pruebas de conformidad no se saltan.");
            }
            var ruta = Path.Combine(carpeta, archivo + ".json");
            if (!File.Exists(ruta))
            {
                throw new InvalidOperationException(
                    $"No existe {ruta}: {Variable} tiene que apuntar a la carpeta vectors de enrolamiento/sdk-conformance.");
            }
            using var documento = JsonDocument.Parse(File.ReadAllBytes(ruta));
            return documento.RootElement.Clone();
        }

        /// <summary>Los casos de un archivo (<c>casos[]</c>), cada uno con <c>nombre</c>, <c>entrada</c> y <c>esperado</c>.</summary>
        internal static IEnumerable<JsonElement> Casos(string archivo) =>
            Cargar(archivo).GetProperty("casos").EnumerateArray();

        /// <summary>
        /// Los nombres de los casos, para un <c>[MemberData]</c>: el nombre queda como nombre visible de cada caso. Si
        /// falta la variable, la excepción de <see cref="Cargar"/> hace fallar la teoría.
        /// </summary>
        internal static TheoryData<string> Nombres(string archivo)
        {
            var datos = new TheoryData<string>();
            foreach (var caso in Casos(archivo)) datos.Add(caso.GetProperty("nombre").GetString()!);
            return datos;
        }

        /// <summary>El caso de nombre <paramref name="nombre"/> del archivo.</summary>
        internal static JsonElement Caso(string archivo, string nombre) =>
            Casos(archivo).Single(c => c.GetProperty("nombre").GetString() == nombre);

        /// <summary>
        /// Igualdad semántica de dos valores JSON: los objetos sin importar el orden de las claves, los números por
        /// valor (<c>80</c> igual a <c>80.0</c>); los que no caben en <see cref="decimal"/>, por su texto.
        /// </summary>
        internal static bool IgualJson(JsonElement a, JsonElement b)
        {
            if (a.ValueKind != b.ValueKind) return false;
            switch (a.ValueKind)
            {
                case JsonValueKind.Object:
                    var propiedadesA = a.EnumerateObject().ToList();
                    var propiedadesB = b.EnumerateObject().ToList();
                    if (propiedadesA.Count != propiedadesB.Count) return false;
                    foreach (var propiedad in propiedadesA)
                    {
                        if (!b.TryGetProperty(propiedad.Name, out var otra) || !IgualJson(propiedad.Value, otra)) return false;
                    }
                    return true;
                case JsonValueKind.Array:
                    var elementosA = a.EnumerateArray().ToList();
                    var elementosB = b.EnumerateArray().ToList();
                    return elementosA.Count == elementosB.Count && elementosA.Zip(elementosB, IgualJson).All(x => x);
                case JsonValueKind.Number:
                    // Un número que no cabe en decimal se compara por su texto: pasar por double perdería precisión.
                    return a.TryGetDecimal(out var x1) && b.TryGetDecimal(out var x2)
                        ? x1 == x2
                        : a.GetRawText() == b.GetRawText();
                case JsonValueKind.String:
                    return a.GetString() == b.GetString();
                default:
                    return true;
            }
        }
    }
}
