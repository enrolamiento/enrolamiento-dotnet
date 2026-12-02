# Desarrollo

Cómo trabajar en este repositorio. Requiere el SDK de .NET 8 (la versión exacta la fija `global.json`).

```sh
dotnet test                                    # pruebas contra el ensamblado net8.0
dotnet test -p:ProbarContra=netstandard2.0     # las mismas pruebas contra el ensamblado netstandard2.0
dotnet build -c Release                        # los dos destinos, sin advertencias
```

Las dos corridas de `dotnet test` tienen que pasar: `ProbarContra` elige contra cuál de los dos destinos de
`src/Enrolamiento` corre el proyecto de pruebas, que siempre es `net8.0`. `net48` (el piso real es .NET Framework
4.6.2) se prueba solo en la integración continua de Windows.

## Los vectores de conformidad

Las pruebas de conformidad (`tests/Enrolamiento.Tests/Conformance/`) leen los vectores de
[enrolamiento/sdk-conformance](https://github.com/enrolamiento/sdk-conformance) desde la carpeta `vectors` que
indique la variable `ENROLAMIENTO_VECTORES`; la integración continua los toma fijados a la etiqueta `vectors-v1`.

```sh
git clone https://github.com/enrolamiento/sdk-conformance ../sdk-conformance
git -C ../sdk-conformance checkout vectors-v1
ENROLAMIENTO_VECTORES=$PWD/../sdk-conformance/vectors dotnet test
```

Sin la variable, las pruebas de conformidad fallan con un mensaje que dice cómo definirla: no se saltan.
`Vectores.Cargar("<archivo>")` devuelve la raíz de un archivo y cada caso de `casos[]` es un caso de un `[Theory]`,
con el `nombre` del vector como nombre visible.

Las pruebas que cambian variables de entorno del proceso van en la colección `EnvironmentCollection`, que corre sin
paralelismo.

## El código generado

`contract/openapi.json` y `src/Enrolamiento/Generated/**` no se editan a mano: salen de
`dotnet run --project tools/Generator -- pull` (baja el contrato publicado de
`https://developers.enrolamiento.cl/openapi.json`, o lo lee de `--from <archivo>`, y lo escribe con las claves
ordenadas, byte a byte igual que `scripts/pull-contract.mjs` del SDK de Node) y
`dotnet run --project tools/Generator -- generate` (regenera el código). `generate --check` no escribe nada y sale
con 1 si regenerar produce un diff. Cuando el contrato cambia, corra los dos, revise el diff (también el de
`Generated/PublicAPI.Unshipped.txt`: ahí se ve qué cambia en la superficie pública) y publique una versión con su
entrada en `CHANGELOG.md`.

`tools/Generator` es una consola `net8.0` que el paquete no referencia. Lee el contrato como `scripts/generate.mjs`
de Node (`x-sdk-group`, `x-sdk-name`, `x-reintentable`, `x-idempotente`, dónde va `ambiente`) y, como Node, salta los
alias (`x-alias-de`): una operación por acción. Los ajustes a mano por
operación están en `tools/Generator/Overrides.cs` (los mismos que `scripts/overrides.mjs` de Node). Si el contrato
trae algo que no sabe traducir, el generador lista cada problema y sale con 1.

Lo generado hoy: `Generated/Catalogo.g.cs` (`Catalogo.Operaciones`, lo que el núcleo necesita de cada operación),
`Generated/Contrato.g.cs` (`ClienteEnrolamiento.VERSION_DEL_CONTRATO`), `Generated/Enums.g.cs` y
`Generated/Modelos.g.cs` (los esquemas de `components/schemas`), `Generated/Parametros.g.cs` y
`Generated/Grupos.g.cs` (la capa tipada, abajo) y `Generated/PublicAPI.Unshipped.txt` (lo público de todo lo
anterior).

Los esquemas se traducen así (`tools/Generator/LectorDeEsquemas.cs`), y cualquier otra forma hace fallar el generador
con el esquema y la propiedad, en vez de adivinar:

- Un esquema entero con `x-enum-varnames` es un `public enum` con esos miembros, sus valores y `x-enum-descriptions`
  como comentario. Son los 7 del contrato, `Ambiente` incluido. Sin miembro «desconocido»: un valor nuevo de la API
  se lee y se reenvía como número (`(EstadoCertificacion)7`).
- Un esquema `object` es una `public sealed class` (no `record`; `ToString()` el de omisión), con un constructor sin
  parámetros y una propiedad `{ get; set; }` por propiedad del contrato, con su nombre tal cual (decisión 1; una
  palabra reservada iría con `@`, que no cambia el nombre en el JSON). Un nombre que no sirve como identificador, o
  que se llama como su clase, hace fallar el generador. Un objeto en línea con `properties` es otra clase,
  `<Esquema><Propiedad>` (hoy `RespaldoDocumentos`).
- `string` (con cualquier `format`: `byte`, `date`, `uri` quedan como el texto del contrato) es `string`; un enum de
  textos en línea también, con los valores en el comentario. `integer` `int32`/`int64` es `int`/`long`; `boolean`,
  `bool`; `array`, `IReadOnlyList<T>`; un objeto con solo `additionalProperties`, `IReadOnlyDictionary<string, T>`.
  Un `integer` sin `format` o un `number` no se traducen todavía.
- `"null"` en `type`, o `anyOf [ $ref, {type: null} ]`, es el tipo anulable. Lo que no está en `required` también es
  anulable, referencia o tipo valor (`int?`, `EstadoCertificacion?`): puede faltar, y `0` es un valor real de los
  enums (`Homologacion`, `Creada`). Una referencia no anulable que sí está en `required` se inicializa con `null!`;
  un tipo valor no anulable y requerido queda sin `?`.
- Un esquema primitivo (`ErrorTextoPlano`) no da un tipo: un `$ref` a él es su tipo primitivo.

La capa tipada (decisión 1) se genera desde las operaciones del catálogo:

- Una `public sealed class <Grupo><Nombre>Parametros` por operación (`CafDescargarParametros`,
  `CertificacionesV1ConsultarParametros`; `x-sdk-group` sin puntos y `x-sdk-name`, en PascalCase), también la de
  `certificaciones_v1_stats`, que no tiene propiedades: así agregar un parámetro opcional al contrato no cambia la
  firma del método. Sus propiedades son, en orden, los parámetros de ruta, los de query, las cabeceras y las
  propiedades del cuerpo, con el nombre del contrato tal cual (`rut`, `Data`, `referencia_externa`, `Estapa`); una
  cabecera va sin `X-` y en PascalCase (`ConsultarSii` es `X-Consultar-Sii`, clave `consultarSii` en el
  diccionario). Todas son anulables (`int?`, `string?`, `Ambiente?`): `null` es «no viene», como `undefined` en Node.
  Los tipos son los de los modelos (`Certificado?`, `IReadOnlyList<Set>?`); `ambiente` es siempre `Ambiente?`, con
  una descripción propia del generador (requerido, 0 = Homologación, 1 = Producción, `ErrorDeConfiguracion` antes de
  enviar si falta) en vez de la del contrato, que dice que sin él la API opera en producción.
  `ToString()` es el de omisión (el nombre de la clase): nunca muestra valores.
- Los grupos son `public sealed class Grupo<Camino>` (`GrupoCaf`, `GrupoCertificaciones`, `GrupoCertificacionesV1`),
  propiedades del cliente o del grupo padre (`cliente.Caf`, `cliente.Certificaciones.V1`), creados por el constructor
  del cliente (`CrearGrupos`).
- Cada método es `Task<T> <Nombre>Async(<Clase>Parametros parametros, OpcionesLlamada? opciones = null,
  CancellationToken cancellationToken = default)`; `parametros` es opcional (`= null`) solo si la operación no tiene
  requeridos. `T` es el tipo de la respuesta `200` `application/json` (un modelo, `bool`, `int`, `string` o
  `IReadOnlyList<T>`). El método copia a un diccionario solo las propiedades con valor, con la clave del contrato, y
  llama `ClienteEnrolamiento.EnviarTipadoAsync<T>`, que pasa por `EnviarAsync`: la misma validación, los mismos
  errores y los mismos reintentos que la entrada por diccionario de los vectores. Un `parametros` en `null` cuenta
  como vacío: falta el requerido, con el mismo mensaje.
- La respuesta se lee con `Json.Opciones`. Un 2xx con cuerpo vacío, con `null` o con un JSON que no tiene la forma
  de `T` lanza `ErrorDeApi` con el status y el mensaje fijo de `Pedido.ErrorDeCuerpoIlegible` (el cuerpo queda en
  `Cuerpo`): el método promete un valor, así que no devuelve `null` ni `default` (Node devolvería `undefined` con un
  cuerpo vacío). Nunca escapa una `JsonException`. El mensaje dice que la API respondió con éxito, que la operación
  pudo realizarse y que se verifique su resultado antes de repetirla (una no idempotente, como `Caf.DescargarAsync`,
  timbraría folios otra vez); no se reintenta nunca, ni en las idempotentes.
- El generador falla si una operación no tiene respuesta `200` `application/json`, si esa respuesta admite `null`, si
  un nombre no sirve como identificador de C#, si dos tipos generados se llaman igual o si dos operaciones dan el
  mismo método.

`Json.Opciones` (`src/Enrolamiento/Json.cs`) son las opciones de `System.Text.Json` del SDK: sin política de
nombres, distinguiendo mayúsculas, sin convertidores (enums como número), sin escribir las propiedades `null` (como
Node omite `undefined`) y sin escapar lo que no es ASCII.

## La superficie pública

`Microsoft.CodeAnalysis.PublicApiAnalyzers` vigila todo símbolo público y las advertencias son errores. Lo público
escrito a mano va en `src/Enrolamiento/PublicAPI.Unshipped.txt`; lo público generado lo escribe el generador en
`src/Enrolamiento/Generated/PublicAPI.Unshipped.txt` (el analizador junta los dos archivos, y `generate --check`
vigila el segundo). Al publicar una versión, las líneas de los dos pasan a `PublicAPI.Shipped.txt`; el generador ya
no repite las que estén ahí. Si un cambio del contrato quita algo ya publicado, la línea `*REMOVED*` que pide el
analizador va a mano en `src/Enrolamiento/PublicAPI.Unshipped.txt`.

## El nombre fuerte

`Enrolamiento.snk` está en el repositorio a propósito: el nombre fuerte da identidad al ensamblado, no seguridad, y
quien compila el paquete tiene que poder firmarlo igual. El proyecto de pruebas se firma con la misma clave y
`InternalsVisibleTo` lo nombra con su clave pública completa.

En Fedora y RHEL, la política de cifrado `DEFAULT` de OpenSSL rechaza las firmas SHA-1 que usa el nombre fuerte y
el compilador termina con `invalid digest`. Compile con la variable `OPENSSL_ENABLE_SHA1_SIGNATURES=1` y, si el
servidor de compilación ya estaba corriendo sin ella, deténgalo antes con `dotnet build-server shutdown`.

## Las doce decisiones

Este SDK cumple las doce decisiones de la
[guía de diseño](https://github.com/enrolamiento/sdk-conformance/blob/main/GUIDELINES.md) de los SDK de
Enrolamiento. Dónde se cumple cada una:

1. **Nombres**: los modelos y los enums, en `src/Enrolamiento/Generated/Modelos.g.cs` y `Enums.g.cs` (nombres de
   esquemas, propiedades y miembros tal cual el contrato; `tools/Generator/LectorDeEsquemas.cs`), con
   `src/Enrolamiento/Json.cs` sin política de nombres; pruebas en `tests/Enrolamiento.Tests/ModelosTests.cs`. Los
   parámetros, los grupos y los métodos `…Async`, en `src/Enrolamiento/Generated/Parametros.g.cs` y `Grupos.g.cs`
   (`tools/Generator/LectorDeContrato.cs` y `EscritorCSharp.cs`), sobre `EnviarTipadoAsync` de
   `src/Enrolamiento/ClienteEnrolamiento.cs`; pruebas en `tests/Enrolamiento.Tests/CapaTipadaTests.cs` (un método por
   operación del catálogo, las propiedades de cada clase contra el catálogo, `ambiente` y los requeridos por la capa
   tipada), `AsyncTests.cs` (un `SynchronizationContext` de un hilo con `.GetAwaiter().GetResult()` no se cuelga; todo
   `await` de `src/Enrolamiento`, también lo generado, lleva `.ConfigureAwait(false)`) y `SinSecretosTests.cs`
   (ningún tipo público es `record`; `ToString()` y `[DebuggerDisplay]` no muestran textos de opciones, parámetros ni
   modelos).
2. **`ambiente`**: `src/Enrolamiento/Validacion.cs` (`ResolverAmbiente`) y `src/Enrolamiento/Pedido.cs` (dónde va,
   según `Operacion.Ambiente` del catálogo); vectores en `tests/Enrolamiento.Tests/Conformance/ParametrosVectorTests.cs`.
3. **Claves desconocidas**: `src/Enrolamiento/Validacion.cs` (`RechazarDesconocidas`, `ParecidaA`); vectores en
   `ParametrosVectorTests.cs` y pruebas en `tests/Enrolamiento.Tests/PedidoTests.cs`.
4. **Reintentos solo según el contrato**: `src/Enrolamiento/Reintentos.cs` (`Reintentos.Decidir`: las reglas 1 a 6
   en orden, los límites, la espera `500 · 2^(intento − 1)` ms con tope de 8000 y factor 0,75-1,25, y
   `Retry-After` en segundos enteros) y `src/Enrolamiento/ClienteEnrolamiento.cs` (`EnviarAsync`: el ciclo de
   intentos, el tiempo de espera por intento enlazado al `CancellationToken` de quien llama, y lo cancelado, que no
   se repite nunca). Las pruebas sustituyen `Esperar` y `Azar` del cliente para no esperar de verdad. Pruebas en
   `tests/Enrolamiento.Tests/ReintentosTests.cs` y vectores en
   `tests/Enrolamiento.Tests/Conformance/ReintentosVectorTests.cs`.
5. **Errores**: `src/Enrolamiento/Errors.cs` (la jerarquía) y `src/Enrolamiento/ClasificadorDeErrores.cs` (la
   clasificación de una respuesta, en el orden de la guía); pruebas en `tests/Enrolamiento.Tests/ErrorsTests.cs` y
   vectores en `tests/Enrolamiento.Tests/Conformance/ErroresVectorTests.cs`. Un 2xx cuyo cuerpo no es JSON (una
   página HTML del SII o de un intermediario) sale como `ErrorDeApi` con su status y un mensaje fijo, nunca como
   `JsonException`: lo valida `Pedido.ExigirJson` y el error lo arma `Pedido.ErrorDeCuerpoIlegible`, que la capa
   tipada (`ClienteEnrolamiento.LeerRespuesta`) usa también si el cuerpo viene vacío, es `null` o no tiene la forma de
   la respuesta.
6. **Mensajes**: `src/Enrolamiento/Errors.cs` (los mensajes de los errores) y `src/Enrolamiento/Validacion.cs`
   (los de la validación: `Describir` da el largo de un texto, nunca su valor; la URL base no se copia);
   `Pedido.Armar` lanza un mensaje fijo si falla algo que no es del SDK. Los vectores lo comprueban en
   `ParametrosVectorTests.cs`. `ErrorDeConexion` distingue en el mensaje la red, el tiempo agotado, la cancelación
   de quien llama y el cliente liberado con el pedido en curso.
7. **Webhooks**: `src/Enrolamiento/Webhooks.cs` (`Webhooks.Verificar`, `Webhooks.Firmar`); pruebas en
   `tests/Enrolamiento.Tests/WebhooksTests.cs` y vectores en
   `tests/Enrolamiento.Tests/Conformance/WebhooksVectorTests.cs`.
8. **Credenciales del entorno**: `src/Enrolamiento/ClienteEnrolamiento.cs` (`ResolverAutorizacion`, en el primer
   pedido); pruebas en `PedidoTests.cs` (`CredencialesDelEntornoTests`).
9. **Sandbox**: `src/Enrolamiento/ClienteEnrolamiento.cs` (`URL_DEL_SANDBOX`) y `src/Enrolamiento/Validacion.cs`
   (`ResolverUrlBase`); pruebas en `PedidoTests.cs`.
10. **Publicación**: pendiente (Task 8).
11. **Versión del contrato**: `src/Enrolamiento/ClienteEnrolamiento.cs` (`VERSION`),
    `src/Enrolamiento/Generated/Contrato.g.cs` (`VERSION_DEL_CONTRATO`, generado), `src/Enrolamiento/Pedido.cs`
    (`User-Agent: enrolamiento-dotnet/<VERSION>`) y `tools/Generator` (`generate --check`); pruebas en
    `tests/Enrolamiento.Tests/GeneratorTests.cs`. La integración continua que falla con diff: pendiente (Task 7).
12. **Conformidad**: `tests/Enrolamiento.Tests/Conformance/` (`Vectores.cs` carga los archivos);
    `webhooks.json` en `WebhooksVectorTests.cs`; `ambiente.json` y `parametros.json` en `ParametrosVectorTests.cs`;
    `errores.json` en `ErroresVectorTests.cs`; `reintentos.json` en `ReintentosVectorTests.cs`. Pendiente: la
    integración continua (Task 7).
