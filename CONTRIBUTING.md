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

Pendiente (Task 4). `contract/openapi.json` y `src/Enrolamiento/Generated/**` no se editan a mano: salen de
`dotnet run --project tools/Generator -- pull` (baja el contrato publicado) y
`dotnet run --project tools/Generator -- generate` (regenera el código). `generate --check` sale con 1 si regenerar
produce un diff. Cuando el contrato cambia, corra los dos, revise el diff y publique una versión con su entrada en
`CHANGELOG.md`.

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
2. **`ambiente`**: pendiente (Task 4).
3. **Claves desconocidas**: pendiente (Task 4).
4. **Reintentos solo según el contrato**: pendiente (Task 5).
5. **Errores**: `src/Enrolamiento/Errors.cs` (la jerarquía) y `src/Enrolamiento/ClasificadorDeErrores.cs` (la
   clasificación de una respuesta, en el orden de la guía); pruebas en `tests/Enrolamiento.Tests/ErrorsTests.cs`.
6. **Mensajes**: `src/Enrolamiento/Errors.cs` (los mensajes de los errores). Los de la validación: pendiente (Task 4).
7. **Webhooks**: `src/Enrolamiento/Webhooks.cs` (`Webhooks.Verificar`, `Webhooks.Firmar`); pruebas en
   `tests/Enrolamiento.Tests/WebhooksTests.cs` y vectores en
   `tests/Enrolamiento.Tests/Conformance/WebhooksVectorTests.cs`.
8. **Credenciales del entorno**: pendiente (Task 4).
9. **Sandbox**: `src/Enrolamiento/ClienteEnrolamiento.cs` (`URL_DEL_SANDBOX`). La validación de `UrlBase`:
   pendiente (Task 4).
10. **Publicación**: pendiente (Task 8).
11. **Versión del contrato**: `src/Enrolamiento/ClienteEnrolamiento.cs` (`VERSION`). `VERSION_DEL_CONTRATO`, el
    `User-Agent` y `generate --check`: pendiente (Task 4); la integración continua que falla con diff: pendiente
    (Task 7).
12. **Conformidad**: `tests/Enrolamiento.Tests/Conformance/` (`Vectores.cs` carga los archivos);
    `webhooks.json` en `WebhooksVectorTests.cs`. Pendiente: `ambiente.json`, `parametros.json` (Task 4),
    `errores.json`, `reintentos.json` (Task 5) y la integración continua (Task 7).
