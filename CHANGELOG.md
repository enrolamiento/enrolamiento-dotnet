# Registro de cambios

Todos los cambios relevantes de este paquete se anotan aquí. El formato sigue
[Keep a Changelog](https://keepachangelog.com/es-ES/1.1.0/) y las versiones siguen
[Versionado Semántico](https://semver.org/lang/es/).

## Sin publicar

### Agregado

- `ClienteEnrolamiento.VERSION`, la versión del paquete, y `ClienteEnrolamiento.URL_DEL_SANDBOX`
  (`https://sandbox.enrolamiento.cl`), para probar el SDK sin cuenta.
- Un método `…Async` por operación del contrato 1.19.0 (34), en grupos del cliente (`cliente.Caf.DescargarAsync`,
  `cliente.Certificaciones.V1.ConsultarAsync`), con una clase de parámetros por operación
  (`CafDescargarParametros`) y la respuesta tipada con los modelos del contrato.
