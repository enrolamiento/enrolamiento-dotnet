# Registro de cambios

Todos los cambios relevantes de este paquete se anotan aquí. El formato sigue
[Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/) y las versiones siguen
[Versionado Semántico](https://semver.org/lang/es/).

## Sin publicar

## 0.6.0 - 2026-12-16

Generada de la versión **1.23.0** del contrato OpenAPI de la API de Enrolamiento (la 0.5.1, de la 1.21.1). Incluye
también el texto de la 1.21.2. Los mismos métodos, tipos y parámetros que la 0.5.1.

### Agregado

- El código `AUT_TIPO_DOCUMENTO_DENEGADO` de `Caf.DescargarAsync` (contrato 1.23.0): el SII no tiene habilitado ese
  tipo de documento para la empresa. Llega como `ErrorDeNegocio`, con `Reintentable` en `"no"`: no lo repita, la
  empresa tiene que revisarlo en el SII. Hasta la API anterior, ese caso llegaba como `UKN`.

### Cambiado

- `Caf.AnulacionMasivaAnularAsync` (contrato 1.23.0): cuando falla la conexión con el SII, llega el código de esa
  falla (`CNX_HTTP_ERROR_CLOSED`, `CNX_HTTP_ERROR_TIMEOUT`, `CNX_HTTP_ERROR_SSLTLS`, `CNX_HTTP_ERROR_REMOTE` o
  `CNX_HTTP_ERROR_500`), con `Reintentable` en `"si"`, en vez de `UKN`. El SDK **no lo reintenta solo**, porque la
  anulación es irreversible y pudo haberse hecho antes del corte: vuelva a listar los folios con
  `Caf.AnulacionMasivaListarAsync` antes de repetirla.
- El contrato dice ahora el origen de cada código de error (plataforma, SII, cliente o indeterminado), en la guía de
  errores de la documentación (contrato 1.22.0). No viaja en la respuesta ni cambia el SDK.

## 0.5.1 - 2026-12-13

Generada de la versión **1.21.1** del contrato OpenAPI de la API de Enrolamiento (la 0.5.0, de la 1.21.0). Sin
cambios en la API del SDK: los mismos tipos, métodos y parámetros que la 0.5.0.

### Cambiado

- El parámetro `rut` de `Portabilidad.EstadoAsync` (`PortabilidadEstadoParametros.rut`, `GET /v1/portabilidad/estado`)
  trae en el contrato el ejemplo `11111111-1`, y los ejemplos de código de esa operación en la referencia de la API
  ahora lo pasan. `ClienteEnrolamiento.VERSION_DEL_CONTRATO` es `"1.21.1"`.
- `rut` sigue figurando como opcional en el contrato, así que el SDK no lo exige antes de enviar, pero la operación
  lo necesita: sin él, o con un RUT inválido, la API responde `ErrorDeNegocio` con `Codigo` `ERROR_GENERAL`. Páselo
  siempre.

## 0.5.0 - 2026-12-13

Generada de la versión **1.21.0** del contrato OpenAPI de la API de Enrolamiento (la 0.4.0, de la 1.20.0).

### Agregado

- `Portabilidad.EstadoAsync` (contrato 1.21.0, `GET /v1/portabilidad/estado`): en qué va la portabilidad de una
  empresa, lo mismo que le muestra el widget, con o sin el widget abierto. Recibe el RUT en
  `PortabilidadEstadoParametros.rut` y devuelve `EstadoDePortabilidad?`: `paso`, `pantalla`, `etapas`, `accion`,
  `avance` (en qué va la copia de los documentos desde el SII, mientras `pantalla` es `respaldando`), `finalizada`,
  `resolucion`, `resumen`, `siguiente_consulta_en` y `actualizado`, con los nombres del contrato. Los objetos
  anidados son las clases `EstadoDePortabilidadAccion`, `EstadoDePortabilidadAvance`,
  `EstadoDePortabilidadEtapasElemento`, `EstadoDePortabilidadResolucion` y `EstadoDePortabilidadResumen`. Solo lee:
  el SDK la reintenta sola ante el rate limit y `FUNCION_NO_VERIFICABLE`. Vuelva a consultar pasados los segundos de
  `siguiente_consulta_en` (`0`: no hace falta); para activar algo, espere el webhook. Un RUT que su cuenta no tiene
  en portabilidad responde con el estado inicial, no con un error.
- El contrato no marca `rut` como requerido, así que el SDK no lo exige: sin él, o con un RUT inválido, la API
  responde `ErrorDeNegocio` con `Codigo` `ERROR_GENERAL`. Con el widget apagado en el servidor, la respuesta es un
  404 sin cuerpo (`ErrorDeNegocio` sin `Codigo`, con `Status` 404): no lo reintente.

## 0.4.0 - 2026-12-11

Generada de la versión **1.20.0** del contrato OpenAPI de la API de Enrolamiento (la 0.3.0, de la 1.19.0).

### Agregado

- El código `SII_TIMBRAJE_NO_DISPONIBLE` de `Caf.DescargarAsync` (contrato 1.20.0): el SII no pudo completar la
  solicitud de timbraje, con su página «No ha sido posible completar su solicitud. Inténtelo más tarde» o con la
  página de la solicitud incompleta. Llega como `ErrorDeNegocio` con su `Codigo` y `Reintentable` en `"si"`. El SDK
  no lo reintenta solo, porque `Caf.DescargarAsync` nunca se repite sin que usted lo decida: espere los segundos de
  `Retry-After` (en `Cabeceras`) y repita, con espera creciente. El mensaje trae el código que el SII pide informar a
  su Mesa de Ayuda, si la página lo trae. Hasta la API anterior, ese caso llegaba como `UKN`.
- El código `AUT_FOLIOS_SUFICIENTES` de `Caf.DescargarAsync` (contrato 1.20.0): el SII no autoriza timbrar más
  folios de ese tipo porque la empresa tiene folios suficientes sin usar. Llega como `ErrorDeNegocio`, con
  `Reintentable` en `"no"`: no lo repita. Hasta la API anterior, ese caso llegaba como `AUT_DOCTYPE_NOT_AUTHORIZED`.

### Cambiado

- El destino `netstandard2.0` depende de `System.Text.Json` 10.0.16 (antes 10.0.15), que corrige dos denegaciones de
  servicio de severidad alta (CVE-2026-128145 y CVE-2026-136570). Si mantiene a mano los *binding redirects*, los de
  `System.Text.Json` y `System.Text.Encodings.Web` pasan a `10.0.0.16` (ver el README).

## 0.3.0 - 2026-12-10

Las conductas que fijan las pautas comunes de los SDK oficiales con los vectores `vectors-v4`
([GUIDELINES.md](https://github.com/enrolamiento/sdk-conformance/blob/vectors-v4/GUIDELINES.md)), iguales en todos los
SDK.

### Cambiado

- **Un 2xx «sin datos» devuelve `null` en los métodos tipados, no lanza.** Un cuerpo vacío, con solo blanco de JSON o
  con solo un BOM, y también el JSON `null`, dan `null` en todo método `…Async`, aunque la operación declare una
  respuesta. Por eso cada método devuelve ahora un tipo anulable: `Task<Certificacion?>`, `Task<string?>`,
  `Task<IReadOnlyList<Certificacion>?>`, y `Task<bool?>` y `Task<int?>` donde antes era `Task<bool>` y `Task<int>`
  (los 10 métodos que devuelven un booleano y `Caf.OlvidarMemoriaAsync`). Un código que hace
  `bool ok = await cliente.Caf.AnularAsync(…)` deja de compilar: use `bool? ok` y decida qué hacer con `null`. Hasta
  la 0.2.0 los dos casos lanzaban `ErrorDeApi` con el texto propio «el SDK no puede leer»; ese texto queda para un
  JSON que no tiene la forma de la respuesta, y ya no dice «vacío, null o». La entrada por diccionario no cambia.
  Sección 5 de las pautas.
- **El `User-Agent` de `Cabeceras` ya no reemplaza el del SDK**: va detrás, separado por un espacio
  (`enrolamiento-dotnet/<VERSION> mi-erp/2.3`), sin el espacio ni los tabuladores de los extremos; vacío, no agrega
  nada. El de `OpcionesLlamada.Cabeceras` gana al de `OpcionesCliente.Cabeceras`, sin importar las mayúsculas del
  nombre. Hasta la 0.2.0 lo reemplazaba. Sección 11 de las pautas.
- **El `null` de JSON es un valor ausente en una cabecera y en `ambiente`**, en la entrada por diccionario. Un
  parámetro de cabecera con un `JsonElement` `null` (`["consultarSii"] = null` leído de un JSON) no se envía; hasta la
  0.2.0 lanzaba `ErrorDeConfiguracion`. Un `ambiente` así toma el de `OpcionesCliente.Ambiente` o, si no hay, lanza el
  `ErrorDeConfiguracion` de siempre por falta de ambiente; hasta la 0.2.0 lanzaba por un valor que no es 0 ni 1. En la
  query ya era así; en el cuerpo, `null` sigue yendo como `null`, y una clave desconocida en `null` sigue siendo un
  error. Sección 3 de las pautas, «Ausente y nulo».
- **`Webhooks.Verificar` lee la fecha con las reglas del calendario, y acepta un desfase hasta `±23:59`.** Rechaza el
  30 de febrero, el 29 de febrero de un año que no es bisiesto, el 31 de noviembre, las `24:00`, el minuto 60 o un
  desfase de 24 horas; hasta la 0.2.0 también los rechazaba, pero además rechazaba un desfase de más de 14 horas
  (`+23:59`), que la guía acepta. De la fracción de segundo cuentan los milisegundos. Sección 7 de las pautas.
- **`Webhooks.Verificar` rechaza un surrogate escapado sin pareja en cualquier parte del cuerpo** (`"\ud800"` en un
  valor, en una clave, también en una clave repetida que pierde), con `ErrorDeFirma`. Hasta la 0.2.0 lo rechazaba solo
  en `evento`. Un par válido y `"\\ud800"` (la barra escapada) no cambian. **Con una clave repetida gana la última,
  entera**, también en `Cuerpo`, que ya no trae las dos. Sección 7 de las pautas.
- **Un carácter de U+0080 a U+00FF en un valor de cabecera sale como un byte en Latin-1** (`ñ` es 0xF1), también con
  el destino `netstandard2.0` cuando corre en .NET Core 3.1 o .NET 5 y posteriores: su handler compartido es ahora un
  `SocketsHttpHandler` con los valores en Latin-1, como el de `net8.0`. Hasta la 0.2.0 ese destino, en esos runtimes,
  lanzaba `ErrorDeConexion` («Request headers must contain only ASCII characters») sin enviar el pedido. En `net8.0` y
  en .NET Framework no cambia: ya salía en Latin-1. Con un `HttpClient` propio (`OpcionesCliente.HttpClient`), la
  codificación es la de su handler. Sección 11 de las pautas.

### Repositorio

- El ejecutor de conformidad lee el formato 2 de `parametros.json` (las `cabeceras` de las opciones,
  `queryCodificada` y `userAgentDelIntegrador`) y el formato 3 de `reintentos.json` (`sinDatos`, que comprueba también
  en el método tipado), y compara la query sin decodificar y el `User-Agent`. La CI lo corre contra la
  etiqueta `vectors-v4` de sdk-conformance.
- `src/Enrolamiento/CompatibilitySuppressions.xml` deja pasar en `dotnet pack` el cambio de `Task<bool>` y
  `Task<int>` a `Task<bool?>` y `Task<int?>` frente a la 0.2.0. Se borra cuando `PackageValidationBaselineVersion` ya
  es una versión publicada con el cambio.

## 0.2.0 - 2026-12-09

### Cambiado

- **Un surrogate escapado sin pareja se lee como U+FFFD.** En un texto o una clave del JSON, cada `\uD800`–`\uDFFF`
  sin pareja es un U+FFFD: `{"Comentario":"a\ud800b"}` da `a�b`. Un par alto y bajo (`\ud83d\ude00`) sigue siendo su
  carácter, y `"\\ud800"` (la barra escapada) sigue siendo el texto literal `\ud800`. Antes, en la capa tipada, un
  2xx así era `ErrorDeApi` con el texto propio «el SDK no puede leer» si el método leía ese campo (y éxito si no lo
  leía); ahora es éxito. En el `Message` de `ErrorDeFramework` (y en el de un 401) quedaba la secuencia de escape
  tal cual (`a\ud800b`); ahora es `a�b`. Nunca vuelve error un éxito ni cambia la familia de un error: un escape
  cortado (`\ud80`) sigue sin ser JSON.
- **Un U+FFFD por subparte maximal, en todos los runtimes.** El cuerpo se decodifica con un decodificador UTF-8
  propio (Unicode, capítulo 3, tabla 3-7), el mismo en `net8.0` y en `netstandard2.0`: en .NET Framework ya no
  depende del `UTF8Encoding` del framework, que no garantiza esa regla. `C0 AF` son dos U+FFFD, `E2 82` (un `€`
  cortado) uno y `ED A0 80` tres. El `charset` del `Content-Type` sigue sin contar: siempre UTF-8.
- **Con una clave repetida gana la última, entera**, en el lugar de la primera: `{"a":{"b":1},"a":{"c":2}}` se lee
  como `{"a":{"c":2}}`, también en el `Message` del framework. Ya era lo que hacía `System.Text.Json` con los
  modelos; ahora no depende de su versión, y vale también cuando dos claves quedan iguales tras cambiar sus
  surrogates por U+FFFD.

El texto propio «el SDK no puede leer» (`La API respondió con éxito (status 2xx), pero con un cuerpo que el SDK no
puede leer: …`) queda solo para lo que no cambió: un 2xx «sin datos», un `null` o un JSON que no tiene la forma de la
respuesta, donde el método promete un valor. `NaN`, `Infinity` y `-Infinity` siguen sin ser JSON («2xx no JSON»).

Las reglas son U1 a U5, «Unicode mal formado», en la sección 5 de las pautas de
[enrolamiento/sdk-conformance](https://github.com/enrolamiento/sdk-conformance/blob/vectors-v3/GUIDELINES.md). Las
pruebas de conformidad corren con los vectores `vectors-v3`, que suman los casos de bytes (`cuerpoBase64`), los
datos devueltos (`esperado.datos`) y el corpus de UTF-8.

## 0.1.1 - 2026-12-06

### Cambiado

- **`Mensaje` nunca trae HTML.** Si el texto que iba a quedar en `Mensaje` es HTML o XML, en su lugar va un texto
  fijo: `El mensaje del error viene en HTML y no se muestra aquí; la respuesta completa está en el error.` si la API
  lo escribió (con código, o en el `Message` de `ErrorDeFramework`), y `La API respondió con una página HTML y no con
  un error de la API; puede venir de un intermediario, como un firewall o un proxy.` en un `ErrorDeNegocio` sin
  código. El 409 sin código y el 401 usan su texto por omisión de siempre, y el 504 sin código no cambia. El HTML
  sigue entero en `Cuerpo`.
- **Un 2xx cuyo cuerpo no es JSON tiene el mensaje común a todos los SDK:** `La API respondió con éxito (status 2xx),
  pero con un cuerpo que no es JSON. La operación pudo realizarse: verifique su resultado antes de repetirla, porque
  repetirla podría hacerla dos veces (por ejemplo, timbrar folios otra vez). El SDK no la reintenta. La respuesta
  completa está en el error.` Sigue siendo `ErrorDeApi`, la clase base, con el `Status` 2xx recibido, `Codigo`,
  `Subcodigo` y `Reintentable` en `null`, y nunca se reintenta. Un JSON que no tiene la forma de la respuesta del
  método, un `null` o un cuerpo vacío donde el método devuelve un valor conservan el mensaje de la 0.1.0.
- **Qué es un 2xx «sin datos».** Un cuerpo vacío, con solo blanco de JSON (espacio, `\t`, `\n`, `\r`) o con solo un
  BOM al comienzo sigue siendo «sin datos», como antes. Pero otros espacios de Unicode ya no cuentan como blanco: un
  2xx con solo U+00A0 o U+2003, que antes se tomaba como vacío, ahora es un 2xx que no es JSON. Se ignora un BOM al
  comienzo, uno solo.
- **La clasificación de errores recorta otro blanco.** En `X-Codigo-Error`, en `X-Reintentable`, en el cuerpo y en
  la revisión de un mensaje vacío (también la del constructor público de `ErrorDeApi`), el blanco es ahora el
  espacio, `\t`, `\n`, `\r`, `\v`, `\f`, NUL, U+00A0 y el BOM, y ningún otro carácter. Antes eran
  `string.Trim()` y `string.IsNullOrWhiteSpace()`: NUL y el BOM no se recortaban, y U+2003 y los demás espacios de
  Unicode sí. Un cuerpo de solo U+2003, por ejemplo, ya no da el mensaje por omisión: es el mensaje. `X-Reintentable`
  se pasa a minúsculas solo en ASCII.
- **`Cuerpo` conserva el BOM.** El cuerpo de la respuesta se lee de sus bytes, como UTF-8 sin quitar un BOM al
  comienzo, que antes se perdía; un byte que no es UTF-8 válido se sigue leyendo como U+FFFD. En un error, un cuerpo
  que empieza con BOM ya no se lee como `CODIGO:…` ni como JSON con `Message`, como en Node y PHP; en un 2xx, el BOM
  se ignora como antes.

Las reglas son las de la sección 5 de las pautas de
[enrolamiento/sdk-conformance](https://github.com/enrolamiento/sdk-conformance/blob/vectors-v2/GUIDELINES.md), las mismas
para todos los SDK oficiales. Las pruebas de conformidad corren con los vectores `vectors-v2`.

## 0.1.0 - 2026-12-04

Primera versión, 0.1.0, generada del contrato 1.19.0.

### Agregado

- `ClienteEnrolamiento`, con `OpcionesCliente` (`Usuario`, `Apikey`, `Ambiente`, `UrlBase`, `TimeoutMs`,
  `MaxReintentos`, `EsperaMaximaMs`, `Cabeceras`, `HttpClient`). Sin `Usuario` ni `Apikey`, lee
  `ENROLAMIENTO_USUARIO` y `ENROLAMIENTO_APIKEY` en el primer pedido. Implementa `IDisposable`: llamar a un cliente
  ya liberado lanza `ErrorDeConexion` sin enviar nada. Acepta un `HttpClient` propio (también el de
  `IHttpClientFactory`), que nunca libera, y sin él usa un handler compartido entre clientes. Con el
  `CancellationToken` ya cancelado, la llamada lanza `ErrorDeConexion` sin enviar nada, y el mensaje lo dice.
- Un método `…Async` por operación del contrato 1.19.0 (34), en grupos del cliente (`cliente.Caf.DescargarAsync`,
  `cliente.Certificaciones.V1.ConsultarAsync`), con una clase de parámetros por operación
  (`CafDescargarParametros`) y la respuesta tipada con los modelos y los enums del contrato. Cada método acepta
  `OpcionesLlamada` (`TimeoutMs`, `MaxReintentos`, `Cabeceras`) y un `CancellationToken`. Todo `await` usa
  `ConfigureAwait(false)`: `.GetAwaiter().GetResult()` no se cuelga en ASP.NET clásico.
- Los parámetros requeridos se exigen todos, también los de query, cabecera y cuerpo (por ejemplo,
  `correoContactoEmpresa` y `correoContactoSii` de `Certificaciones.V1.ActualizarCasillasIntercambioAsync`, o `rut`
  de `Portabilidad.SesionesAsync`): si falta uno, o es un texto vacío (`""`), lanza `ErrorDeConfiguracion` sin
  enviar el pedido.
- `Ambiente` obligatorio en las 15 operaciones que lo reciben: sin él, o con un valor que no sea
  `Ambiente.Homologacion` (0) ni `Ambiente.Produccion` (1), lanza `ErrorDeConfiguracion` sin enviar el pedido.
- Errores tipados: `EnrolamientoError` y sus familias `ErrorDeApi` (`ErrorDeNegocio`, `ErrorDeAutenticacion`,
  `ErrorDeLimite`, `ErrorDeTiempoAgotado`, `ErrorDeFramework`), `ErrorDeConexion`, `ErrorDeConfiguracion` y
  `ErrorDeFirma`. Un 2xx que no es el JSON de la operación es `ErrorDeApi`, nunca una `JsonException`.
- Reintentos según el contrato: solo lo que cada operación declara reintentable, con espera exponencial y
  `Retry-After`; `Caf.DescargarAsync` no se repite tras quedarse sin respuesta.
- Documentación XML para IntelliSense en el paquete (`Enrolamiento.xml` en `net8.0` y `netstandard2.0`), con el
  texto del contrato en cada método, parámetro, modelo, propiedad y enum.
- `Webhooks.Verificar` (con una función que lee cabeceras, o con pares nombre-valor) y `Webhooks.Firmar`, con el
  secreto de `ENROLAMIENTO_WEBHOOK_SECRETO` u `OpcionesVerificar.Secreto`.
- `ClienteEnrolamiento.VERSION`, la versión del paquete; `ClienteEnrolamiento.VERSION_DEL_CONTRATO`, la del contrato
  del que se generó, y `ClienteEnrolamiento.URL_DEL_SANDBOX` (`https://sandbox.enrolamiento.cl`), para probar el SDK
  sin cuenta.
- Destinos `net8.0` (sin dependencias) y `netstandard2.0` (.NET Framework 4.6.2 o posterior, con
  `System.Text.Json` 10, con soporte vigente), con nombre fuerte.
- Paquete con SourceLink (los fuentes del commit en GitHub al depurar) y símbolos en `.snupkg`, compilado de forma
  determinista.
