using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Enrolamiento
{
    /// <summary>
    /// Cliente de la API de Enrolamiento. Créelo una vez y reúselo. Sin <see cref="OpcionesCliente.HttpClient"/>, todos
    /// los clientes comparten un mismo handler HTTP.
    /// </summary>
    public sealed partial class ClienteEnrolamiento : IDisposable
    {
        /// <summary>Versión de este paquete.</summary>
        public const string VERSION = "0.1.0";

        /// <summary>
        /// URL del sandbox, para pasar como <c>UrlBase</c> y probar el SDK sin cuenta. Responde los ejemplos del
        /// contrato, sin estado, y acepta cualquier credencial Basic bien formada; nunca devuelve datos reales.
        /// </summary>
        public const string URL_DEL_SANDBOX = "https://sandbox.enrolamiento.cl";

        private const string VariableUsuario = "ENROLAMIENTO_USUARIO";
        private const string VariableApikey = "ENROLAMIENTO_APIKEY";

        /// <summary>
        /// El handler de los clientes sin <see cref="OpcionesCliente.HttpClient"/>, compartido por todos y nunca
        /// liberado: así crear muchos clientes no agota los sockets.
        /// </summary>
        internal static readonly HttpMessageHandler HandlerCompartido = CrearHandlerCompartido();

        private readonly OpcionesCliente _opciones;
        private readonly HttpClient _http;
        private readonly bool _httpPropio;

        /// <summary>El handler sobre el que se creó el <see cref="HttpClient"/> propio; <see langword="null"/> con uno inyectado.</summary>
        private readonly HttpMessageHandler? _handler;
        private string? _autorizacion;
        private int _liberado;

        /// <summary>Crea el cliente. Las opciones se copian: cambiarlas después no lo afecta.</summary>
        /// <param name="opciones">
        /// Credenciales, ambiente, URL base, tiempos, cabeceras y <see cref="System.Net.Http.HttpClient"/>. Sin
        /// credenciales, se leen del entorno en el primer pedido.
        /// </param>
        public ClienteEnrolamiento(OpcionesCliente? opciones = null)
        {
            opciones ??= new OpcionesCliente();
            _opciones = new OpcionesCliente
            {
                Usuario = opciones.Usuario,
                Apikey = opciones.Apikey,
                Ambiente = opciones.Ambiente,
                UrlBase = opciones.UrlBase,
                TimeoutMs = opciones.TimeoutMs,
                MaxReintentos = opciones.MaxReintentos,
                EsperaMaximaMs = opciones.EsperaMaximaMs,
                Cabeceras = opciones.Cabeceras is null ? null : new Dictionary<string, string>(opciones.Cabeceras),
            };
            if (opciones.HttpClient != null)
            {
                _http = opciones.HttpClient;
            }
            else
            {
                // El tiempo de espera lo maneja el SDK, por intento.
                // disposeHandler: false — liberar este cliente no puede romper a los demás, que comparten el handler.
                _handler = HandlerCompartido;
                _http = new HttpClient(_handler, disposeHandler: false) { Timeout = Timeout.InfiniteTimeSpan };
                _httpPropio = true;
            }
        }

        /// <summary>El <see cref="HttpClient"/> que usa el cliente: el inyectado o el propio.</summary>
        internal HttpClient Http => _http;

        /// <summary>El handler del <see cref="HttpClient"/> propio; <see langword="null"/> con uno inyectado.</summary>
        internal HttpMessageHandler? Handler => _handler;

        /// <summary>
        /// Libera el <see cref="HttpClient"/> propio, nunca el handler compartido ni el
        /// <see cref="OpcionesCliente.HttpClient"/> inyectado. Después, el cliente lanza
        /// <see cref="ObjectDisposedException"/>.
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _liberado, 1) != 0) return;
            if (_httpPropio) _http.Dispose();
        }

        /// <summary>
        /// La entrada por diccionario: valida <paramref name="parametros"/> (nombres del contrato; ruta, query, cabeceras
        /// y cuerpo juntos), arma el pedido y lo envía. Lanza <see cref="ErrorDeConfiguracion"/> sin tocar la red si algo
        /// no es válido, y <see cref="ErrorDeConexion"/> si no llega respuesta.
        /// </summary>
        /// <param name="operacionId"><c>operationId</c> del contrato.</param>
        /// <param name="parametros">
        /// Valores <see cref="string"/>, enteros, <see cref="bool"/>, <see cref="Ambiente"/> o
        /// <see cref="System.Text.Json.JsonElement"/>. Un valor <see langword="null"/> cuenta como ausente.
        /// </param>
        /// <param name="opciones">Opciones de esta llamada.</param>
        /// <param name="ct">Cancela el pedido.</param>
        internal async Task<RespuestaCruda> EnviarAsync(
            string operacionId,
            IReadOnlyDictionary<string, object?> parametros,
            OpcionesLlamada? opciones,
            CancellationToken ct)
        {
            if (Volatile.Read(ref _liberado) != 0) throw new ObjectDisposedException(nameof(ClienteEnrolamiento));
            if (!Catalogo.Operaciones.TryGetValue(operacionId, out var op))
            {
                throw new ArgumentException("No hay una operación " + operacionId + " en el catálogo.", nameof(operacionId));
            }
            var pedido = Pedido.Armar(op, parametros, _opciones, opciones, ResolverAutorizacion);
            return await IntentarAsync(op, pedido, ct).ConfigureAwait(false);
        }

        /// <summary>Un intento: envía el pedido y lee la respuesta. El tiempo de espera cubre también la lectura del cuerpo.</summary>
        private async Task<RespuestaCruda> IntentarAsync(Operacion op, PedidoArmado pedido, CancellationToken ct)
        {
            using var mensaje = pedido.CrearMensaje();
            using var tiempo = CancellationTokenSource.CreateLinkedTokenSource(ct);
            tiempo.CancelAfter(pedido.TimeoutMs);
            try
            {
                using var respuesta = await _http.SendAsync(mensaje, HttpCompletionOption.ResponseContentRead, tiempo.Token)
                    .ConfigureAwait(false);
#if NET5_0_OR_GREATER
                var bytes = await respuesta.Content.ReadAsByteArrayAsync(tiempo.Token).ConfigureAwait(false);
#else
                // En .NET Framework una respuesta puede venir sin Content.
                var bytes = respuesta.Content is null
                    ? Array.Empty<byte>()
                    : await respuesta.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
#endif
                return new RespuestaCruda((int)respuesta.StatusCode, Pedido.LeerCabeceras(respuesta), Pedido.LeerTexto(bytes));
            }
            catch (Exception causa) when (!(causa is EnrolamientoError))
            {
                // Una cancelación que no pidió el llamador es un tiempo agotado: el del SDK o el del HttpClient inyectado.
                var tiempoAgotado = causa is OperationCanceledException && !ct.IsCancellationRequested;
                throw new ErrorDeConexion(op.Id, tiempoAgotado, causa);
            }
        }

        /// <summary>
        /// La cabecera <c>Authorization</c> (decisión 8). Se resuelve en el primer pedido, no al crear el cliente: el
        /// paquete se usa sin entorno hasta entonces.
        /// </summary>
        private string ResolverAutorizacion()
        {
            var autorizacion = _autorizacion;
            if (autorizacion != null) return autorizacion;
            var usuario = _opciones.Usuario ?? Environment.GetEnvironmentVariable(VariableUsuario);
            var apikey = _opciones.Apikey ?? Environment.GetEnvironmentVariable(VariableApikey);
            if (string.IsNullOrEmpty(usuario) || string.IsNullOrEmpty(apikey))
            {
                throw new ErrorDeConfiguracion(
                    "Faltan las credenciales de la API: páselas como `Usuario` y `Apikey` al crear el cliente, " +
                    "o defina " + VariableUsuario + " y " + VariableApikey + " en el entorno.");
            }
            autorizacion = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(usuario + ":" + apikey));
            _autorizacion = autorizacion;
            return autorizacion;
        }

        private static HttpMessageHandler CrearHandlerCompartido()
        {
#if NET5_0_OR_GREATER
            return new SocketsHttpHandler
            {
                // Renueva las conexiones para seguir los cambios de DNS.
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                // Los valores de cabecera admiten Latin-1, como en Node (la validación rechaza lo que está sobre U+00FF).
                RequestHeaderEncodingSelector = (_, _) => Encoding.Latin1,
            };
#else
            return new HttpClientHandler();
#endif
        }
    }
}
