using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Enrolamiento.Tests.Fakes;
using Xunit;

namespace Enrolamiento.Tests.Conformance
{
    /// <summary>
    /// Lee los vectores de <c>enrolamiento/sdk-conformance</c> desde la carpeta de la variable
    /// <c>ENROLAMIENTO_VECTORES</c> (la carpeta <c>vectors</c> de ese repositorio, en la rama <c>vectors-v4</c>, hasta que exista su etiqueta).
    /// Si la variable falta, o el archivo no está, lanza: las pruebas de conformidad fallan, nunca se saltan. Cada
    /// archivo pasa por <see cref="FormatoDeVectores"/>, que rechaza una versión o una clave que no conoce.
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
                    $"en la rama vectors-v4, por ejemplo `{Variable}=$HOME/projects/dx-wt/sdk-conformance/vectors " +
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
            FormatoDeVectores.CasosDe(archivo, Cargar(archivo));

        /// <summary>Los casos de <c>utf8-corpus.json</c>, cada uno con <c>id</c>, <c>tipo</c>, <c>bytesBase64</c> y <c>esperado</c>.</summary>
        internal static IReadOnlyList<JsonElement> CasosDelCorpus() =>
            FormatoDeVectores.CasosDelCorpus(Cargar("utf8-corpus"));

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

        /// <summary><c>entrada.params</c> como la entrada por diccionario del cliente: cada valor es su <see cref="JsonElement"/>.</summary>
        internal static Dictionary<string, object?> Parametros(JsonElement entrada)
        {
            var parametros = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var propiedad in entrada.GetProperty("params").EnumerateObject()) parametros[propiedad.Name] = propiedad.Value;
            return parametros;
        }

        /// <summary>
        /// Una respuesta de los vectores para el <see cref="TransporteFalso"/>: <c>{ "red": true }</c> es una falla de red;
        /// las demás traen <c>status</c>, <c>cabeceras</c> (si vienen) y el cuerpo: <c>cuerpo</c>, un texto que se envía
        /// en UTF-8, o <c>cuerpoBase64</c>, los bytes exactos (formato 2). <see cref="FormatoDeVectores"/> ya comprobó
        /// que viene uno solo.
        /// </summary>
        internal static TransporteFalso.Respuesta Respuesta(JsonElement respuesta)
        {
            if (respuesta.TryGetProperty("red", out var red) && red.GetBoolean()) return TransporteFalso.Respuesta.FallaDeRed();
            var cabeceras = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (respuesta.TryGetProperty("cabeceras", out var conCabeceras))
            {
                foreach (var cabecera in conCabeceras.EnumerateObject()) cabeceras[cabecera.Name] = cabecera.Value.GetString()!;
            }
            var status = respuesta.GetProperty("status").GetInt32();
            if (respuesta.TryGetProperty("cuerpoBase64", out var base64))
            {
                return TransporteFalso.Respuesta.ConBytes(status, FormatoDeVectores.BytesDeBase64("cuerpoBase64", base64), cabeceras);
            }
            var cuerpo = respuesta.TryGetProperty("cuerpo", out var texto) ? texto.GetString()! : "";
            return TransporteFalso.Respuesta.Con(status, cuerpo, cabeceras);
        }

        /// <summary>Los nombres de la clase de <paramref name="error"/> y de sus bases, de la propia a <c>EnrolamientoError</c>.</summary>
        internal static IReadOnlyList<string> Jerarquia(Exception error)
        {
            var nombres = new List<string>();
            for (var tipo = error.GetType(); tipo != typeof(Exception) && tipo != null; tipo = tipo.BaseType) nombres.Add(tipo.Name);
            return nombres;
        }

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
