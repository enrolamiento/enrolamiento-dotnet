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
con 1 si regenerar produce un diff. Cuando el contrato cambia, corra los dos, revise el diff, actualice
`VERSION_DEL_CONTRATO` en `PublicAPI.Unshipped.txt` y publique una versión con su entrada en `CHANGELOG.md`.

`tools/Generator` es una consola `net8.0` que el paquete no referencia. Lee el contrato como `scripts/generate.mjs`
de Node (`x-sdk-group`, `x-sdk-name`, `x-reintentable`, `x-idempotente`, dónde va `ambiente`) y, como Node, salta los
alias (`x-alias-de`): una operación por acción. Los ajustes a mano por
operación están en `tools/Generator/Overrides.cs` (los mismos que `scripts/overrides.mjs` de Node). Si el contrato
trae algo que no sabe traducir, el generador lista cada problema y sale con 1.

Lo generado hoy: `Generated/Catalogo.g.cs` (`Catalogo.Operaciones`, lo que el núcleo necesita de cada operación) y
`Generated/Contrato.g.cs` (`ClienteEnrolamiento.VERSION_DEL_CONTRATO`).

## La superficie pública

`Microsoft.CodeAnalysis.PublicApiAnalyzers` vigila todo símbolo público y las advertencias son errores. Lo público
que se agrega va en `src/Enrolamiento/PublicAPI.Unshipped.txt`, también lo generado; al publicar una versión, esas
líneas pasan a `PublicAPI.Shipped.txt`.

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

1. **Nombres**: pendiente (Task 6b). `src/Enrolamiento/Generated/`, generado por `tools/Generator`.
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
   tipada usa también si la deserialización falla.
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
