using System.Collections.Generic;

namespace Enrolamiento.Generator
{
    /// <summary>
    /// Un ajuste a mano sobre lo que el generador deduce del contrato, por <c>operationId</c>. Los mismos que
    /// <c>scripts/overrides.mjs</c> del SDK de Node. El generador falla si un override nombra una operación que no
    /// está en el contrato o un parámetro de query que la operación no tiene.
    /// </summary>
    /// <param name="QueryFija">Parámetros de query que el SDK envía siempre, con ese valor.</param>
    /// <param name="QuitarDeQuery">Parámetros de query que el método no ofrece al llamador.</param>
    /// <param name="Motivo">Por qué existe el override.</param>
    internal sealed record Override(
        IReadOnlyDictionary<string, string> QueryFija,
        IReadOnlyList<string> QuitarDeQuery,
        string Motivo);

    internal static class Overrides
    {
        internal static readonly IReadOnlyDictionary<string, Override> PorOperacion = new Dictionary<string, Override>
        {
            ["respaldos_v1_descargar"] = new Override(
                new Dictionary<string, string> { ["formato"] = "json" },
                new[] { "formato" },
                "Sin formato=json la API responde 302 con la URL firmada en Location, y seguir esa redirección con " +
                "Authorization hace que el almacenamiento rechace con 400. Con formato=json la URL viene en el cuerpo " +
                "(200, con vence), que es lo que el SDK devuelve."),
        };
    }

    /// <summary>
    /// El texto del SDK para las propiedades que el contrato no describe, ni por sí mismas ni por el esquema al que
    /// apuntan con <c>$ref</c>; por <c>Esquema.Propiedad</c>. Es Markdown, como el del contrato. El generador falla si
    /// una entrada nombra una propiedad que no existe o que ya tiene descripción: entonces manda la del contrato.
    /// </summary>
    internal static class DescripcionesDelSdk
    {
        /// <summary>Lo que significan los campos de <c>HttpError</c> de ASP.NET Web API, que es lo que llega como <c>ErrorFramework</c>.</summary>
        internal static readonly IReadOnlyDictionary<string, string> PorPropiedad = new Dictionary<string, string>
        {
            ["ErrorFramework.ExceptionMessage"] = "El mensaje de la excepción no controlada, si la API incluye el detalle del error.",
            ["ErrorFramework.ExceptionType"] = "El tipo .NET de esa excepción, si la API incluye el detalle del error.",
            ["ErrorFramework.Message"] = "El mensaje del error. Viene siempre.",
            ["ErrorFramework.MessageDetail"] = "Más detalle del error, cuando el framework lo agrega.",
            ["ErrorFramework.StackTrace"] = "La pila de esa excepción, si la API incluye el detalle del error.",
        };
    }
}
