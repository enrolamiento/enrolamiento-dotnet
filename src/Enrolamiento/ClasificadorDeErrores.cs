using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Enrolamiento
{
    /// <summary>
    /// Clasifica una respuesta de error de la API en su familia, en el orden de la decisión 5 de la guía de los SDK
    /// (la sección «Cómo leer un error» de la guía «Errores y reintentos»).
    /// </summary>
    internal static class ClasificadorDeErrores
    {
        private static readonly Regex ConCodigo = new Regex(@"^([A-Z][A-Z0-9_]*):(.*)\z", RegexOptions.Singleline);

        /// <summary>
        /// Clasifica la respuesta: 409 sin código, 401, 504 sin código, código en cabecera, JSON con <c>Message</c>,
        /// <c>CODIGO:</c> al comienzo del cuerpo, y el resto como <see cref="ErrorDeNegocio"/> sin código. Nunca lanza.
        /// </summary>
        internal static ErrorDeApi Clasificar(
            string operacion, int status, IReadOnlyDictionary<string, string> cabeceras, string cuerpo)
        {
            var codigoEnCabecera = LeerCabecera(cabeceras, "X-Codigo-Error")?.Trim();
            if (codigoEnCabecera == "") codigoEnCabecera = null;
            var texto = cuerpo.Trim();

            if (status == 409 && codigoEnCabecera is null)
            {
                var mensaje = texto == "" ? "Se excedió el número de pedidos permitido." : texto;
                return new ErrorDeLimite(operacion, status, null, null, mensaje, null, cabeceras, cuerpo);
            }
            if (status == 401)
            {
                var mensaje = MensajeDeFramework(cuerpo) ?? texto;
                if (string.IsNullOrWhiteSpace(mensaje)) mensaje = "La API rechazó las credenciales.";
                return new ErrorDeAutenticacion(operacion, status, null, null, mensaje, null, cabeceras, cuerpo);
            }
            if (status == 504 && codigoEnCabecera is null)
            {
                const string mensaje =
                    "La capa de entrada cortó el pedido a los 60 segundos; el pedido puede seguir en curso.";
                return new ErrorDeTiempoAgotado(operacion, status, null, null, mensaje, null, cabeceras, cuerpo);
            }
            if (codigoEnCabecera is not null)
            {
                var reintentable = LeerReintentable(LeerCabecera(cabeceras, "X-Reintentable"));
                string? subcodigo = null;
                var mensaje = cuerpo;
                if (cuerpo.StartsWith(codigoEnCabecera + ":", StringComparison.Ordinal))
                {
                    (subcodigo, mensaje) = SepararSubcodigo(cuerpo.Substring(codigoEnCabecera.Length + 1));
                }
                return new ErrorDeNegocio(
                    operacion, status, codigoEnCabecera, subcodigo, mensaje, reintentable, cabeceras, cuerpo);
            }
            var mensajeDeFramework = MensajeDeFramework(cuerpo);
            if (mensajeDeFramework is not null)
            {
                return new ErrorDeFramework(operacion, status, null, null, mensajeDeFramework, null, cabeceras, cuerpo);
            }
            var conCodigo = ConCodigo.Match(cuerpo);
            if (conCodigo.Success)
            {
                var (subcodigo, mensaje) = SepararSubcodigo(conCodigo.Groups[2].Value);
                return new ErrorDeNegocio(
                    operacion, status, conCodigo.Groups[1].Value, subcodigo, mensaje, null, cabeceras, cuerpo);
            }
            return new ErrorDeNegocio(operacion, status, null, null, cuerpo, null, cabeceras, cuerpo);
        }

        /// <summary><c>SUBCODIGO:mensaje</c> da los dos; cualquier otro texto es mensaje sin subcódigo.</summary>
        private static (string? Subcodigo, string Mensaje) SepararSubcodigo(string resto)
        {
            var conSubcodigo = ConCodigo.Match(resto);
            return conSubcodigo.Success
                ? (conSubcodigo.Groups[1].Value, conSubcodigo.Groups[2].Value)
                : (null, resto);
        }

        /// <summary>
        /// El <c>Message</c> de un cuerpo JSON del framework, o <see langword="null"/> si el cuerpo no es un objeto JSON
        /// con <c>Message</c> de texto.
        /// </summary>
        private static string? MensajeDeFramework(string cuerpo)
        {
            if (!cuerpo.TrimStart().StartsWith("{", StringComparison.Ordinal)) return null;
            JsonDocument documento;
            try
            {
                // Encoding.UTF8 reemplaza un surrogate suelto por U+FFFD; JsonDocument.Parse(string) lanzaría.
                documento = JsonDocument.Parse(Encoding.UTF8.GetBytes(cuerpo));
            }
            catch (JsonException)
            {
                // No era JSON: se sigue como texto plano.
                return null;
            }
            using (documento)
            {
                if (documento.RootElement.ValueKind != JsonValueKind.Object
                    || !documento.RootElement.TryGetProperty("Message", out var message)
                    || message.ValueKind != JsonValueKind.String)
                {
                    return null;
                }
                try
                {
                    return message.GetString();
                }
                catch (InvalidOperationException)
                {
                    // Un surrogate escapado suelto (\ud800) es JSON válido que GetString() no decodifica: se deja el
                    // texto tal como vino, sin las comillas.
                    var crudo = message.GetRawText();
                    return crudo.Substring(1, crudo.Length - 2);
                }
            }
        }

        private static string? LeerReintentable(string? valor)
        {
            var normalizado = valor?.Trim().ToLowerInvariant();
            return normalizado is "si" or "no" or "desconocido" ? normalizado : null;
        }

        /// <summary>La cabecera <paramref name="nombre"/>, sin importar mayúsculas, o <see langword="null"/>.</summary>
        private static string? LeerCabecera(IReadOnlyDictionary<string, string> cabeceras, string nombre)
        {
            if (cabeceras.TryGetValue(nombre, out var valor)) return valor;
            foreach (var cabecera in cabeceras)
            {
                if (string.Equals(cabecera.Key, nombre, StringComparison.OrdinalIgnoreCase)) return cabecera.Value;
            }
            return null;
        }
    }
}
