using System.Collections.Generic;

namespace Enrolamiento
{
    /// <summary>Dónde recibe una operación el <c>ambiente</c>.</summary>
    internal enum UbicacionAmbiente
    {
        /// <summary>La operación no recibe <c>ambiente</c>: el del cliente se ignora y el de la llamada se rechaza.</summary>
        Ninguna,

        /// <summary>En la query: <c>?ambiente=0</c>.</summary>
        Query,

        /// <summary>Como segmento de la ruta (<c>{ambiente}</c>).</summary>
        Ruta,
    }

    /// <summary>
    /// Lo que el SDK necesita saber de una operación del contrato para armar su pedido. Sale de <c>tools/Generator</c>
    /// (<c>Generated/Catalogo.g.cs</c>).
    /// </summary>
    /// <param name="Id"><c>operationId</c> del contrato.</param>
    /// <param name="MetodoHttp"><c>GET</c>, <c>POST</c>, <c>PUT</c> o <c>DELETE</c>.</param>
    /// <param name="Ruta">Plantilla de la ruta, p. ej. <c>/v1/caf/{rut}/descargar/{tipoDocumento}/{cantidad}</c>.</param>
    /// <param name="ParametrosRuta">Los parámetros de ruta, en el orden de la plantilla.</param>
    /// <param name="ParametrosQuery">Los parámetros de query que recibe el método, ordenados.</param>
    /// <param name="Cabeceras">
    /// Los parámetros que van como cabecera HTTP: nombre del parámetro (la cabecera sin <c>X-</c>, en camelCase, como
    /// en Node) → cabecera, p. ej. <c>consultarSii</c> → <c>X-Consultar-Sii</c>.
    /// </param>
    /// <param name="CamposCuerpo">
    /// Las propiedades del cuerpo JSON según su esquema, ordenadas; vacía si la operación no lleva cuerpo. Si no está
    /// vacía, el pedido lleva siempre un cuerpo JSON (<c>{}</c> si ninguna viene).
    /// </param>
    /// <param name="Requeridos">
    /// Los parámetros que el método exige: los de ruta, los de query y de cabecera con <c>required: true</c> y, si el
    /// cuerpo es obligatorio, sus propiedades obligatorias. Nunca <c>ambiente</c>, que puede venir del cliente.
    /// </param>
    /// <param name="Ambiente">Dónde recibe la operación el <c>ambiente</c>; si lo recibe, es obligatorio.</param>
    /// <param name="Idempotente"><see langword="true"/> solo si el contrato dice <c>x-idempotente: true</c>.</param>
    /// <param name="Automatico">Códigos de <c>x-reintentable.automatico</c>.</param>
    /// <param name="Manual">Códigos de <c>x-reintentable.manual</c>.</param>
    /// <param name="Nunca">Códigos de <c>x-reintentable.nunca</c>.</param>
    /// <param name="Grupo"><c>x-sdk-group</c> partido en sus puntos, como en el contrato: <c>["certificaciones", "v1"]</c>.</param>
    /// <param name="Nombre"><c>x-sdk-name</c> en camelCase, sin puntos ni guiones bajos, como en Node: <c>anulacionMasivaAnular</c>.</param>
    /// <param name="QueryFija">
    /// Parámetros de query que el SDK envía siempre con ese valor y que el método no recibe (los overrides del
    /// generador), p. ej. <c>formato=json</c> en <c>respaldos_v1_descargar</c>.
    /// </param>
    internal sealed record Operacion(
        string Id,
        string MetodoHttp,
        string Ruta,
        IReadOnlyList<string> ParametrosRuta,
        IReadOnlyList<string> ParametrosQuery,
        IReadOnlyDictionary<string, string> Cabeceras,
        IReadOnlyList<string> CamposCuerpo,
        IReadOnlyList<string> Requeridos,
        UbicacionAmbiente Ambiente,
        bool Idempotente,
        IReadOnlyList<string> Automatico,
        IReadOnlyList<string> Manual,
        IReadOnlyList<string> Nunca,
        IReadOnlyList<string> Grupo,
        string Nombre,
        IReadOnlyDictionary<string, string> QueryFija);
}
