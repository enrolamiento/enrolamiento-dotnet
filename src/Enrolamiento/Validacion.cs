using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Enrolamiento
{
    /// <summary>
    /// Lo que se valida antes de tocar la red (decisiones 2, 3, 6 y 9 de la guía). Todo lo que falla lanza
    /// <see cref="ErrorDeConfiguracion"/> con un mensaje que no copia valores de parámetros ni la URL base.
    /// </summary>
    internal static class Validacion
    {
        internal const string UrlBaseDeOmision = "https://api.enrolamiento.cl";
        internal const int TimeoutDeOmisionMs = 65000;
        internal const int MaxReintentosDeOmision = 2;
        internal const int MaxReintentosTope = 10;
        internal const int EsperaMaximaDeOmisionMs = 30000;

        /// <summary>Largo máximo de una clave desconocida en un mensaje.</summary>
        private const int LargoMaximoDeClave = 40;

        /// <summary>Los hosts a los que la URL base puede llegar por <c>http</c>: solo la máquina local.</summary>
        private static readonly string[] HostsLocales = { "localhost", "127.0.0.1", "[::1]" };

        /// <summary>
        /// <see langword="true"/> si el valor cuenta como ausente: <see langword="null"/> de C# (el <c>undefined</c> de
        /// Node) o un <see cref="JsonElement"/> sin valor. Un <c>null</c> de JSON no es ausente.
        /// </summary>
        internal static bool EsAusente(object? valor) =>
            valor is null || (valor is JsonElement elemento && elemento.ValueKind == JsonValueKind.Undefined);

        /// <summary><see langword="true"/> si el valor es un <c>null</c> de JSON.</summary>
        internal static bool EsNullDeJson(object? valor) =>
            valor is JsonElement elemento && elemento.ValueKind == JsonValueKind.Null;

        /// <summary>
        /// <see langword="true"/> si el valor es un texto vacío: un <c>string</c> o un <see cref="JsonElement"/> de texto
        /// de largo 0, sin recortar espacios. En un requerido cuenta como faltante, igual que en la ruta.
        /// </summary>
        internal static bool EsTextoVacio(object? valor) =>
            (valor is string texto && texto.Length == 0)
            || (valor is JsonElement elemento && elemento.ValueKind == JsonValueKind.String && elemento.GetString()!.Length == 0);

        /// <summary>
        /// Rechaza toda clave de <paramref name="parametros"/> que la operación no recibe (decisión 3): una errata
        /// (<c>Ambiente</c>, <c>ambiete</c>) no puede ir al cuerpo ni perderse. Las claves sin valor se ignoran.
        /// </summary>
        internal static void RechazarDesconocidas(Operacion op, IReadOnlyDictionary<string, object?> parametros)
        {
            var conocidas = new HashSet<string>(op.ParametrosRuta, StringComparer.Ordinal);
            conocidas.UnionWith(op.ParametrosQuery);
            conocidas.UnionWith(op.Cabeceras.Keys);
            conocidas.UnionWith(op.CamposCuerpo);
            if (op.Ambiente == UbicacionAmbiente.Ninguna) conocidas.Remove("ambiente");
            else conocidas.Add("ambiente");

            var desconocidas = parametros.Where(p => !EsAusente(p.Value) && !conocidas.Contains(p.Key)).Select(p => p.Key).ToList();
            if (desconocidas.Count == 0) return;
            var ordenadas = conocidas.OrderBy(c => c, StringComparer.Ordinal).ToList();
            var lista = string.Join(", ", desconocidas.Select(nombre =>
            {
                var parecida = ParecidaA(nombre, ordenadas);
                var texto = "`" + NombreParaMensaje(nombre) + "`";
                return parecida is null ? texto : texto + " (¿quiso decir `" + parecida + "`?)";
            }));
            throw new ErrorDeConfiguracion(
                op.Id + ": la operación no recibe " + lista +
                ". No se envió nada: los nombres distinguen mayúsculas y minúsculas.");
        }

        /// <summary>
        /// La clave conocida que difiere de <paramref name="nombre"/> solo en mayúsculas o, si ninguna, en un carácter
        /// (de más, de menos o cambiado). Entre varias gana la primera en orden ordinal.
        /// </summary>
        internal static string? ParecidaA(string nombre, IReadOnlyList<string> ordenadas)
        {
            var minusculas = nombre.ToLowerInvariant();
            return ordenadas.FirstOrDefault(c => c.ToLowerInvariant() == minusculas)
                ?? ordenadas.FirstOrDefault(c => AUnaEdicion(c, nombre));
        }

        /// <summary><see langword="true"/> si <paramref name="a"/> y <paramref name="b"/> difieren en exactamente un carácter insertado, borrado o cambiado.</summary>
        internal static bool AUnaEdicion(string a, string b)
        {
            if (a == b || Math.Abs(a.Length - b.Length) > 1) return false;
            var i = 0;
            while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
            // a != b: con el mismo largo, i < a.Length; con largos distintos, i <= el largo del más corto.
            if (a.Length == b.Length) return string.Equals(a.Substring(i + 1), b.Substring(i + 1), StringComparison.Ordinal);
            return a.Length > b.Length
                ? string.Equals(a.Substring(i + 1), b.Substring(i), StringComparison.Ordinal)
                : string.Equals(a.Substring(i), b.Substring(i + 1), StringComparison.Ordinal);
        }

        /// <summary>Una clave de los parámetros para un mensaje: sin caracteres de control y a lo más 40 caracteres.</summary>
        internal static string NombreParaMensaje(string nombre)
        {
            var limpio = new string(nombre.Where(c => c >= '\x20' && c != '\x7f').ToArray());
            return limpio.Length > LargoMaximoDeClave ? limpio.Substring(0, LargoMaximoDeClave) + "…" : limpio;
        }

        /// <summary>El mensaje cuando falta <c>ambiente</c>: dónde definirlo.</summary>
        internal static string MensajeSinAmbiente(Operacion op) =>
            op.Id + ": falta `ambiente`. Sin él la API opera en producción. Defínalo al crear el cliente " +
            "(`new ClienteEnrolamiento(new OpcionesCliente { Ambiente = Ambiente.Homologacion })`; " +
            "0 = homologación, 1 = producción) o páselo en la llamada.";

        /// <summary>
        /// El <c>ambiente</c> del pedido (decisión 2): el de la llamada o, si falta, el del cliente. Solo 0 o 1; sin
        /// ninguno, <see cref="ErrorDeConfiguracion"/>. Un <c>null</c> de JSON en la llamada es un ambiente ausente
        /// (sdk-conformance, GUIDELINES §3, «Ausente y nulo»): se toma el del cliente. Se llama solo para operaciones que
        /// reciben <c>ambiente</c>.
        /// </summary>
        internal static int ResolverAmbiente(Operacion op, IReadOnlyDictionary<string, object?> parametros, Ambiente? delCliente)
        {
            object? valor = parametros.TryGetValue("ambiente", out var deLaLlamada) && !EsAusente(deLaLlamada) && !EsNullDeJson(deLaLlamada)
                ? deLaLlamada
                : delCliente;
            if (EsAusente(valor)) throw new ErrorDeConfiguracion(MensajeSinAmbiente(op));
            if (EsCeroOUno(valor!, out var ambiente)) return ambiente;
            throw new ErrorDeConfiguracion(
                op.Id + ": `ambiente` debe ser 0 (homologación) o 1 (producción); se recibió " + Describir(valor) + ".");
        }

        /// <summary>
        /// Un ambiente válido: <see cref="Enrolamiento.Ambiente"/> definido, un entero o un número JSON igual a 0 o 1.
        /// Un texto (<c>"0"</c>), un booleano u otro número no lo son.
        /// </summary>
        private static bool EsCeroOUno(object valor, out int ambiente)
        {
            ambiente = -1;
            decimal numero;
            switch (valor)
            {
                case Ambiente a:
                    numero = (int)a;
                    break;
                case JsonElement e when e.ValueKind == JsonValueKind.Number && e.TryGetDecimal(out var d):
                    numero = d;
                    break;
                case sbyte _: case byte _: case short _: case ushort _: case int _: case uint _: case long _: case ulong _:
                    numero = Convert.ToDecimal(valor, CultureInfo.InvariantCulture);
                    break;
                default:
                    return false;
            }
            if (numero != 0 && numero != 1) return false;
            ambiente = (int)numero;
            return true;
        }

        /// <summary>
        /// Un parámetro de ruta o de query como texto, como <c>String(valor)</c> en Node: un texto tal cual, un booleano
        /// <c>true</c>/<c>false</c>, un número o un enum por su valor numérico. Otro tipo no se convierte y su valor no
        /// se copia al mensaje.
        /// </summary>
        internal static string ComoTexto(Operacion op, string nombre, object valor)
        {
            var texto = TextoDe(valor);
            if (texto is null)
            {
                throw new ErrorDeConfiguracion(
                    op.Id + ": el parámetro `" + nombre + "` no se puede convertir en texto; se recibió " + Describir(valor) + ".");
            }
            return texto;
        }

        private static string? TextoDe(object valor)
        {
            switch (valor)
            {
                case string s:
                    return s;
                case bool b:
                    return b ? "true" : "false";
                case Enum e:
                    return Convert.ToString(Convert.ChangeType(e, Enum.GetUnderlyingType(e.GetType()), CultureInfo.InvariantCulture),
                        CultureInfo.InvariantCulture);
                case double d:
                    return d.ToString("R", CultureInfo.InvariantCulture);
                case float f:
                    return f.ToString("R", CultureInfo.InvariantCulture);
                case sbyte _: case byte _: case short _: case ushort _: case int _: case uint _: case long _: case ulong _: case decimal _:
                    return Convert.ToString(valor, CultureInfo.InvariantCulture);
                case JsonElement j:
                    switch (j.ValueKind)
                    {
                        case JsonValueKind.String: return j.GetString();
                        case JsonValueKind.Number: return j.TryGetInt64(out var entero) ? entero.ToString(CultureInfo.InvariantCulture) : j.GetRawText();
                        case JsonValueKind.True: return "true";
                        case JsonValueKind.False: return "false";
                        default: return null;
                    }
                default:
                    return null;
            }
        }

        /// <summary>
        /// Un valor de cabecera (decisión 6): un texto sin controles, sin DEL y sin caracteres sobre U+00FF. Lo devuelve
        /// como texto.
        /// </summary>
        internal static string ComprobarValorDeCabecera(Operacion op, string que, object valor)
        {
            var texto = valor switch
            {
                string s => s,
                JsonElement e when e.ValueKind == JsonValueKind.String => e.GetString(),
                _ => null,
            };
            if (texto is null)
            {
                throw new ErrorDeConfiguracion(op.Id + ": " + que + " debe ser un texto; se recibió " + Describir(valor) + ".");
            }
            foreach (var c in texto)
            {
                if (!(c == '\t' || (c >= '\x20' && c <= '\x7e') || (c >= '\x80' && c <= '\xff')))
                {
                    throw new ErrorDeConfiguracion(
                        op.Id + ": " + que + " tiene caracteres que no van en una cabecera HTTP " +
                        "(saltos de línea, caracteres de control o fuera de Latin-1).");
                }
            }
            return texto;
        }

        /// <summary><see langword="true"/> si el nombre es un token de RFC 9110, lo que HTTP acepta como nombre de cabecera.</summary>
        internal static bool EsNombreDeCabecera(string? nombre)
        {
            if (string.IsNullOrEmpty(nombre)) return false;
            foreach (var c in nombre!)
            {
                var valido = (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || "!#$%&'*+.^_`|~-".IndexOf(c) >= 0;
                if (!valido) return false;
            }
            return true;
        }

        /// <summary>
        /// La URL base, sin <c>/</c> final (decisión 9). Solo <c>https</c>, o <c>http</c> hacia la máquina local: la
        /// cabecera Basic viajaría en claro. Sin credenciales, query ni fragmento. Los mensajes no copian la URL: podría
        /// traer credenciales.
        /// </summary>
        internal static string ResolverUrlBase(Operacion op, string? valor)
        {
            var texto = valor ?? UrlBaseDeOmision;
            if (!Uri.TryCreate(texto.Trim(), UriKind.Absolute, out var url))
            {
                throw new ErrorDeConfiguracion(op.Id + ": `UrlBase` no es una URL absoluta válida.");
            }
            if (url.UserInfo.Length > 0 || TieneCredenciales(texto.Trim()) || texto.IndexOfAny(new[] { '?', '#' }) >= 0)
            {
                throw new ErrorDeConfiguracion(op.Id + ": `UrlBase` no puede llevar credenciales, query ni fragmento.");
            }
            var esLocal = HostsLocales.Any(h => string.Equals(h, url.Host, StringComparison.OrdinalIgnoreCase));
            if (!(url.Scheme == Uri.UriSchemeHttps || (url.Scheme == Uri.UriSchemeHttp && esLocal)))
            {
                throw new ErrorDeConfiguracion(
                    op.Id + ": `UrlBase` debe usar https (http solo hacia localhost, 127.0.0.1 o [::1]): " +
                    "las credenciales viajarían en claro.");
            }
            return url.AbsoluteUri.TrimEnd('/');
        }

        /// <summary><see langword="true"/> si la autoridad de la URL (entre <c>://</c> y la ruta) lleva una <c>@</c>.</summary>
        private static bool TieneCredenciales(string texto)
        {
            var esquema = texto.IndexOf("://", StringComparison.Ordinal);
            if (esquema <= 0 || texto.Substring(0, esquema).IndexOfAny(new[] { '/', '?', '#' }) >= 0) return false;
            var inicio = esquema + 3;
            var fin = texto.IndexOfAny(new[] { '/', '?', '#' }, inicio);
            var autoridad = fin < 0 ? texto.Substring(inicio) : texto.Substring(inicio, fin - inicio);
            return autoridad.IndexOf('@') >= 0;
        }

        /// <summary>El tiempo de espera de cada intento: el de la llamada, el del cliente o 65000. De 1 a 2147483647.</summary>
        internal static int ResolverTimeout(Operacion op, int? deLaLlamada, int? delCliente)
        {
            var valor = deLaLlamada ?? delCliente ?? TimeoutDeOmisionMs;
            if (valor < 1)
            {
                throw new ErrorDeConfiguracion(
                    op.Id + ": `TimeoutMs` debe ser un número de 1 a " + int.MaxValue.ToString(CultureInfo.InvariantCulture) +
                    "; se recibió " + Describir(valor) + ".");
            }
            return valor;
        }

        /// <summary>Los reintentos como máximo: los de la llamada, los del cliente o 2. De 0 a 10.</summary>
        internal static int ResolverMaxReintentos(Operacion op, int? deLaLlamada, int? delCliente)
        {
            var valor = deLaLlamada ?? delCliente ?? MaxReintentosDeOmision;
            if (valor < 0 || valor > MaxReintentosTope)
            {
                throw new ErrorDeConfiguracion(
                    op.Id + ": `MaxReintentos` debe ser un entero de 0 a " + MaxReintentosTope.ToString(CultureInfo.InvariantCulture) +
                    "; se recibió " + Describir(valor) + ".");
            }
            return valor;
        }

        /// <summary>La espera más larga antes de un reintento: la del cliente o 30000. De 0 a 2147483647.</summary>
        internal static int ResolverEsperaMaxima(Operacion op, int? delCliente)
        {
            var valor = delCliente ?? EsperaMaximaDeOmisionMs;
            if (valor < 0)
            {
                throw new ErrorDeConfiguracion(
                    op.Id + ": `EsperaMaximaMs` debe ser un número de 0 a " + int.MaxValue.ToString(CultureInfo.InvariantCulture) +
                    "; se recibió " + Describir(valor) + ".");
            }
            return valor;
        }

        /// <summary>
        /// Describe un valor recibido para un mensaje sin copiarlo (decisión 6): de un texto, solo su largo; de un
        /// número, su valor; de lo demás, el tipo. Nunca lanza.
        /// </summary>
        internal static string Describir(object? valor)
        {
            switch (valor)
            {
                case null:
                    return "null";
                case string s:
                    return "string de " + s.Length.ToString(CultureInfo.InvariantCulture) + " caracteres";
                case bool _:
                    return "boolean";
                case JsonElement e:
                    switch (e.ValueKind)
                    {
                        case JsonValueKind.Null: return "null";
                        case JsonValueKind.String: return Describir(e.GetString());
                        case JsonValueKind.Number: return "number " + e.GetRawText();
                        case JsonValueKind.True:
                        case JsonValueKind.False: return "boolean";
                        case JsonValueKind.Array: return "un arreglo";
                        case JsonValueKind.Object: return "object";
                        default: return "undefined";
                    }
                case Enum _:
                case sbyte _: case byte _: case short _: case ushort _: case int _: case uint _: case long _: case ulong _:
                case float _: case double _: case decimal _:
                    return "number " + TextoDe(valor);
                case IEnumerable _:
                    return "un arreglo";
                default:
                    return "un valor de tipo " + valor.GetType().Name;
            }
        }

        /// <summary>
        /// Codifica un segmento de ruta como <c>encodeURIComponent</c>: deja <c>A-Z a-z 0-9 - _ . ! ~ * ' ( )</c> y
        /// escribe lo demás en UTF-8 con <c>%XX</c>. Un surrogate suelto no se puede codificar:
        /// <see cref="ErrorDeConfiguracion"/>.
        /// </summary>
        internal static string CodificarSegmento(Operacion op, string nombre, string texto) =>
            Codificar(op, nombre, texto, "-_.!~*'()", espacioComoMas: false);

        /// <summary>
        /// Codifica un nombre o un valor de la query como <c>URLSearchParams</c>
        /// (<c>application/x-www-form-urlencoded</c>): deja <c>A-Z a-z 0-9 * - . _</c>, el espacio es <c>+</c> y lo
        /// demás va en UTF-8 con <c>%XX</c>.
        /// </summary>
        internal static string CodificarQuery(Operacion op, string nombre, string texto) =>
            Codificar(op, nombre, texto, "*-._", espacioComoMas: true);

        private static string Codificar(Operacion op, string nombre, string texto, string sinEscapar, bool espacioComoMas)
        {
            var resultado = new StringBuilder(texto.Length);
            var utf8 = new byte[4];
            for (var i = 0; i < texto.Length; i++)
            {
                var c = texto[i];
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || sinEscapar.IndexOf(c) >= 0)
                {
                    resultado.Append(c);
                    continue;
                }
                if (c == ' ' && espacioComoMas)
                {
                    resultado.Append('+');
                    continue;
                }
                int largo;
                if (char.IsHighSurrogate(c) && i + 1 < texto.Length && char.IsLowSurrogate(texto[i + 1]))
                {
                    largo = Encoding.UTF8.GetBytes(texto.ToCharArray(i, 2), 0, 2, utf8, 0);
                    i++;
                }
                else if (char.IsSurrogate(c))
                {
                    throw new ErrorDeConfiguracion(
                        op.Id + ": el parámetro `" + nombre + "` tiene un carácter UTF-16 incompleto (un surrogate suelto) " +
                        "y no se puede enviar en la URL.");
                }
                else
                {
                    largo = Encoding.UTF8.GetBytes(new[] { c }, 0, 1, utf8, 0);
                }
                for (var b = 0; b < largo; b++) resultado.Append('%').Append(utf8[b].ToString("X2", CultureInfo.InvariantCulture));
            }
            return resultado.ToString();
        }
    }
}
