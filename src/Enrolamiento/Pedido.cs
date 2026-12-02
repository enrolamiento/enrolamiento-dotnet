using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Enrolamiento
{
    /// <summary>
    /// Lo que respondió la API a un intento, sin interpretar: el status, las cabeceras (sin distinguir mayúsculas, con
    /// el nombre en minúsculas) y el cuerpo como texto UTF-8.
    /// </summary>
    internal sealed record RespuestaCruda(int Status, IReadOnlyDictionary<string, string> Cabeceras, string Cuerpo);

    /// <summary>Un pedido listo para enviar. Se arma una vez y sirve para cada intento.</summary>
    internal sealed class PedidoArmado
    {
        internal PedidoArmado(
            string url,
            string metodoHttp,
            IReadOnlyList<KeyValuePair<string, string>> cabeceras,
            string? cuerpo,
            int timeoutMs,
            int maxReintentos,
            int esperaMaximaMs)
        {
            Url = url;
            MetodoHttp = metodoHttp;
            Cabeceras = cabeceras;
            Cuerpo = cuerpo;
            TimeoutMs = timeoutMs;
            MaxReintentos = maxReintentos;
            EsperaMaximaMs = esperaMaximaMs;
        }

        /// <summary>La URL absoluta: <c>UrlBase</c> + ruta codificada + query.</summary>
        internal string Url { get; }

        internal string MetodoHttp { get; }

        /// <summary>Las cabeceras del pedido, en orden, sin repetidos (sin distinguir mayúsculas).</summary>
        internal IReadOnlyList<KeyValuePair<string, string>> Cabeceras { get; }

        /// <summary>El cuerpo JSON, o <see langword="null"/> si la operación no lleva cuerpo.</summary>
        internal string? Cuerpo { get; }

        /// <summary>Tiempo de espera de cada intento, ya validado.</summary>
        internal int TimeoutMs { get; }

        /// <summary>Reintentos como máximo, ya validados.</summary>
        internal int MaxReintentos { get; }

        /// <summary>Espera más larga aceptada antes de un reintento, ya validada.</summary>
        internal int EsperaMaximaMs { get; }

        /// <summary>Un mensaje nuevo para un intento: un <see cref="HttpRequestMessage"/> no se puede enviar dos veces.</summary>
        internal HttpRequestMessage CrearMensaje()
        {
            var mensaje = new HttpRequestMessage(new HttpMethod(MetodoHttp), new Uri(Url, UriKind.Absolute));
            if (Cuerpo != null) mensaje.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(Cuerpo));
            foreach (var cabecera in Cabeceras)
            {
                if (mensaje.Headers.TryAddWithoutValidation(cabecera.Key, cabecera.Value)) continue;
                // Las de contenido (Content-Type, …) van en el contenido; sin cuerpo no hay dónde ponerlas.
                if (mensaje.Content == null) continue;
                mensaje.Content.Headers.Remove(cabecera.Key);
                mensaje.Content.Headers.TryAddWithoutValidation(cabecera.Key, cabecera.Value);
            }
            return mensaje;
        }
    }

    /// <summary>Arma el pedido de una operación desde la entrada por diccionario, sin tocar la red.</summary>
    internal static class Pedido
    {
        private static readonly JsonWriterOptions OpcionesDeEscritura = new JsonWriterOptions
        {
            // El cuerpo va a la API, no a una página: los caracteres no ASCII van tal cual, como en Node.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        /// <summary>
        /// Valida <paramref name="parametros"/> y las opciones y arma URL, cabeceras y cuerpo, en el orden de Node:
        /// claves desconocidas, credenciales, ambiente, ruta, los demás requeridos, query, cuerpo, cabeceras, URL base y
        /// tiempos. Lanza
        /// <see cref="ErrorDeConfiguracion"/>; lo que falla sin ser del SDK sale con un mensaje fijo (decisión 6).
        /// </summary>
        internal static PedidoArmado Armar(
            Operacion op,
            IReadOnlyDictionary<string, object?>? parametros,
            OpcionesCliente delCliente,
            OpcionesLlamada? deLaLlamada,
            Func<string> resolverAutorizacion)
        {
            try
            {
                return ArmarSinEnvolver(op, parametros, delCliente, deLaLlamada, resolverAutorizacion);
            }
            catch (Exception error) when (!(error is EnrolamientoError))
            {
                // El error original puede traer el valor, que puede ser un secreto: no se copia.
                throw new ErrorDeConfiguracion(op.Id + ": no se pudo armar el pedido con los parámetros y las opciones recibidos.");
            }
        }

        private static PedidoArmado ArmarSinEnvolver(
            Operacion op,
            IReadOnlyDictionary<string, object?>? parametros,
            OpcionesCliente delCliente,
            OpcionesLlamada? deLaLlamada,
            Func<string> resolverAutorizacion)
        {
            if (parametros is null) throw new ErrorDeConfiguracion(op.Id + ": los parámetros van en un diccionario; se recibió null.");
            Validacion.RechazarDesconocidas(op, parametros);
            var autorizacion = resolverAutorizacion();
            int? ambiente = op.Ambiente == UbicacionAmbiente.Ninguna
                ? (int?)null
                : Validacion.ResolverAmbiente(op, parametros, delCliente.Ambiente);

            var ruta = ArmarRuta(op, parametros, ambiente);
            ExigirRequeridos(op, parametros);
            var query = ArmarQuery(op, parametros, ambiente);
            var cuerpo = op.CamposCuerpo.Count > 0 ? ArmarCuerpo(op, parametros) : null;
            var cabeceras = ArmarCabeceras(op, parametros, delCliente, deLaLlamada, cuerpo != null, autorizacion);

            var urlBase = Validacion.ResolverUrlBase(op, delCliente.UrlBase);
            var url = urlBase + ruta + (query.Length == 0 ? "" : "?" + query);
            var timeoutMs = Validacion.ResolverTimeout(op, deLaLlamada?.TimeoutMs, delCliente.TimeoutMs);
            var maxReintentos = Validacion.ResolverMaxReintentos(op, deLaLlamada?.MaxReintentos, delCliente.MaxReintentos);
            var esperaMaximaMs = Validacion.ResolverEsperaMaxima(op, delCliente.EsperaMaximaMs);
            return new PedidoArmado(url, op.MetodoHttp, cabeceras, cuerpo, timeoutMs, maxReintentos, esperaMaximaMs);
        }

        private static string ArmarRuta(Operacion op, IReadOnlyDictionary<string, object?> parametros, int? ambiente)
        {
            var ruta = op.Ruta;
            if (op.Ambiente == UbicacionAmbiente.Ruta)
            {
                // ResolverAmbiente ya lo exige: sin él la ruta perdería un segmento y la API correría en producción.
                if (ambiente is null) throw new ErrorDeConfiguracion(Validacion.MensajeSinAmbiente(op));
                ruta = ruta.Replace("{ambiente}", ambiente.Value == 0 ? "0" : "1");
            }
            foreach (var nombre in op.ParametrosRuta)
            {
                if (nombre == "ambiente" && op.Ambiente == UbicacionAmbiente.Ruta) continue;
                parametros.TryGetValue(nombre, out var valor);
                var texto = Validacion.EsAusente(valor) || Validacion.EsNullDeJson(valor) ? "" : Validacion.ComoTexto(op, nombre, valor!);
                if (texto.Length == 0) throw new ErrorDeConfiguracion(op.Id + ": falta el parámetro de ruta `" + nombre + "`.");
                // El parser de URL resuelve `.` y `..`: cambiarían el endpoint.
                if (texto == "." || texto == "..")
                {
                    throw new ErrorDeConfiguracion(op.Id + ": el parámetro de ruta `" + nombre + "` no puede ser \".\" ni \"..\".");
                }
                ruta = ruta.Replace("{" + nombre + "}", Validacion.CodificarSegmento(op, nombre, texto));
            }
            return ruta;
        }

        /// <summary>
        /// Los requeridos de query, de cabecera y del cuerpo (<see cref="Operacion.Requeridos"/>; los de ruta los exige
        /// <see cref="ArmarRuta"/>): uno ausente, <c>null</c> o de texto vacío (<c>""</c>, como en la ruta; sin recortar
        /// espacios) lanza <see cref="ErrorDeConfiguracion"/>, con el mismo mensaje que la ruta, antes de enviar nada. Lo
        /// usan por igual el diccionario y la capa tipada.
        /// </summary>
        private static void ExigirRequeridos(Operacion op, IReadOnlyDictionary<string, object?> parametros)
        {
            foreach (var nombre in op.Requeridos)
            {
                if (op.ParametrosRuta.Contains(nombre)) continue;
                if (parametros.TryGetValue(nombre, out var valor)
                    && !Validacion.EsAusente(valor) && !Validacion.EsNullDeJson(valor) && !Validacion.EsTextoVacio(valor))
                {
                    continue;
                }
                var lugar = op.ParametrosQuery.Contains(nombre) ? "de query "
                    : op.Cabeceras.ContainsKey(nombre) ? "de cabecera "
                    : op.CamposCuerpo.Contains(nombre) ? "de cuerpo "
                    : "";
                throw new ErrorDeConfiguracion(op.Id + ": falta el parámetro " + lugar + "`" + nombre + "`.");
            }
        }

        private static string ArmarQuery(Operacion op, IReadOnlyDictionary<string, object?> parametros, int? ambiente)
        {
            var pares = new List<KeyValuePair<string, string>>();
            foreach (var nombre in op.ParametrosQuery)
            {
                if (nombre == "ambiente" && op.Ambiente == UbicacionAmbiente.Query) continue;
                if (!parametros.TryGetValue(nombre, out var valor) || Validacion.EsAusente(valor) || Validacion.EsNullDeJson(valor)) continue;
                pares.Add(new KeyValuePair<string, string>(nombre, Validacion.ComoTexto(op, nombre, valor!)));
            }
            if (op.Ambiente == UbicacionAmbiente.Query && ambiente != null)
            {
                pares.Add(new KeyValuePair<string, string>("ambiente", ambiente.Value == 0 ? "0" : "1"));
            }
            foreach (var fija in op.QueryFija)
            {
                pares.RemoveAll(p => p.Key == fija.Key);
                pares.Add(fija);
            }
            return string.Join("&", pares.Select(p =>
                Validacion.CodificarQuery(op, p.Key, p.Key) + "=" + Validacion.CodificarQuery(op, p.Key, p.Value)));
        }

        /// <summary>El cuerpo JSON: las propiedades de la operación que vienen en los parámetros, en su orden.</summary>
        private static string ArmarCuerpo(Operacion op, IReadOnlyDictionary<string, object?> parametros)
        {
            var campos = new HashSet<string>(op.CamposCuerpo, StringComparer.Ordinal);
            using var memoria = new MemoryStream();
            using (var escritor = new Utf8JsonWriter(memoria, OpcionesDeEscritura))
            {
                escritor.WriteStartObject();
                foreach (var parametro in parametros)
                {
                    if (!campos.Contains(parametro.Key) || Validacion.EsAusente(parametro.Value)) continue;
                    escritor.WritePropertyName(parametro.Key);
                    EscribirValor(escritor, parametro.Value!);
                }
                escritor.WriteEndObject();
            }
            return Encoding.UTF8.GetString(memoria.ToArray());
        }

        private static void EscribirValor(Utf8JsonWriter escritor, object valor)
        {
            switch (valor)
            {
                case JsonElement e: e.WriteTo(escritor); break;
                case string s: escritor.WriteStringValue(s); break;
                case bool b: escritor.WriteBooleanValue(b); break;
                case Enum e: escritor.WriteNumberValue(Convert.ToInt64(e, System.Globalization.CultureInfo.InvariantCulture)); break;
                case int n: escritor.WriteNumberValue(n); break;
                case long n: escritor.WriteNumberValue(n); break;
                case double n: escritor.WriteNumberValue(n); break;
                case decimal n: escritor.WriteNumberValue(n); break;
                default: JsonSerializer.Serialize(escritor, valor, valor.GetType(), Json.Opciones); break;
            }
        }

        /// <summary>
        /// Las cabeceras, como <c>Headers.set</c> de Node (la última gana, sin distinguir mayúsculas): Accept y
        /// User-Agent, las del cliente, las de la llamada, los parámetros de cabecera, Content-Type si hay cuerpo y
        /// Authorization.
        /// </summary>
        private static IReadOnlyList<KeyValuePair<string, string>> ArmarCabeceras(
            Operacion op,
            IReadOnlyDictionary<string, object?> parametros,
            OpcionesCliente delCliente,
            OpcionesLlamada? deLaLlamada,
            bool conCuerpo,
            string autorizacion)
        {
            var cabeceras = new List<KeyValuePair<string, string>>();
            void Poner(string nombre, string valor)
            {
                var i = cabeceras.FindIndex(c => string.Equals(c.Key, nombre, StringComparison.OrdinalIgnoreCase));
                var par = new KeyValuePair<string, string>(nombre, valor);
                if (i >= 0) cabeceras[i] = par;
                else cabeceras.Add(par);
            }

            Poner("Accept", "application/json");
            Poner("User-Agent", "enrolamiento-dotnet/" + ClienteEnrolamiento.VERSION);
            foreach (var extra in new[] { delCliente.Cabeceras, deLaLlamada?.Cabeceras })
            {
                if (extra is null) continue;
                foreach (var cabecera in extra)
                {
                    if (cabecera.Value is null) continue;
                    if (!Validacion.EsNombreDeCabecera(cabecera.Key))
                    {
                        throw new ErrorDeConfiguracion(op.Id + ": una de las `Cabeceras` tiene un nombre que no es válido en HTTP.");
                    }
                    Poner(cabecera.Key, Validacion.ComprobarValorDeCabecera(op, "la cabecera `" + cabecera.Key + "`", cabecera.Value));
                }
            }
            foreach (var parametro in op.Cabeceras)
            {
                if (!parametros.TryGetValue(parametro.Key, out var valor) || Validacion.EsAusente(valor)) continue;
                Poner(parametro.Value, Validacion.ComprobarValorDeCabecera(op, "`" + parametro.Key + "` (va en una cabecera)", valor!));
            }
            if (conCuerpo) Poner("Content-Type", "application/json");
            Poner("Authorization", autorizacion);
            return cabeceras;
        }

        /// <summary>Las cabeceras de una respuesta, las del mensaje y las del contenido, por nombre en minúsculas.</summary>
        internal static IReadOnlyDictionary<string, string> LeerCabeceras(HttpResponseMessage respuesta)
        {
            var cabeceras = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            IEnumerable<KeyValuePair<string, IEnumerable<string>>> todas = respuesta.Headers;
            if (respuesta.Content != null) todas = todas.Concat(respuesta.Content.Headers);
            foreach (var cabecera in todas)
            {
                var nombre = cabecera.Key.ToLowerInvariant();
                var valor = string.Join(", ", cabecera.Value);
                cabeceras[nombre] = cabeceras.TryGetValue(nombre, out var anterior) ? anterior + ", " + valor : valor;
            }
            return cabeceras;
        }

        /// <summary>
        /// Una copia de solo lectura de las cabeceras de una respuesta, sin distinguir mayúsculas: lo que guarda un
        /// <see cref="ErrorDeApi"/>, que nadie puede cambiar después.
        /// </summary>
        internal static IReadOnlyDictionary<string, string> CopiarCabeceras(IReadOnlyDictionary<string, string> cabeceras)
        {
            var copia = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var cabecera in cabeceras) copia[cabecera.Key] = cabecera.Value;
            return new ReadOnlyDictionary<string, string>(copia);
        }

        /// <summary>
        /// Devuelve <paramref name="respuesta"/> (un 2xx) si su cuerpo es JSON o viene vacío; si no (una página HTML del
        /// SII o de un intermediario, un JSON cortado), lanza <see cref="ErrorDeCuerpoIlegible"/>. Es el único lugar
        /// donde un 2xx se valida como JSON: la capa tipada deserializa después de pasar por aquí.
        /// </summary>
        internal static RespuestaCruda ExigirJson(Operacion op, RespuestaCruda respuesta)
        {
            if (EsJsonOVacio(respuesta.Cuerpo)) return respuesta;
            throw ErrorDeCuerpoIlegible(op.Id, respuesta);
        }

        /// <summary>
        /// El error de un 2xx cuyo cuerpo el SDK no puede leer: no es JSON o no tiene la forma que espera la operación.
        /// Es un <see cref="ErrorDeApi"/> con el status y un mensaje fijo, sin el cuerpo, que queda en
        /// <see cref="ErrorDeApi.Cuerpo"/>. El mensaje dice que la API respondió con éxito y que la operación pudo
        /// realizarse: quien la repite sin verificar puede duplicar una operación no idempotente (timbrar folios). Nunca
        /// se reintenta: <c>EnviarAsync</c> devuelve o lanza en cuanto llega un 2xx, fuera del ciclo de reintentos. La capa tipada lo usa también cuando la deserialización lanza
        /// <c>JsonException</c>: nunca deja escapar esa excepción.
        /// </summary>
        internal static ErrorDeApi ErrorDeCuerpoIlegible(string operacion, RespuestaCruda respuesta) =>
            new ErrorDeApi(
                operacion,
                respuesta.Status,
                null,
                null,
                "La API respondió con éxito (status 2xx), pero con un cuerpo que el SDK no puede leer: vacío, null o " +
                "distinto del JSON que espera la operación. La operación pudo realizarse: verifique su resultado antes de " +
                "repetirla, porque repetirla podría hacerla dos veces (por ejemplo, timbrar folios otra vez). El SDK no " +
                "la reintenta. El cuerpo recibido está en Cuerpo.",
                null,
                CopiarCabeceras(respuesta.Cabeceras),
                respuesta.Cuerpo);

        /// <summary>
        /// <see langword="true"/> si <paramref name="texto"/> es un solo valor JSON completo, o solo espacios. Lee sin
        /// armar el documento.
        /// </summary>
        private static bool EsJsonOVacio(string texto)
        {
            if (string.IsNullOrWhiteSpace(texto)) return true;
            // Encoding.UTF8 reemplaza un surrogate suelto por U+FFFD, como al leer el cuerpo.
            var lector = new Utf8JsonReader(Encoding.UTF8.GetBytes(texto), new JsonReaderOptions());
            try
            {
                while (lector.Read())
                {
                }
                return lector.BytesConsumed > 0;
            }
            catch (JsonException)
            {
                return false;
            }
        }

        /// <summary>El cuerpo de una respuesta como texto UTF-8, sin BOM, como <c>Response.text()</c>.</summary>
        internal static string LeerTexto(byte[] bytes)
        {
            var desde = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            return Encoding.UTF8.GetString(bytes, desde, bytes.Length - desde);
        }
    }
}
