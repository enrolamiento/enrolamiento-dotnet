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
    }
}
