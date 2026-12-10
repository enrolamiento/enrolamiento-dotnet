using System.Collections.Generic;
using System.Net.Http;

namespace Enrolamiento
{
    /// <summary>
    /// Opciones de un <see cref="ClienteEnrolamiento"/>. Valen para todos sus pedidos; el cliente las copia al crearse.
    /// </summary>
    public sealed class OpcionesCliente
    {
        /// <summary>Usuario de la API. Si falta, se lee <c>ENROLAMIENTO_USUARIO</c> en el primer pedido.</summary>
        public string? Usuario { get; set; }

        /// <summary>APIKey. Si falta, se lee <c>ENROLAMIENTO_APIKEY</c> en el primer pedido.</summary>
        public string? Apikey { get; set; }

        /// <summary>
        /// Ambiente del SII para las operaciones que lo reciben. El de la llamada gana. Sin ninguno de los dos, esas
        /// operaciones lanzan <see cref="ErrorDeConfiguracion"/> sin llamar a la API.
        /// </summary>
        public Ambiente? Ambiente { get; set; }

        /// <summary>
        /// URL de la API. Por omisión, <c>https://api.enrolamiento.cl</c>; para probar sin cuenta,
        /// <see cref="ClienteEnrolamiento.URL_DEL_SANDBOX"/>. Exige <c>https</c> (<c>http</c> solo hacia
        /// <c>localhost</c>, <c>127.0.0.1</c> o <c>[::1]</c>) y no admite credenciales, query ni fragmento.
        /// </summary>
        public string? UrlBase { get; set; }

        /// <summary>Tiempo de espera de cada intento, en milisegundos (de 1 a 2147483647). Por omisión, 65000.</summary>
        public int? TimeoutMs { get; set; }

        /// <summary>Reintentos automáticos como máximo: de 0 a 10. Por omisión, 2.</summary>
        public int? MaxReintentos { get; set; }

        /// <summary>
        /// Espera más larga que el SDK acepta antes de un reintento, en milisegundos (de 0 a 2147483647). Un error que
        /// pide esperar más no se reintenta: se lanza. Por omisión, 30000.
        /// </summary>
        public int? EsperaMaximaMs { get; set; }

        /// <summary>
        /// Cabeceras que se suman a cada pedido. Las de la llamada ganan. Un valor <c>null</c> no se envía. Un
        /// <c>User-Agent</c> no reemplaza el del SDK: va detrás, separado por un espacio
        /// (<c>enrolamiento-dotnet/&lt;VERSION&gt; mi-erp/2.3</c>).
        /// </summary>
        public IDictionary<string, string>? Cabeceras { get; set; }

        /// <summary>
        /// <see cref="System.Net.Http.HttpClient"/> a usar, por ejemplo el de <c>IHttpClientFactory</c>. El SDK nunca
        /// lo libera y no usa su <c>BaseAddress</c>: la URL de cada pedido es la absoluta de <see cref="UrlBase"/>. Sin
        /// él, el cliente usa uno propio sobre un handler compartido por todos los clientes.
        /// </summary>
        public HttpClient? HttpClient { get; set; }
    }
}
