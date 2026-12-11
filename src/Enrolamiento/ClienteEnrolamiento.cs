using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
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
        /// <summary>
        /// Versión de este paquete, la del ensamblado que corre: no es <c>const</c>, así que una librería compilada
        /// contra otra versión del paquete informa la que está cargada.
        /// </summary>
        public static readonly string VERSION = "0.4.0";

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
            // Los grupos de métodos (cliente.Caf, cliente.Certificaciones.V1, …), en Generated/Grupos.g.cs.
            CrearGrupos();
        }

        private static readonly Random Aleatorio = new Random();

        /// <summary>
        /// La espera entre intentos, en milisegundos, que corta el <see cref="CancellationToken"/> de quien llama. Las
        /// pruebas la sustituyen para no esperar de verdad.
        /// </summary>
        internal Func<int, CancellationToken, Task> Esperar { get; set; } = (ms, ct) => Task.Delay(ms, ct);

        /// <summary>Un número al azar en [0, 1) para el factor de la espera. Las pruebas lo fijan.</summary>
        internal Func<double> Azar { get; set; } = AzarCompartido;

        /// <summary>El <see cref="HttpClient"/> que usa el cliente: el inyectado o el propio.</summary>
        internal HttpClient Http => _http;

        /// <summary>El handler del <see cref="HttpClient"/> propio; <see langword="null"/> con uno inyectado.</summary>
        internal HttpMessageHandler? Handler => _handler;

        /// <summary>
        /// Libera el <see cref="HttpClient"/> propio, nunca el handler compartido ni el
        /// <see cref="OpcionesCliente.HttpClient"/> inyectado. Un pedido en curso con el <see cref="HttpClient"/> propio
        /// termina con <see cref="ErrorDeConexion"/>. Después, cada llamada lanza <see cref="ErrorDeConexion"/> sin
        /// enviar nada (no <see cref="ObjectDisposedException"/>: todo lo que lanza el SDK hereda de
        /// <see cref="EnrolamientoError"/>).
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _liberado, 1) != 0) return;
            if (_httpPropio) _http.Dispose();
        }

        /// <summary>
        /// La entrada por diccionario: valida <paramref name="parametros"/> (nombres del contrato; ruta, query, cabeceras
        /// y cuerpo juntos), arma el pedido y lo envía, con los reintentos de la decisión 4. Devuelve la respuesta de un
        /// 2xx con cuerpo JSON o vacío. Lanza <see cref="ErrorDeConfiguracion"/> sin tocar la red si algo no es válido,
        /// <see cref="ErrorDeConexion"/> si no llega respuesta y el <see cref="ErrorDeApi"/> clasificado si la API
        /// respondió con error o con un 2xx que no es JSON.
        /// </summary>
        /// <param name="operacionId"><c>operationId</c> del contrato.</param>
        /// <param name="parametros">
        /// Valores <see cref="string"/>, enteros, <see cref="bool"/>, <see cref="Ambiente"/> o
        /// <see cref="System.Text.Json.JsonElement"/>. Un valor <see langword="null"/> cuenta como ausente.
        /// </param>
        /// <param name="opciones">Opciones de esta llamada.</param>
        /// <param name="ct">Cancela el pedido y la espera entre intentos; lo cancelado no se reintenta.</param>
        internal async Task<RespuestaCruda> EnviarAsync(
            string operacionId,
            IReadOnlyDictionary<string, object?> parametros,
            OpcionesLlamada? opciones,
            CancellationToken ct)
        {
            if (Volatile.Read(ref _liberado) != 0) throw ErrorDeConexion.ClienteYaLiberado(operacionId);
            if (!Catalogo.Operaciones.TryGetValue(operacionId, out var op))
            {
                throw new ArgumentException("No hay una operación " + operacionId + " en el catálogo.", nameof(operacionId));
            }
            return await EnviarAsync(op, parametros, opciones, ct).ConfigureAwait(false);
        }

        /// <summary>
        /// <see cref="EnviarAsync(string, IReadOnlyDictionary{string, object?}, OpcionesLlamada?, CancellationToken)"/>
        /// con la operación ya resuelta. Las pruebas la usan con operaciones que no están en el catálogo.
        /// </summary>
        internal async Task<RespuestaCruda> EnviarAsync(
            Operacion op,
            IReadOnlyDictionary<string, object?> parametros,
            OpcionesLlamada? opciones,
            CancellationToken ct)
        {
            if (Volatile.Read(ref _liberado) != 0) throw ErrorDeConexion.ClienteYaLiberado(op.Id);
            var pedido = Pedido.Armar(op, parametros, _opciones, opciones, ResolverAutorizacion);
            // Con el token ya cancelado antes del primer intento no sale nada, y el mensaje lo dice; si se cancela entre
            // intentos, lo frena IntentarAsync con el mensaje de lo cancelado en curso (un intento anterior ya salió).
            if (ct.IsCancellationRequested) throw ErrorDeConexion.CanceladoAntesDeEnviar(op.Id, ct);
            for (var intento = 1; ; intento++)
            {
                EnrolamientoError error;
                try
                {
                    var respuesta = await IntentarAsync(op, pedido, ct).ConfigureAwait(false);
                    // Un 2xx terminó: no se reintenta nunca, tampoco si el cuerpo no es JSON (el pedido se ejecutó). La
                    // regla del 2xx va antes de clasificar, y su ErrorDeApi no lo atrapa el catch de abajo: nunca llega
                    // a Reintentos.Decidir.
                    if (respuesta.Status >= 200 && respuesta.Status <= 299) return Pedido.ExigirJson(op, respuesta);
                    error = ClasificadorDeErrores.Clasificar(
                        op.Id, respuesta.Status, Pedido.CopiarCabeceras(respuesta.Cabeceras), respuesta.Cuerpo);
                }
                catch (ErrorDeConexion conexion)
                {
                    error = conexion;
                }
                // Lo que canceló quien llama no se repite, aunque la operación sea idempotente; tampoco con el cliente
                // liberado.
                if (ct.IsCancellationRequested
                    || (error is ErrorDeConexion { Motivo: MotivoDeConexion.Cancelado or MotivoDeConexion.Liberado }))
                {
                    throw Relanzar(error);
                }
                var esperaMs = Reintentos.Decidir(op, error, intento, pedido.MaxReintentos, pedido.EsperaMaximaMs, Azar);
                if (esperaMs is null) throw Relanzar(error);
                await EsperarAntesDeReintentarAsync(op, esperaMs.Value, ct).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// La entrada de los métodos <c>…Async</c> generados: envía por
        /// <see cref="EnviarAsync(string, IReadOnlyDictionary{string, object?}, OpcionesLlamada?, CancellationToken)"/>
        /// (la misma validación que el diccionario) y lee la respuesta como <typeparamref name="T"/>, el tipo de la
        /// respuesta 200 del contrato, anulable (<c>Certificacion?</c>, <c>bool?</c>): un 2xx «sin datos» es
        /// <see langword="null"/>.
        /// </summary>
        internal async Task<T> EnviarTipadoAsync<T>(
            string operacionId,
            IReadOnlyDictionary<string, object?> parametros,
            OpcionesLlamada? opciones,
            CancellationToken ct)
        {
            var respuesta = await EnviarAsync(operacionId, parametros, opciones, ct).ConfigureAwait(false);
            return LeerRespuesta<T>(operacionId, respuesta);
        }

        /// <summary>
        /// Los datos de un 2xx (<see cref="RespuestaCruda.Datos"/>, ya leídos con U3 y U5) como
        /// <typeparamref name="T"/>, con <see cref="Json.Opciones"/>. <typeparamref name="T"/> es anulable (los métodos
        /// generados lo piden así). Un cuerpo «sin datos» (<see cref="Pedido.EsSinDatos"/>) devuelve
        /// <see langword="null"/>, no lanza (sdk-conformance, GUIDELINES §5): el «sin datos» de .NET. Un <c>null</c> de
        /// JSON también es <see langword="null"/>: la capa tipada no los distingue, como Python y PHP. Un JSON que no
        /// tiene la forma de <typeparamref name="T"/> lanza <see cref="Pedido.ErrorDeCuerpoIlegible"/> (un
        /// <see cref="ErrorDeApi"/> con el status y un mensaje fijo), y nunca deja escapar una
        /// <see cref="JsonException"/>. Un surrogate escapado sin pareja ya no llega hasta aquí: U3 lo leyó como U+FFFD.
        /// </summary>
        internal static T LeerRespuesta<T>(string operacionId, RespuestaCruda respuesta)
        {
            if (respuesta.Datos is not JsonElement datos) return default!;
            T? valor;
            try
            {
                valor = JsonSerializer.Deserialize<T>(datos, Json.Opciones);
            }
            catch (Exception causa) when (!(causa is EnrolamientoError))
            {
                throw Pedido.ErrorDeCuerpoIlegible(operacionId, respuesta);
            }
            return valor!;
        }

        /// <summary>
        /// Pone <paramref name="valor"/> en el diccionario de un método generado solo si no es <see langword="null"/>:
        /// una propiedad que el llamador no llenó no existe para el núcleo, como una clave ausente del diccionario.
        /// </summary>
        internal static void Poner(Dictionary<string, object?> valores, string clave, object? valor)
        {
            if (valor != null) valores[clave] = valor;
        }

        /// <summary>
        /// Espera <paramref name="esperaMs"/> antes del intento siguiente. Si quien llama cancela, o el cliente se libera
        /// mientras tanto, lanza <see cref="ErrorDeConexion"/> y no hay otro intento.
        /// </summary>
        private async Task EsperarAntesDeReintentarAsync(Operacion op, int esperaMs, CancellationToken ct)
        {
            try
            {
                await Esperar(esperaMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException causa) when (ct.IsCancellationRequested)
            {
                throw new ErrorDeConexion(op.Id, MotivoDeConexion.Cancelado, causa);
            }
            if (ct.IsCancellationRequested) throw new ErrorDeConexion(op.Id, MotivoDeConexion.Cancelado, null);
            if (Volatile.Read(ref _liberado) != 0) throw new ErrorDeConexion(op.Id, MotivoDeConexion.Liberado, null);
        }

        /// <summary>Un intento: envía el pedido y lee la respuesta. El tiempo de espera cubre también la lectura del cuerpo.</summary>
        private async Task<RespuestaCruda> IntentarAsync(Operacion op, PedidoArmado pedido, CancellationToken ct)
        {
            // Con el token de quien llama ya cancelado no se envía nada. HttpClient no lo garantiza: el de .NET 8 envía y
            // lanza recién al leer la respuesta (la operación pudo ejecutarse), y el de .NET Framework devuelve la
            // respuesta si el handler no mira el token.
            if (ct.IsCancellationRequested)
            {
                throw new ErrorDeConexion(op.Id, MotivoDeConexion.Cancelado, new OperationCanceledException(ct));
            }
            using var mensaje = pedido.CrearMensaje();
            // El tiempo de espera de este intento, enlazado al token de quien llama.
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
                throw new ErrorDeConexion(op.Id, Motivo(causa, ct), causa);
            }
        }

        /// <summary>
        /// Por qué falló un intento sin respuesta. Quien llama canceló: cancelado. Se liberó el <see cref="HttpClient"/>
        /// propio, que corta lo que está en curso: liberado. Cualquier otra cancelación es un tiempo agotado, el del SDK
        /// o el <c>Timeout</c> del <see cref="HttpClient"/> inyectado. Lo demás es la red.
        /// </summary>
        private MotivoDeConexion Motivo(Exception causa, CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return MotivoDeConexion.Cancelado;
            if (_httpPropio && Volatile.Read(ref _liberado) != 0) return MotivoDeConexion.Liberado;
            return causa is OperationCanceledException ? MotivoDeConexion.TiempoAgotado : MotivoDeConexion.Red;
        }

        /// <summary>Relanza un error ya lanzado sin perder su traza; uno recién creado sale igual.</summary>
        private static Exception Relanzar(EnrolamientoError error)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
            return error;
        }

        private static double AzarCompartido()
        {
            lock (Aleatorio) return Aleatorio.NextDouble();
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
            return CrearSocketsHttpHandlerPorReflexion() ?? new HttpClientHandler();
#endif
        }

#if !NET5_0_OR_GREATER
        /// <summary>
        /// El destino <c>netstandard2.0</c> corriendo en .NET 5 o posterior (o en .NET Core 3.1, que también lo carga): un
        /// <c>SocketsHttpHandler</c> con los valores de cabecera en Latin-1 (sdk-conformance, GUIDELINES §11), como el
        /// destino <c>net8.0</c>. Sin él, <see cref="HttpClientHandler"/> rechaza todo carácter fuera de ASCII («Request
        /// headers must contain only ASCII characters»). Se arma por reflexión porque <c>netstandard2.0</c> no ve el
        /// tipo. En .NET Framework no existe y se usa <see cref="HttpClientHandler"/>, que ya escribe Latin-1.
        /// <see langword="null"/> si el runtime no tiene <c>RequestHeaderEncodingSelector</c>.
        /// </summary>
        private static HttpMessageHandler? CrearSocketsHttpHandlerPorReflexion()
        {
            try
            {
                var tipo = typeof(HttpClientHandler).Assembly.GetType("System.Net.Http.SocketsHttpHandler", false);
                var selector = tipo?.GetProperty("RequestHeaderEncodingSelector");
                if (tipo is null || selector is null) return null;
                var handler = (HttpMessageHandler)Activator.CreateInstance(tipo)!;
                var latin1 = typeof(ClienteEnrolamiento).GetMethod(nameof(Latin1), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
                selector.SetValue(handler, Delegate.CreateDelegate(selector.PropertyType, latin1));
                tipo.GetProperty("PooledConnectionLifetime")?.SetValue(handler, TimeSpan.FromMinutes(2));
                return handler;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>La codificación de un valor de cabecera: Latin-1 (la validación rechaza lo que está sobre U+00FF).</summary>
        private static Encoding Latin1(string nombre, HttpRequestMessage pedido) => Encoding.GetEncoding(28591);
#endif
    }
}
