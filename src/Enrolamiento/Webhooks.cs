using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Enrolamiento
{
    /// <summary>
    /// Opciones de <see cref="Webhooks.Verificar(byte[], Func{string, string}, OpcionesVerificar)"/>. Su
    /// <c>ToString()</c> no muestra el secreto.
    /// </summary>
    public sealed class OpcionesVerificar
    {
        /// <summary>
        /// El secreto de los webhooks del cliente, como texto (no se decodifica de hexadecimal). Si es <c>null</c>, se
        /// lee <c>ENROLAMIENTO_WEBHOOK_SECRETO</c> del entorno en cada llamada.
        /// </summary>
        public string? Secreto { get; set; }

        /// <summary>
        /// Diferencia máxima, hacia atrás o hacia adelante, entre <c>X-Enrolamiento-Fecha</c> y el reloj, en
        /// milisegundos. Por omisión, 300000 (5 minutos). No puede ser negativa.
        /// </summary>
        public int ToleranciaMs { get; set; } = 300000;

        /// <summary>
        /// El reloj contra el que se compara la fecha, en milisegundos desde 1970 (para las pruebas). Si es
        /// <c>null</c>, la hora actual.
        /// </summary>
        public long? AhoraMs { get; set; }
    }

    /// <summary>
    /// Un evento verificado. La API puede agregar eventos: uno que esta versión del SDK no conoce llega igual, con su
    /// <see cref="Evento"/>.
    /// </summary>
    public sealed class EventoWebhook
    {
        internal EventoWebhook(string evento, JsonElement cuerpo)
        {
            Evento = evento;
            Cuerpo = cuerpo;
        }

        /// <summary>
        /// El tipo de evento: <c>certificacion.finalizada</c>, <c>respaldo.finalizado</c>, <c>prueba</c> u otro que la
        /// API agregue después. Deje siempre una rama para un evento que no reconozca: respóndale con un 2xx e
        /// ignórelo.
        /// </summary>
        public string Evento { get; }

        /// <summary>El objeto JSON completo de la entrega, <c>evento</c> incluido.</summary>
        public JsonElement Cuerpo { get; }
    }

    /// <summary>
    /// Verificación y firma de los webhooks de Enrolamiento (decisión 7 de la guía de los SDK): la cabecera
    /// <c>X-Enrolamiento-Firma</c> es <c>sha256=&lt;hex&gt;</c>, el HMAC-SHA256 de
    /// <c>&lt;X-Enrolamiento-Fecha&gt;.</c> seguido de los bytes exactos del cuerpo, con el secreto como texto UTF-8.
    /// </summary>
    public static class Webhooks
    {
        private const string Variable = "ENROLAMIENTO_WEBHOOK_SECRETO";
        private const string CabeceraFecha = "X-Enrolamiento-Fecha";
        private const string CabeceraFirma = "X-Enrolamiento-Firma";
        private const string PrefijoFirma = "sha256=";
        private const int ToleranciaPorOmision = 300000;

        /// <summary><c>yyyy-MM-ddTHH:mm:ss</c>, fracción de segundo opcional, con desfase (<c>-03:00</c>) o <c>Z</c>.</summary>
        private static readonly Regex FormatoFecha = new Regex(
            @"^([0-9]{4})-([0-9]{2})-([0-9]{2})T([0-9]{2}):([0-9]{2}):([0-9]{2})(?:\.([0-9]+))?(?:Z|([+-])([0-9]{2}):([0-9]{2}))\z",
            RegexOptions.CultureInvariant);

        /// <summary>Los días de cada mes en un año que no es bisiesto.</summary>
        private static readonly int[] DiasDelMes = { 31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 };

        private static readonly UTF8Encoding Utf8Estricto = new UTF8Encoding(false, true);

        // Las dos sobrecargas llevan las opciones como parámetro opcional a propósito: difieren en el tipo del segundo
        // parámetro, así que no hay llamada ambigua, y la forma es la de la decisión 7.
#pragma warning disable RS0026

        /// <summary>
        /// Verifica una entrega y devuelve su evento. Comprueba, en orden, el secreto, las cabeceras, la firma y la
        /// fecha; solo después lee el cuerpo. Un <c>evento</c> desconocido se devuelve igual.
        /// </summary>
        /// <param name="cuerpoCrudo">
        /// Los bytes del cuerpo tal como llegaron, sin parsear ni volver a serializar (en ASP.NET Core, lea
        /// <c>Request.Body</c> completo; en ASP.NET clásico, <c>Request.InputStream</c>).
        /// </param>
        /// <param name="leerCabecera">
        /// Devuelve el valor de una cabecera por su nombre, o <c>null</c> si no viene; debe buscarla sin distinguir
        /// mayúsculas. Por ejemplo <c>n =&gt; Request.Headers[n]</c> en ASP.NET Core o en ASP.NET clásico.
        /// </param>
        /// <param name="opciones"><c>Secreto</c> (por omisión, <c>ENROLAMIENTO_WEBHOOK_SECRETO</c>), <c>ToleranciaMs</c> y <c>AhoraMs</c>.</param>
        /// <exception cref="ErrorDeFirma">La entrega no pasa: respóndala con un 4xx.</exception>
        /// <exception cref="ErrorDeConfiguracion">Falta el secreto o los argumentos no tienen la forma esperada.</exception>
        public static EventoWebhook Verificar(
            byte[] cuerpoCrudo, Func<string, string?> leerCabecera, OpcionesVerificar? opciones = null) =>
            SinErroresAjenos("Verificar", () => VerificarSinEnvolver(cuerpoCrudo, leerCabecera, opciones));

        /// <summary>
        /// Como <see cref="Verificar(byte[], Func{string, string}, OpcionesVerificar)"/>, con las cabeceras como pares
        /// nombre-valor (un <c>Dictionary&lt;string, string&gt;</c>, por ejemplo); los nombres se comparan sin
        /// distinguir mayúsculas.
        /// </summary>
        /// <exception cref="ErrorDeFirma">La entrega no pasa: respóndala con un 4xx.</exception>
        /// <exception cref="ErrorDeConfiguracion">Falta el secreto o los argumentos no tienen la forma esperada.</exception>
        public static EventoWebhook Verificar(
            byte[] cuerpoCrudo, IEnumerable<KeyValuePair<string, string>> cabeceras, OpcionesVerificar? opciones = null)
        {
            if (cabeceras is null)
            {
                throw new ErrorDeConfiguracion("Webhooks.Verificar: faltan las cabeceras de la entrega.");
            }
            return Verificar(cuerpoCrudo, nombre => BuscarCabecera(cabeceras, nombre), opciones);
        }

#pragma warning restore RS0026

        /// <summary>
        /// Firma un cuerpo como lo hace la API, para las pruebas del integrador. Devuelve las dos cabeceras que
        /// <c>Verificar</c> exige, <c>X-Enrolamiento-Fecha</c> y <c>X-Enrolamiento-Firma</c>.
        /// </summary>
        /// <param name="cuerpo">Los bytes exactos del cuerpo.</param>
        /// <param name="secreto">El secreto de los webhooks.</param>
        /// <param name="fecha">El valor de <c>X-Enrolamiento-Fecha</c>; por omisión, la hora actual en ISO 8601 (UTC).</param>
        /// <exception cref="ErrorDeConfiguracion">Falta el secreto o el cuerpo.</exception>
        public static IReadOnlyDictionary<string, string> Firmar(byte[] cuerpo, string secreto, string? fecha = null)
        {
            if (string.IsNullOrEmpty(secreto)) throw new ErrorDeConfiguracion("Falta el secreto para firmar el webhook.");
            if (cuerpo is null) throw new ErrorDeConfiguracion("Falta el cuerpo para firmar el webhook.");
            var valorFecha = fecha ?? DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [CabeceraFecha] = valorFecha,
                [CabeceraFirma] = PrefijoFirma + CalcularFirma(secreto, valorFecha, cuerpo),
            };
        }

        private static EventoWebhook VerificarSinEnvolver(
            byte[] cuerpoCrudo, Func<string, string?> leerCabecera, OpcionesVerificar? opciones)
        {
            var secreto = ResolverSecreto(opciones?.Secreto);
            var tolerancia = opciones?.ToleranciaMs ?? ToleranciaPorOmision;
            if (tolerancia < 0)
            {
                throw new ErrorDeConfiguracion("`ToleranciaMs` debe ser un número de milisegundos mayor o igual a 0.");
            }
            var ahora = opciones?.AhoraMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (cuerpoCrudo is null)
            {
                throw new ErrorDeFirma(
                    "Se necesita el cuerpo crudo de la entrega, en bytes, tal como llegó: la firma cubre sus bytes " +
                    "exactos, y un objeto ya parseado no se puede volver a serializar igual (espacios, orden de las " +
                    "claves, escapes).");
            }
            if (leerCabecera is null)
            {
                throw new ErrorDeConfiguracion("Webhooks.Verificar: falta la función que lee las cabeceras de la entrega.");
            }

            var fecha = ExigirCabecera(leerCabecera, CabeceraFecha);
            var firma = ExigirCabecera(leerCabecera, CabeceraFirma);
            if (!CompararFirma(firma, CalcularFirma(secreto, fecha, cuerpoCrudo)))
            {
                throw new ErrorDeFirma(
                    $"La cabecera {CabeceraFirma} no corresponde al cuerpo y a {CabeceraFecha}: " +
                    "revise el secreto y que el cuerpo sea el crudo, sin modificar.");
            }
            ComprobarFecha(fecha, tolerancia, ahora);
            return LeerEvento(cuerpoCrudo);
        }

        private static string ResolverSecreto(string? secreto)
        {
            var valor = secreto ?? Environment.GetEnvironmentVariable(Variable);
            if (string.IsNullOrEmpty(valor))
            {
                throw new ErrorDeConfiguracion(
                    "Falta el secreto de los webhooks: páselo en las opciones (`new OpcionesVerificar { Secreto = ... }`) " +
                    $"o defina {Variable} en el entorno.");
            }
            return valor!;
        }

        private static string? BuscarCabecera(IEnumerable<KeyValuePair<string, string>> cabeceras, string nombre)
        {
            foreach (var cabecera in cabeceras)
            {
                if (string.Equals(cabecera.Key, nombre, StringComparison.OrdinalIgnoreCase)) return cabecera.Value;
            }
            return null;
        }

        private static string ExigirCabecera(Func<string, string?> leerCabecera, string nombre)
        {
            var valor = leerCabecera(nombre)?.Trim();
            if (string.IsNullOrEmpty(valor))
            {
                throw new ErrorDeFirma($"Falta la cabecera {nombre}: la entrega no viene firmada por Enrolamiento.");
            }
            return valor!;
        }

        /// <summary>HMAC-SHA256 de <c>fecha.cuerpo</c>, en hexadecimal en minúsculas.</summary>
        private static string CalcularFirma(string secreto, string fecha, byte[] cuerpo)
        {
            var prefijo = Encoding.UTF8.GetBytes(fecha + ".");
            var datos = new byte[prefijo.Length + cuerpo.Length];
            Buffer.BlockCopy(prefijo, 0, datos, 0, prefijo.Length);
            Buffer.BlockCopy(cuerpo, 0, datos, prefijo.Length, cuerpo.Length);
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secreto));
            var resumen = hmac.ComputeHash(datos);
            var hex = new StringBuilder(resumen.Length * 2);
            foreach (var b in resumen) hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return hex.ToString();
        }

        /// <summary>Compara en tiempo constante (para firmas del mismo largo).</summary>
        private static bool CompararFirma(string recibida, string esperada)
        {
            if (!recibida.StartsWith(PrefijoFirma, StringComparison.Ordinal)) return false;
            var a = Encoding.UTF8.GetBytes(recibida.Substring(PrefijoFirma.Length));
            var b = Encoding.UTF8.GetBytes(esperada);
            if (a.Length != b.Length) return false;
#if NET8_0_OR_GREATER
            return CryptographicOperations.FixedTimeEquals(a, b);
#else
            var diferencia = 0;
            for (var i = 0; i < a.Length; i++) diferencia |= a[i] ^ b[i];
            return diferencia == 0;
#endif
        }

        /// <summary>Un valor que controla el remitente, acotado para un mensaje de error: sin saltos de línea y a lo más 40 caracteres.</summary>
        private static string ParaMensaje(string valor)
        {
            var limpio = valor.Replace("\r", "").Replace("\n", "");
            return limpio.Length <= 40 ? limpio : limpio.Substring(0, 40);
        }

        private static void ComprobarFecha(string fecha, int tolerancia, long ahora)
        {
            var instante = InstanteDeFecha(fecha);
            if (instante is null)
            {
                throw new ErrorDeFirma($"La cabecera {CabeceraFecha} no es una fecha legible: \"{ParaMensaje(fecha)}\".");
            }
            // En double: una resta de long podría desbordar con un AhoraMs extremo.
            var diferencia = Math.Abs((double)ahora - instante.Value);
            if (!(diferencia <= tolerancia))
            {
                var segundos = Math.Round(diferencia / 1000, MidpointRounding.AwayFromZero);
                var toleranciaSegundos = Math.Round(tolerancia / 1000.0, MidpointRounding.AwayFromZero);
                throw new ErrorDeFirma(
                    $"La cabecera {CabeceraFecha} ({ParaMensaje(fecha)}) difiere " +
                    $"{segundos.ToString(CultureInfo.InvariantCulture)} s del reloj de este servidor; la tolerancia es de " +
                    $"{toleranciaSegundos.ToString(CultureInfo.InvariantCulture)} s. Si la entrega es reciente, revise " +
                    "que el reloj esté sincronizado (NTP); si no, puede ser una entrega repetida.");
            }
        }

        /// <summary>
        /// El instante de <c>X-Enrolamiento-Fecha</c>, en milisegundos desde 1970, o <see langword="null"/> si no es una
        /// fecha del calendario (sdk-conformance, GUIDELINES §7, «La fecha»): <c>aaaa-mm-ddThh:mm:ss</c>, fracción de
        /// segundo opcional (cuentan sus tres primeras cifras) y <c>Z</c> o un desfase <c>±hh:mm</c>. El mes va de 01 a
        /// 12; el día, hasta el último de su mes (el 29 de febrero, solo en un año bisiesto); la hora de 00 a 23; los
        /// minutos y los segundos de 00 a 59; el desfase, hasta <c>±23:59</c>. No usa <see cref="DateTimeOffset"/>:
        /// rechaza un desfase de más de 14 horas, que la guía acepta.
        /// </summary>
        internal static long? InstanteDeFecha(string fecha)
        {
            var partes = FormatoFecha.Match(fecha);
            if (!partes.Success) return null;
            int Campo(int grupo) => int.Parse(partes.Groups[grupo].Value, NumberStyles.None, CultureInfo.InvariantCulture);
            var anno = Campo(1);
            var mes = Campo(2);
            var dia = Campo(3);
            var hora = Campo(4);
            var minuto = Campo(5);
            var segundo = Campo(6);
            if (mes < 1 || mes > 12) return null;
            var bisiesto = (anno % 4 == 0 && anno % 100 != 0) || anno % 400 == 0;
            var diasDelMes = mes == 2 && bisiesto ? 29 : DiasDelMes[mes - 1];
            if (dia < 1 || dia > diasDelMes || hora > 23 || minuto > 59 || segundo > 59) return null;
            long desfaseMs = 0;
            if (partes.Groups[8].Success)
            {
                var horasDelDesfase = Campo(9);
                var minutosDelDesfase = Campo(10);
                if (horasDelDesfase > 23 || minutosDelDesfase > 59) return null;
                desfaseMs = (horasDelDesfase * 60L + minutosDelDesfase) * 60000L * (partes.Groups[8].Value == "-" ? -1 : 1);
            }
            var milisegundos = 0;
            if (partes.Groups[7].Success)
            {
                milisegundos = int.Parse((partes.Groups[7].Value + "00").Substring(0, 3), NumberStyles.None, CultureInfo.InvariantCulture);
            }
            var segundosDelDia = (hora * 60L + minuto) * 60L + segundo;
            return DiasDesde1970(anno, mes, dia) * 86400000L + segundosDelDia * 1000L + milisegundos - desfaseMs;
        }

        /// <summary>Los días entre el 1970-01-01 y una fecha del calendario gregoriano proléptico (days_from_civil).</summary>
        private static long DiasDesde1970(int anno, int mes, int dia)
        {
            long y = mes <= 2 ? anno - 1 : anno;
            var era = (y >= 0 ? y : y - 399) / 400;
            var annoDeLaEra = y - era * 400;
            var diaDelAnno = (153 * (mes > 2 ? mes - 3 : mes + 9) + 2) / 5 + dia - 1;
            var diaDeLaEra = annoDeLaEra * 365 + annoDeLaEra / 4 - annoDeLaEra / 100 + diaDelAnno;
            return era * 146097 + diaDeLaEra - 719468;
        }

        /// <summary>
        /// El evento de un cuerpo ya verificado (sdk-conformance, GUIDELINES §7, «El cuerpo»). Lo mal formado se rechaza,
        /// no se repara: U1 y U3 no se aplican a un webhook. UTF-8 estricto (un byte inválido no es un evento); se quita
        /// un solo BOM inicial; un escape <c>\uD800</c>–<c>\uDFFF</c> sin pareja en cualquier parte del texto (un
        /// valor, una clave, también una clave repetida que pierde) no es un evento. U5 sí: <c>NaN</c> no es JSON y,
        /// con una clave repetida, gana la última, entera (<see cref="Json.Leer"/>).
        /// </summary>
        private static EventoWebhook LeerEvento(byte[] bytes)
        {
            string? texto;
            try
            {
                texto = Utf8Estricto.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                texto = null;
            }
            // Como TextDecoder en Node: un BOM al comienzo se descarta. Uno segundo lo rechaza Json.Leer.
            if (texto != null && texto.Length > 0 && texto[0] == '\uFEFF') texto = texto.Substring(1);
            var raiz = texto is null || EscanerJson.TieneSurrogatesSueltos(texto) ? null : Json.Leer(texto);
            if (raiz is null)
            {
                throw new ErrorDeFirma("El cuerpo verificado no es JSON en UTF-8 válido.");
            }

            string? evento = null;
            if (raiz.Value.ValueKind == JsonValueKind.Object &&
                raiz.Value.TryGetProperty("evento", out var valor) &&
                valor.ValueKind == JsonValueKind.String)
            {
                evento = valor.GetString();
            }
            if (evento is null)
            {
                throw new ErrorDeFirma("El cuerpo verificado no es un evento: no es un objeto JSON con `evento` de texto.");
            }
            // Un `evento` desconocido se devuelve igual: un evento nuevo de la API no debe romper a un SDK anterior.
            return new EventoWebhook(evento, raiz.Value);
        }

        /// <summary>
        /// Corre <paramref name="funcion"/> y convierte lo que lance sin ser del SDK (por ejemplo, una excepción de la
        /// función que lee las cabeceras) en <see cref="ErrorDeConfiguracion"/>, con un mensaje fijo: el error original
        /// podría traer el secreto o el cuerpo.
        /// </summary>
        private static T SinErroresAjenos<T>(string metodo, Func<T> funcion)
        {
            try
            {
                return funcion();
            }
            catch (Exception error) when (!(error is EnrolamientoError))
            {
                throw new ErrorDeConfiguracion($"Webhooks.{metodo}: los argumentos no tienen la forma esperada.");
            }
        }
    }
}
