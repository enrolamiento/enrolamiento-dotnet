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
}
