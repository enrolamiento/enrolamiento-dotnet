# Registro de cambios

Todos los cambios relevantes de este paquete se anotan aquí. El formato sigue
[Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/) y las versiones siguen
[Versionado Semántico](https://semver.org/lang/es/).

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
