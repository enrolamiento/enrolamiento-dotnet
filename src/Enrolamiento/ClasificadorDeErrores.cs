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
        /// Marcado HTML o XML, copiado de <c>MARCADO</c> en enrolamiento-php (<c>ClasificadorDeErrores.php</c>) y de
        /// <c>MARCADO</c> en Node 0.7.0: al comienzo, tras blanco opcional (el de <see cref="EsBlanco"/>),
        /// <c>&lt;!doctype</c>, <c>&lt;?xml</c> o la etiqueta <c>html</c>, <c>head</c> o <c>body</c>; o la etiqueta
        /// <c>html</c> o <c>body</c> en cualquier parte. La etiqueta termina en un espacio ASCII (el <c>\s</c> de PCRE
        /// sin <c>u</c>: espacio, <c>\t</c>, <c>\n</c>, <c>\v</c>, <c>\f</c>, <c>\r</c>), <c>&gt;</c>, <c>/</c> o el fin
        /// del texto (<c>\z</c>: el <c>$</c> de .NET también calza antes de un <c>\n</c> final).
        /// <para>
        /// Sin <c>\s</c> ni <see cref="RegexOptions.IgnoreCase"/>: en .NET los dos abarcan Unicode (U+2003 es
        /// <c>\s</c>, y con <c>IgnoreCase</c> el signo kelvin U+212A iguala «k»). Cada letra va en una clase explícita
        /// con su mayúscula y su minúscula ASCII, así que solo esas letras calzan, con cualquier cultura.
        /// </para>
        /// </summary>
        private static readonly Regex Marcado = new Regex(
            @"^(?>[ \t\n\r\x00\x0B\x0C\u00A0\uFEFF]*)<(?:![Dd][Oo][Cc][Tt][Yy][Pp][Ee]|\?[Xx][Mm][Ll]" +
            @"|(?:[Hh][Tt][Mm][Ll]|[Hh][Ee][Aa][Dd]|[Bb][Oo][Dd][Yy])(?=[ \t\n\x0B\x0C\r>/]|\z))" +
            @"|<(?:[Hh][Tt][Mm][Ll]|[Bb][Oo][Dd][Yy])(?=[ \t\n\x0B\x0C\r>/]|\z)",
            RegexOptions.CultureInvariant);

        private const string MensajeSinTexto = "La API respondió con un error sin mensaje.";

        /// <summary>Para un HTML que la API sí escribió: con código, o en el <c>Message</c> del framework.</summary>
        private const string MensajeHtml =
            "El mensaje del error viene en HTML y no se muestra aquí; la respuesta completa está en el error.";

        /// <summary>Para un HTML sin código: la página no la escribió la API.</summary>
        private const string MensajeHtmlDeIntermediario =
            "La API respondió con una página HTML y no con un error de la API; puede venir de un intermediario, como " +
            "un firewall o un proxy.";

        /// <summary>
        /// Clasifica la respuesta: 409 sin código, 401, 504 sin código, código en cabecera, JSON con <c>Message</c>,
        /// <c>CODIGO:</c> al comienzo del cuerpo, y el resto como <see cref="ErrorDeNegocio"/> sin código. Nunca lanza.
        /// <para>
        /// Un mensaje en HTML (la página de un WAF o de un proxy) nunca queda como <c>Mensaje</c>: se usa un texto fijo
        /// (sdk-conformance, GUIDELINES §5 «HTML»). El cuerpo completo sigue en <c>Cuerpo</c>.
        /// </para>
        /// </summary>
        internal static ErrorDeApi Clasificar(
            string operacion, int status, IReadOnlyDictionary<string, string> cabeceras, string cuerpo)
        {
            string? codigoEnCabecera = Recortar(LeerCabecera(cabeceras, "X-Codigo-Error") ?? "");
            if (codigoEnCabecera == "") codigoEnCabecera = null;
            var texto = Recortar(cuerpo);

            if (status == 409 && codigoEnCabecera is null)
            {
                const string porOmision = "Se excedió el número de pedidos permitido.";
                var mensaje = Legible(texto, porOmision, porOmision);
                return new ErrorDeLimite(operacion, status, null, null, mensaje, null, cabeceras, cuerpo);
            }
            if (status == 401)
            {
                const string porOmision = "La API rechazó las credenciales.";
                var mensaje = Legible(MensajeDeFramework(cuerpo) ?? texto, porOmision, porOmision);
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
                    operacion, status, codigoEnCabecera, subcodigo, Legible(mensaje, MensajeSinTexto, MensajeHtml),
                    reintentable, cabeceras, cuerpo);
            }
            var mensajeDeFramework = MensajeDeFramework(cuerpo);
            if (mensajeDeFramework is not null)
            {
                return new ErrorDeFramework(
                    operacion, status, null, null, Legible(mensajeDeFramework, MensajeSinTexto, MensajeHtml), null,
                    cabeceras, cuerpo);
            }
            var conCodigo = ConCodigo.Match(cuerpo);
            if (conCodigo.Success)
            {
                var (subcodigo, mensaje) = SepararSubcodigo(conCodigo.Groups[2].Value);
                return new ErrorDeNegocio(
                    operacion, status, conCodigo.Groups[1].Value, subcodigo, Legible(mensaje, MensajeSinTexto, MensajeHtml),
                    null, cabeceras, cuerpo);
            }
            return new ErrorDeNegocio(
                operacion, status, null, null, Legible(cuerpo, MensajeSinTexto, MensajeHtmlDeIntermediario), null,
                cabeceras, cuerpo);
        }

        /// <summary>
        /// <see langword="true"/> si <paramref name="texto"/> es HTML o XML según sdk-conformance, GUIDELINES §5
        /// «HTML»: empieza, tras blanco, con <c>&lt;!doctype</c>, <c>&lt;?xml</c> o la etiqueta <c>html</c>,
        /// <c>head</c> o <c>body</c>, o tiene la etiqueta <c>html</c> o <c>body</c> en cualquier parte.
        /// </summary>
        internal static bool EsMarcado(string texto) => Marcado.IsMatch(texto);

        /// <summary>
        /// El blanco de la clasificación (GUIDELINES §5 «HTML»): espacio, <c>\t</c>, <c>\n</c>, <c>\r</c>,
        /// <c>\v</c>, <c>\f</c>, NUL, U+00A0 y el BOM (U+FEFF), y ningún otro. No es el de
        /// <see cref="string.Trim()"/> ni el de <see cref="string.IsNullOrWhiteSpace"/>, que abarcan Unicode (U+2003, por
        /// ejemplo) y no incluyen NUL ni el BOM.
        /// </summary>
        internal static bool EsBlanco(char caracter) => caracter switch
        {
            ' ' or '\t' or '\n' or '\r' or '\v' or '\f' or '\0' or '\u00A0' or '\uFEFF' => true,
            _ => false,
        };

        /// <summary><paramref name="texto"/> sin el blanco de <see cref="EsBlanco"/> al comienzo ni al final.</summary>
        internal static string Recortar(string texto)
        {
            var inicio = 0;
            var fin = texto.Length;
            while (inicio < fin && EsBlanco(texto[inicio])) inicio++;
            while (fin > inicio && EsBlanco(texto[fin - 1])) fin--;
            return inicio == 0 && fin == texto.Length ? texto : texto.Substring(inicio, fin - inicio);
        }

        /// <summary>
        /// <paramref name="mensaje"/>, o <paramref name="porOmision"/> si está vacío o en blanco, o
        /// <paramref name="siEsHtml"/> si es HTML o XML: el mensaje nunca queda vacío ni trae la página de un WAF o de
        /// un proxy. Revisa el mismo texto que quedaría como mensaje en la rama que lo llama.
        /// </summary>
        private static string Legible(string mensaje, string porOmision, string siEsHtml)
        {
            if (Recortar(mensaje).Length == 0) return porOmision;
            return EsMarcado(mensaje) ? siEsHtml : mensaje;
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
            if (!Recortar(cuerpo).StartsWith("{", StringComparison.Ordinal)) return null;
            // Como JSON.parse de Node y json_decode de PHP: un BOM al comienzo no es JSON.
            if (cuerpo.Length > 0 && cuerpo[0] == '\uFEFF') return null;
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
            // Minúsculas solo en ASCII, como PHP y Node: ToLowerInvariant pasaría «İ» (U+0130) a «i».
            var normalizado = MinusculasAscii(Recortar(valor ?? ""));
            return normalizado is "si" or "no" or "desconocido" ? normalizado : null;
        }

        private static string MinusculasAscii(string texto)
        {
            var letras = texto.ToCharArray();
            for (var i = 0; i < letras.Length; i++)
            {
                if (letras[i] >= 'A' && letras[i] <= 'Z') letras[i] = (char)(letras[i] + ('a' - 'A'));
            }
            return new string(letras);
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
