# Registro de cambios

Todos los cambios relevantes de este paquete se anotan aquí. El formato sigue
[Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/) y las versiones siguen
[Versionado Semántico](https://semver.org/lang/es/).

## Sin publicar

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
