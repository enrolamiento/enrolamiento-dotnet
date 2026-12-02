namespace Enrolamiento
{
    /// <summary>Cliente de la API de Enrolamiento.</summary>
    public sealed partial class ClienteEnrolamiento
    {
        /// <summary>Versión de este paquete.</summary>
        public const string VERSION = "0.1.0";

        /// <summary>
        /// URL del sandbox, para pasar como <c>UrlBase</c> y probar el SDK sin cuenta. Responde los ejemplos del
        /// contrato, sin estado, y acepta cualquier credencial Basic bien formada; nunca devuelve datos reales.
        /// </summary>
        public const string URL_DEL_SANDBOX = "https://sandbox.enrolamiento.cl";
    }
}
