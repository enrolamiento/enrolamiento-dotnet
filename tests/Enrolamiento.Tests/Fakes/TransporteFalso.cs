using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Enrolamiento.Tests.Fakes
{
    /// <summary>
    /// Un <see cref="HttpMessageHandler"/> que no toca la red: registra cada pedido y responde, en orden, la secuencia
    /// programada. Una «falla de red» lanza <see cref="HttpRequestException"/>. Si el SDK pide más respuestas que las
    /// programadas, lanza <see cref="InvalidOperationException"/> (la prueba falla).
    /// </summary>
    internal sealed class TransporteFalso : HttpMessageHandler
    {
        private readonly Queue<Respuesta> _respuestas;
        private readonly List<PedidoRegistrado> _pedidos = new List<PedidoRegistrado>();

        public TransporteFalso(params Respuesta[] respuestas)
        {
            _respuestas = new Queue<Respuesta>(respuestas);
        }

        /// <summary>Un transporte que responde <c>200</c> con <c>{}</c> a un solo pedido.</summary>
        public static TransporteFalso Ok() => new TransporteFalso(Respuesta.Json(200, "{}"));

        public IReadOnlyList<PedidoRegistrado> Pedidos
        {
            get { lock (_pedidos) return _pedidos.ToList(); }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var cabeceras = new List<KeyValuePair<string, string>>();
            // Como va en el pedido: HttpClient separa con un espacio los productos del User-Agent, y con una coma los
            // valores de las demás cabeceras.
            foreach (var cabecera in request.Headers)
            {
                var separador = string.Equals(cabecera.Key, "User-Agent", StringComparison.OrdinalIgnoreCase) ? " " : ", ";
                cabeceras.Add(new KeyValuePair<string, string>(cabecera.Key, string.Join(separador, cabecera.Value)));
            }
            string? cuerpo = null;
            if (request.Content != null)
            {
                foreach (var cabecera in request.Content.Headers) cabeceras.Add(new KeyValuePair<string, string>(cabecera.Key, string.Join(", ", cabecera.Value)));
                cuerpo = Encoding.UTF8.GetString(await request.Content.ReadAsByteArrayAsync());
            }
            Respuesta respuesta;
            lock (_pedidos)
            {
                _pedidos.Add(new PedidoRegistrado(request.Method.Method, request.RequestUri!, cabeceras, cuerpo));
                if (_respuestas.Count == 0) throw new InvalidOperationException("El SDK pidió más respuestas que las programadas.");
                respuesta = _respuestas.Dequeue();
            }
            if (respuesta.Red) throw new HttpRequestException("Falla de red simulada.");
            if (respuesta.Colgada)
            {
                // Nunca responde: solo termina cuando se cancela el token, que es el del HttpClient (lo cancelan su
                // Timeout y CancelPendingRequests, el tiempo por intento del SDK o el token de quien llama). Ninguna
                // respuesta compite con la cancelación, así que el resultado no depende de cuánto tarde la máquina.
                respuesta.AlLlegar?.Invoke();
                await Task.Delay(-1, cancellationToken);
            }
            var mensaje = new HttpResponseMessage((HttpStatusCode)respuesta.Status)
            {
                Content = new ByteArrayContent(respuesta.Bytes ?? Encoding.UTF8.GetBytes(respuesta.Cuerpo)),
                RequestMessage = request,
            };
            foreach (var cabecera in respuesta.Cabeceras)
            {
                if (!mensaje.Headers.TryAddWithoutValidation(cabecera.Key, cabecera.Value))
                {
                    mensaje.Content.Headers.TryAddWithoutValidation(cabecera.Key, cabecera.Value);
                }
            }
            return mensaje;
        }

        /// <summary>Una respuesta programada.</summary>
        internal sealed class Respuesta
        {
            private Respuesta(bool red, int status, IReadOnlyDictionary<string, string> cabeceras, string cuerpo,
                bool colgada = false, Action? alLlegar = null, byte[]? bytes = null)
            {
                Bytes = bytes;
                Red = red;
                Status = status;
                Cabeceras = cabeceras;
                Cuerpo = cuerpo;
                Colgada = colgada;
                AlLlegar = alLlegar;
            }

            public bool Red { get; }

            /// <summary>No responde nunca: el pedido queda en curso hasta que se cancela.</summary>
            public bool Colgada { get; }

            /// <summary>Lo que hace el transporte de una respuesta colgada al recibir el pedido (p. ej. cancelarlo).</summary>
            public Action? AlLlegar { get; }
            public int Status { get; }
            public IReadOnlyDictionary<string, string> Cabeceras { get; }
            public string Cuerpo { get; }

            /// <summary>Los bytes exactos del cuerpo, si la respuesta se armó con <see cref="ConBytes"/>.</summary>
            public byte[]? Bytes { get; }

            public static Respuesta Con(int status, string cuerpo, IReadOnlyDictionary<string, string>? cabeceras = null) =>
                new Respuesta(false, status, cabeceras ?? new Dictionary<string, string>(), cuerpo);

            /// <summary>
            /// Una respuesta con los bytes exactos del cuerpo, sin pasar por un <see cref="string"/>: así llega un byte
            /// que no es UTF-8 válido.
            /// </summary>
            public static Respuesta ConBytes(int status, byte[] bytes, IReadOnlyDictionary<string, string>? cabeceras = null) =>
                new Respuesta(false, status, cabeceras ?? new Dictionary<string, string>(), "", bytes: bytes);

            public static Respuesta Json(int status, string cuerpo) =>
                Con(status, cuerpo, new Dictionary<string, string> { ["Content-Type"] = "application/json" });

            /// <summary>
            /// Una respuesta que no llega nunca. Al recibir el pedido, el transporte corre <paramref name="alLlegar"/>:
            /// así una prueba cancela en el momento exacto en que el pedido está en curso, sin temporizadores.
            /// </summary>
            public static Respuesta Colgar(Action? alLlegar = null) =>
                new Respuesta(false, 0, new Dictionary<string, string>(), "", colgada: true, alLlegar: alLlegar);

            /// <summary>Falla de red: no hay respuesta.</summary>
            public static Respuesta FallaDeRed() => new Respuesta(true, 0, new Dictionary<string, string>(), "");
        }
    }

    /// <summary>Lo que el SDK envió en un pedido.</summary>
    internal sealed class PedidoRegistrado
    {
        public PedidoRegistrado(string metodo, Uri uri, IReadOnlyList<KeyValuePair<string, string>> cabeceras, string? cuerpo)
        {
            Metodo = metodo;
            Uri = uri;
            Cabeceras = cabeceras;
            Cuerpo = cuerpo;
        }

        public string Metodo { get; }

        /// <summary>La URL tal como la armó el SDK.</summary>
        public Uri Uri { get; }

        /// <summary>Las cabeceras del pedido y las de su contenido, con el nombre como lo dejó el SDK.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Cabeceras { get; }

        /// <summary>El cuerpo como texto UTF-8, o <see langword="null"/> si no hubo cuerpo.</summary>
        public string? Cuerpo { get; }

        /// <summary>El texto de la URL que armó el SDK, sin normalizar.</summary>
        public string Url => Uri.OriginalString;

        /// <summary>La ruta ya codificada, como <c>url.pathname</c>.</summary>
        public string Ruta
        {
            get
            {
                var texto = Url;
                var inicio = texto.IndexOf('/', texto.IndexOf("://", StringComparison.Ordinal) + 3);
                var fin = texto.IndexOfAny(new[] { '?', '#' }, inicio);
                return fin < 0 ? texto.Substring(inicio) : texto.Substring(inicio, fin - inicio);
            }
        }

        /// <summary>
        /// La query decodificada como la lee <c>URLSearchParams</c> (<c>+</c> es un espacio). Una clave repetida lanza:
        /// el SDK nunca envía dos veces el mismo parámetro.
        /// </summary>
        public IReadOnlyDictionary<string, string> Query
        {
            get
            {
                var resultado = new Dictionary<string, string>(StringComparer.Ordinal);
                var texto = Url;
                var inicio = texto.IndexOf('?');
                if (inicio < 0) return resultado;
                foreach (var par in texto.Substring(inicio + 1).Split('&'))
                {
                    if (par.Length == 0) continue;
                    var igual = par.IndexOf('=');
                    var nombre = igual < 0 ? par : par.Substring(0, igual);
                    var valor = igual < 0 ? "" : par.Substring(igual + 1);
                    var clave = Decodificar(nombre);
                    if (resultado.ContainsKey(clave)) throw new InvalidOperationException("La query repite el parámetro `" + clave + "`.");
                    resultado[clave] = Decodificar(valor);
                }
                return resultado;
            }
        }

        /// <summary>El valor de una cabecera, sin distinguir mayúsculas; <see langword="null"/> si no está.</summary>
        public string? Cabecera(string nombre) =>
            Cabeceras.Where(c => c.Key.Equals(nombre, StringComparison.OrdinalIgnoreCase)).Select(c => c.Value).FirstOrDefault();

        private static string Decodificar(string texto) => Uri.UnescapeDataString(texto.Replace('+', ' '));
    }
}
