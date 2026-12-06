using System;
using System.Collections.Generic;
using System.Threading;

namespace Enrolamiento
{
    /// <summary>Raíz de todos los errores que lanza el SDK.</summary>
    public class EnrolamientoError : Exception
    {
        /// <summary>Crea el error con su mensaje y, si la hay, la excepción que lo causó.</summary>
        protected EnrolamientoError(string mensaje, Exception? causa = null)
            : base(mensaje, causa)
        {
        }
    }

    /// <summary>
    /// El SDK no pudo armar el pedido y no llamó a la API: faltan credenciales o un parámetro, falta el ambiente o no
    /// es válido, una clave desconocida o una opción fuera de rango. También si falta el secreto de los webhooks.
    /// </summary>
    public class ErrorDeConfiguracion : EnrolamientoError
    {
        /// <summary>Crea el error con un mensaje que dice qué corregir, sin copiar valores de parámetros.</summary>
        public ErrorDeConfiguracion(string mensaje)
            : base(mensaje)
        {
        }
    }

    /// <summary>
    /// No llegó respuesta de la API: falló la red, venció el tiempo de espera del SDK (<see cref="TiempoAgotado"/>
    /// verdadero) o se canceló el pedido (<see cref="TiempoAgotado"/> falso). También al llamar a un cliente ya
    /// liberado (<see cref="ClienteEnrolamiento.Dispose"/>), sin enviar nada.
    /// </summary>
    public class ErrorDeConexion : EnrolamientoError
    {
        /// <summary>Crea el error de la operación <paramref name="operacion"/>, con la excepción que lo causó.</summary>
        public ErrorDeConexion(string? operacion, bool tiempoAgotado, Exception? causa = null)
            : this(operacion, tiempoAgotado ? MotivoDeConexion.TiempoAgotado : MotivoDeConexion.Red, causa)
        {
        }

        /// <summary>Crea el error con el motivo exacto: el SDK distingue la cancelación y el cliente liberado.</summary>
        internal ErrorDeConexion(string? operacion, MotivoDeConexion motivo, Exception? causa)
            : this(operacion, motivo, causa, enviado: true)
        {
        }

        private ErrorDeConexion(string? operacion, MotivoDeConexion motivo, Exception? causa, bool enviado)
            : base(Mensaje(operacion, motivo, enviado), causa)
        {
            Operacion = operacion;
            Motivo = motivo;
            TiempoAgotado = motivo == MotivoDeConexion.TiempoAgotado;
        }

        /// <summary><c>operationId</c> de la operación que se llamó.</summary>
        public string? Operacion { get; }

        /// <summary>
        /// <see langword="true"/> si el SDK abandonó el pedido al vencer su tiempo de espera; el pedido puede seguir en
        /// curso en la API.
        /// </summary>
        public bool TiempoAgotado { get; }

        /// <summary>Por qué no llegó respuesta. Lo cancelado y lo liberado nunca se reintentan.</summary>
        internal MotivoDeConexion Motivo { get; }

        /// <summary>
        /// Se llamó a un cliente ya liberado: no se envió nada. Es un <see cref="ErrorDeConexion"/> con motivo
        /// <see cref="MotivoDeConexion.Liberado"/>, no un <see cref="ObjectDisposedException"/>, porque todo lo que lanza
        /// el SDK hereda de <see cref="EnrolamientoError"/> (decisión 5).
        /// </summary>
        internal static ErrorDeConexion ClienteYaLiberado(string operacion) =>
            new ErrorDeConexion(operacion, MotivoDeConexion.Liberado, null, enviado: false);

        /// <summary>
        /// El <see cref="CancellationToken"/> de la llamada ya estaba cancelado antes del primer intento: no se envió
        /// nada. Es un <see cref="ErrorDeConexion"/> con motivo <see cref="MotivoDeConexion.Cancelado"/>, como la
        /// cancelación en curso, pero su mensaje no dice que la API pudo recibirlo.
        /// </summary>
        internal static ErrorDeConexion CanceladoAntesDeEnviar(string operacion, CancellationToken ct) =>
            new ErrorDeConexion(operacion, MotivoDeConexion.Cancelado, new OperationCanceledException(ct), enviado: false);

        private static string Mensaje(string? operacion, MotivoDeConexion motivo, bool enviado)
        {
            var detalle = motivo switch
            {
                MotivoDeConexion.Liberado when !enviado =>
                    "el cliente ya estaba liberado (Dispose) y no se envió el pedido. Cree otro cliente.",
                MotivoDeConexion.Cancelado when !enviado =>
                    "se canceló la llamada con el CancellationToken antes de enviar el pedido: no se envió nada.",
                MotivoDeConexion.TiempoAgotado =>
                    "se agotó el tiempo de espera sin respuesta de la API. La API pudo recibirlo: consulte su estado " +
                    "antes de repetirlo.",
                MotivoDeConexion.Cancelado =>
                    "se canceló el pedido con el CancellationToken de la llamada y no se reintentó. La API pudo " +
                    "recibirlo: consulte su estado antes de repetirlo.",
                MotivoDeConexion.Liberado =>
                    "el cliente se liberó (Dispose) con el pedido en curso. La API pudo recibirlo: consulte su estado " +
                    "antes de repetirlo con otro cliente.",
                // La conexión pudo cortarse después de enviar el pedido: tampoco se sabe si la API lo recibió.
                _ => "falló la conexión con la API y no llegó respuesta. La API pudo recibirlo: consulte su estado " +
                     "antes de repetirlo.",
            };
            return operacion is null ? char.ToUpperInvariant(detalle[0]) + detalle.Substring(1) : operacion + ": " + detalle;
        }
    }

    /// <summary>Por qué un <see cref="ErrorDeConexion"/> no trae respuesta.</summary>
    internal enum MotivoDeConexion
    {
        /// <summary>Falló la red o el transporte.</summary>
        Red,

        /// <summary>Venció el tiempo de espera del SDK o el <c>Timeout</c> del <c>HttpClient</c> inyectado.</summary>
        TiempoAgotado,

        /// <summary>Lo canceló quien llama, con su <c>CancellationToken</c>.</summary>
        Cancelado,

        /// <summary>
        /// Se liberó el cliente (con su <c>HttpClient</c> propio) con el pedido en curso, o se llamó a un cliente ya
        /// liberado, sin enviar nada.
        /// </summary>
        Liberado,
    }

    /// <summary>
    /// Un webhook no pasó la verificación: falta una cabecera, la firma no corresponde, la fecha está fuera de la
    /// tolerancia o el cuerpo no es un evento. Responda con un 4xx y no procese la entrega.
    /// </summary>
    public class ErrorDeFirma : EnrolamientoError
    {
        /// <summary>Crea el error con el motivo del rechazo.</summary>
        public ErrorDeFirma(string mensaje)
            : base(mensaje)
        {
        }
    }

    /// <summary>
    /// La API respondió con un status que no es 2xx, o con un 2xx cuyo cuerpo el SDK no puede leer (no es JSON, o no
    /// tiene la forma de la respuesta): entonces es esta clase, sin subclase, y la operación pudo realizarse. Las
    /// subclases dicen de qué familia es un error.
    /// </summary>
    public class ErrorDeApi : EnrolamientoError
    {
        private const string GuiaDeErrores = "https://developers.enrolamiento.cl/docs/errores-y-reintentos/";

        /// <summary>Crea el error con lo que se leyó de la respuesta.</summary>
        /// <param name="operacion"><c>operationId</c> de la operación que se llamó.</param>
        /// <param name="status">Status HTTP de la respuesta.</param>
        /// <param name="codigo">Código del error, o <see langword="null"/> si no trae.</param>
        /// <param name="subcodigo">Subcódigo del error, o <see langword="null"/> si no trae.</param>
        /// <param name="mensaje">
        /// Mensaje para una persona; si viene vacío o con solo blanco, se usa uno por omisión. Blanco es el espacio,
        /// <c>\t</c>, <c>\n</c>, <c>\r</c>, <c>\v</c>, <c>\f</c>, NUL, el espacio duro (U+00A0) y el BOM (U+FEFF); los
        /// demás espacios de Unicode, como U+2003, no cuentan como blanco.
        /// </param>
        /// <param name="reintentable">Valor de <c>X-Reintentable</c> (<c>si</c>, <c>no</c> o <c>desconocido</c>), o
        /// <see langword="null"/>.</param>
        /// <param name="cabeceras">Cabeceras de la respuesta.</param>
        /// <param name="cuerpo">Cuerpo de la respuesta, completo, como texto.</param>
        public ErrorDeApi(
            string operacion,
            int status,
            string? codigo,
            string? subcodigo,
            string mensaje,
            string? reintentable,
            IReadOnlyDictionary<string, string> cabeceras,
            string cuerpo)
            : base(MensajeDeLaExcepcion(operacion, status, codigo, subcodigo, MensajeNoVacio(mensaje)))
        {
            Operacion = operacion;
            Status = status;
            Codigo = codigo;
            Subcodigo = subcodigo;
            Mensaje = MensajeNoVacio(mensaje);
            Reintentable = reintentable;
            Cabeceras = cabeceras;
            Cuerpo = cuerpo;
            UrlDeAyuda = codigo is null ? GuiaDeErrores : GuiaDeErrores + "#error-" + Uri.EscapeDataString(codigo);
        }

        /// <summary>Status HTTP de la respuesta.</summary>
        public int Status { get; }

        /// <summary>
        /// Código del error (<c>X-Codigo-Error</c> o lo que abre el cuerpo <c>CODIGO:…</c>); <see langword="null"/> si
        /// no trae.
        /// </summary>
        public string? Codigo { get; }

        /// <summary>Segundo segmento de <c>CODIGO:SUBCODIGO:mensaje</c>; <see langword="null"/> si no lo hay.</summary>
        public string? Subcodigo { get; }

        /// <summary>Mensaje para mostrar a una persona; nunca vacío. No decida por él: decida por <see cref="Codigo"/>.</summary>
        public string Mensaje { get; }

        /// <summary>
        /// Cabecera <c>X-Reintentable</c> en minúsculas: <c>si</c>, <c>no</c> o <c>desconocido</c>;
        /// <see langword="null"/> si no vino o trae otro valor. Es la clasificación del catálogo, no la decisión de la
        /// operación.
        /// </summary>
        public string? Reintentable { get; }

        /// <summary><c>operationId</c> de la operación que se llamó.</summary>
        public string Operacion { get; }

        /// <summary>
        /// Dónde leer qué hacer con este error: la entrada de <see cref="Codigo"/> en la guía «Errores y reintentos», o
        /// la guía misma si el error no trae código.
        /// </summary>
        public string UrlDeAyuda { get; }

        /// <summary>Cabeceras de la respuesta.</summary>
        public IReadOnlyDictionary<string, string> Cabeceras { get; }

        /// <summary>Cuerpo de la respuesta, completo, como texto.</summary>
        public string Cuerpo { get; }

        /// <summary>
        /// <paramref name="mensaje"/>, o el texto por omisión si está vacío o tiene solo el blanco de la clasificación
        /// (<see cref="ClasificadorDeErrores.EsBlanco"/>: ASCII, NUL, U+00A0 y el BOM; no U+2003).
        /// </summary>
        private static string MensajeNoVacio(string mensaje) =>
            mensaje is null || ClasificadorDeErrores.Recortar(mensaje).Length == 0
                ? "La API respondió con un error sin mensaje."
                : mensaje;

        private static string MensajeDeLaExcepcion(
            string operacion, int status, string? codigo, string? subcodigo, string mensaje)
        {
            var conCodigo = codigo is null ? "" : " " + codigo + (subcodigo is null ? "" : ":" + subcodigo);
            return operacion + " (HTTP " + status + ")" + conCodigo + ": " + mensaje;
        }
    }

    /// <summary>Un rechazo de negocio, con código o sin él; también toda respuesta que no calza en las otras familias.</summary>
    public class ErrorDeNegocio : ErrorDeApi
    {
        /// <inheritdoc cref="ErrorDeApi(string, int, string, string, string, string, IReadOnlyDictionary{string, string}, string)"/>
        public ErrorDeNegocio(
            string operacion,
            int status,
            string? codigo,
            string? subcodigo,
            string mensaje,
            string? reintentable,
            IReadOnlyDictionary<string, string> cabeceras,
            string cuerpo)
            : base(operacion, status, codigo, subcodigo, mensaje, reintentable, cabeceras, cuerpo)
        {
        }
    }

    /// <summary>HTTP 401: la API rechazó las credenciales o no las recibió.</summary>
    public class ErrorDeAutenticacion : ErrorDeApi
    {
        /// <inheritdoc cref="ErrorDeApi(string, int, string, string, string, string, IReadOnlyDictionary{string, string}, string)"/>
        public ErrorDeAutenticacion(
            string operacion,
            int status,
            string? codigo,
            string? subcodigo,
            string mensaje,
            string? reintentable,
            IReadOnlyDictionary<string, string> cabeceras,
            string cuerpo)
            : base(operacion, status, codigo, subcodigo, mensaje, reintentable, cabeceras, cuerpo)
        {
        }
    }

    /// <summary>HTTP 409 sin <c>X-Codigo-Error</c>: se excedió el límite de pedidos. El pedido no se ejecutó.</summary>
    public class ErrorDeLimite : ErrorDeApi
    {
        /// <inheritdoc cref="ErrorDeApi(string, int, string, string, string, string, IReadOnlyDictionary{string, string}, string)"/>
        public ErrorDeLimite(
            string operacion,
            int status,
            string? codigo,
            string? subcodigo,
            string mensaje,
            string? reintentable,
            IReadOnlyDictionary<string, string> cabeceras,
            string cuerpo)
            : base(operacion, status, codigo, subcodigo, mensaje, reintentable, cabeceras, cuerpo)
        {
        }

        /// <summary>Espera antes de reintentar, en milisegundos: 60000.</summary>
        public int ReintentarEnMs => 60000;
    }

    /// <summary>
    /// HTTP 504 sin <c>X-Codigo-Error</c>: la capa de entrada cortó el pedido a los 60 segundos. El pedido puede seguir
    /// en curso.
    /// </summary>
    public class ErrorDeTiempoAgotado : ErrorDeApi
    {
        /// <inheritdoc cref="ErrorDeApi(string, int, string, string, string, string, IReadOnlyDictionary{string, string}, string)"/>
        public ErrorDeTiempoAgotado(
            string operacion,
            int status,
            string? codigo,
            string? subcodigo,
            string mensaje,
            string? reintentable,
            IReadOnlyDictionary<string, string> cabeceras,
            string cuerpo)
            : base(operacion, status, codigo, subcodigo, mensaje, reintentable, cabeceras, cuerpo)
        {
        }
    }

    /// <summary>
    /// Error de la plataforma web (cuerpo JSON con <c>Message</c> de texto): ruta, verbo o parámetro inválido, o una
    /// excepción no controlada.
    /// </summary>
    public class ErrorDeFramework : ErrorDeApi
    {
        /// <inheritdoc cref="ErrorDeApi(string, int, string, string, string, string, IReadOnlyDictionary{string, string}, string)"/>
        public ErrorDeFramework(
            string operacion,
            int status,
            string? codigo,
            string? subcodigo,
            string mensaje,
            string? reintentable,
            IReadOnlyDictionary<string, string> cabeceras,
            string cuerpo)
            : base(operacion, status, codigo, subcodigo, mensaje, reintentable, cabeceras, cuerpo)
        {
        }
    }
}
