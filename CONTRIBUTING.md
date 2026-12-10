# Desarrollo

Cómo trabajar en este repositorio. Requiere el SDK de .NET 8 o uno posterior: `global.json` pide 8.0.100 como
mínimo y acepta cualquier mayor estable (`rollForward: latestMajor`, `allowPrerelease: false`), porque .NET 8 dejó
de tener soporte el 2026-11-10. Los destinos siguen siendo `net8.0` y `netstandard2.0`; las pruebas corren en
`net8.0` y necesitan ese runtime.

```sh
dotnet test                                    # pruebas contra el ensamblado net8.0
dotnet test -p:ProbarContra=netstandard2.0     # las mismas pruebas contra el ensamblado netstandard2.0
dotnet build -c Release                        # los dos destinos, sin advertencias
```

Las dos corridas de `dotnet test` tienen que pasar: `ProbarContra` elige contra cuál de los dos destinos de
`src/Enrolamiento` corren las pruebas `net8.0`. La corrida `netstandard2.0` compila y restaura en carpetas propias
(`tests/Enrolamiento.Tests/bin/netstandard2.0/` y `obj/netstandard2.0/`, en `Directory.Build.props`), así que
alternar las dos corridas, también con `--no-build`, nunca prueba el ensamblado de la otra. Lo comprueba
`EnsambladoBajoPruebaTests`: compara el `TargetFrameworkAttribute` del `Enrolamiento.dll` cargado con el destino que
pidió la corrida (con `--logger "console;verbosity=detailed"` escribe cuál cargó y desde dónde).

Cero pruebas descubiertas es un error: `Directory.Build.props` hace que toda corrida de `dotnet test` use
`tests/Enrolamiento.runsettings` (`TreatNoTestsAsError`), así que un adaptador de xUnit que no carga o un `--filter`
que no calza con nada sale con 1 en vez de pasar en verde sin probar nada.

En Windows el proyecto de pruebas suma el destino `net48` (el piso real es .NET Framework 4.6.2), que carga el
ensamblado `netstandard2.0` con el `System.Text.Json` del paquete: `dotnet test tests/Enrolamiento.Tests -f net48`.
En Linux, `-p:ConNet48=true` lo compila pero no puede correrlo; la integración continua lo corre en Windows. Las
pruebas no pueden usar API que no existan en .NET Framework 4.8 (`Convert.ToHexString`,
`ReadAsByteArrayAsync(CancellationToken)`…): compilar con `-p:ConNet48=true` lo detecta.

Las pruebas de tiempos de espera y de cancelación no dependen de la velocidad de la máquina: el transporte falso
(`TransporteFalso.Respuesta.Colgar`) no responde nunca y, al recibir el pedido, puede cancelar lo que la prueba
indique (`CancelPendingRequests` del `HttpClient` o el `CancellationToken` de quien llama). Los temporizadores que
quedan son los que se prueban, el `Timeout` del `HttpClient` inyectado y el `TimeoutMs` del SDK, y nada compite con
ellos: solo ellos pueden terminar el intento.

## El humo

`tests/Enrolamiento.SmokeTests` llama al SDK contra un servidor de verdad. Cada prueba se salta, con el motivo, si
falta su variable:

```sh
npx --yes @stoplight/prism-cli@5.14.2 mock contract/openapi.json -h 127.0.0.1 -p 4010 &   # la versión de Node
ENROLAMIENTO_PRISM_URL=http://127.0.0.1:4010 ENROLAMIENTO_HUMO_SANDBOX=1 dotnet test tests/Enrolamiento.SmokeTests
```

Contra Prism (`PrismTests`), una operación por grupo del cliente: Prism sirve los ejemplos del contrato y responde
un 4xx a un pedido que no lo cumple, así que pasar exige que el SDK arme un pedido válido y lea la respuesta 200 como
su tipo. Contra el sandbox (`SandboxTests`, `ENROLAMIENTO_HUMO_SANDBOX=1`), `Certificaciones.V1.StatsAsync` con
credenciales de prueba: es compartido (5 llamadas por segundo), así que en la integración continua corre en un job
que no frena el merge, y además cada noche.

## El paquete

`tests/PackageTest` (fuera de `Enrolamiento.sln`) instala el `.nupkg` como lo haría un integrador y lo usa contra un
transporte falso, en `net8.0` y en `net48`:

```sh
dotnet pack src/Enrolamiento -c Release -o artifacts
rm -rf tests/PackageTest/obj/packages                 # su caché propia: sin esto, reusa el último armado de esa versión
dotnet run --project tests/PackageTest -f net8.0
dotnet run --project tests/PackageTest -f net48       # solo en Windows
```

Instala exactamente `VersionDelPaquete` (`Directory.Build.props`, la misma que usa `src/Enrolamiento`) y falla si
`ClienteEnrolamiento.VERSION`, leído en ejecución del ensamblado instalado, no es esa ni la versión informativa de
ese ensamblado. Al subir de versión, `preparar X.Y.Z` ([RELEASING.md](RELEASING.md), paso 1) cambia todos los
lugares que la llevan: `VersionDelPaquete`, `ClienteEnrolamiento.VERSION`, `ConstantesTests` y el `User-Agent` de
`PedidoTests`. El `nuget.config` de la raíz trae
`Enrolamiento` solo de `artifacts/` (`packageSourceMapping`) y todo lo demás solo de nuget.org, así que nunca prueba
una versión publicada ni un paquete ajeno con ese nombre. La excepción es `src/Enrolamiento`: su `nuget.config`
propio trae todo de nuget.org, porque la validación del paquete (abajo, «La superficie pública») baja de ahí la
versión publicada contra la que compara. Dependabot ignora `Enrolamiento`.

También revisa lo que publicaría nuget.org (`tests/PackageTest/Paquete.cs`): el `.nuspec` del paquete instalado
trae el README, la licencia MIT, la URL del sitio, el repositorio con su commit (SourceLink) y los dos destinos, con
`System.Text.Json` solo en `netstandard2.0`; y el `.snupkg` de `artifacts/` trae el `.pdb` de los dos. El README del
paquete es el del repositorio: nuget.org borra los enlaces relativos, así que cada enlace es `https://` o el ancla de
un título (`ReadmeTests`).

En `net48` es una app clásica: `AutoGenerateBindingRedirects=false` y un `app.config` escrito a mano con los
*binding redirects* que documenta el README. Si cambia `SystemTextJsonVersion`, cambian las versiones de ese
bloque: actualice los dos (lo vigila `ReadmeTests`) y confírmelo en la integración continua de Windows. El bloque
es el que calcula MSBuild: compile una consola `net48` aparte, con `AutoGenerateBindingRedirects` y una referencia a
`src/Enrolamiento`, y copie los redirects de su `.exe.config` (compila también en Linux). Con `System.Text.Json`
10.0.15 son `System.Memory`, `System.Text.Encodings.Web` y `System.Text.Json`.

## Los bloques del README

Cada bloque `csharp` del README es, tal cual, una región `#region readme` de `samples/ReadmeSnippets` (`net8.0`, con
ASP.NET Core) o de `samples/ReadmeSnippets.NetFramework` (`net48`, con `System.Web`), proyectos que
`Enrolamiento.sln` compila y nunca ejecuta. Las directivas `using` del comienzo de un bloque tienen que estar en el
archivo de su región. `ReadmeTests` falla si un bloque no es una región, si una región no está en el README, si la
tabla de métodos no es la del cliente o si el bloque de *binding redirects* no es el de `tests/PackageTest/app.config`.
Para cambiar un ejemplo, cambie la región y copie su texto, sin la sangría, al README.

## La integración continua

`.github/workflows/ci.yml`, con las acciones fijadas por SHA y un comentario con su etiqueta (Dependabot actualiza los dos,
cada semana, junto con los paquetes de NuGet). La verificación de una versión está en un flujo reutilizable,
`.github/workflows/verify.yml` (`workflow_call`), que `ci.yml` llama desde su job `verify`: es todo lo que tiene que
pasar antes de publicar, escrito una sola vez, así que una integración continua en verde sobre `main` dice que `main`
se puede publicar. Los dos definen `OPENSSL_ENABLE_SHA1_SIGNATURES=1` para todo el workflow (un flujo reutilizable no
hereda el `env` del que lo llama), como pide «El nombre fuerte», para que la política de OpenSSL del runner no haga
fallar la firma:

- `verify` / `build-test` (Ubuntu): que el CHANGELOG tenga `VersionDelPaquete` con fecha
  (`tools/ReleaseNotes -- --verificar`), el contrato en formato canónico, `generate --check`,
  `dotnet build -c Release` y las dos corridas de `dotnet test`, con los vectores de `enrolamiento/sdk-conformance`
  de la rama `vectors-v4`, fijada a un commit hasta que exista su etiqueta (abajo, «Los vectores de conformidad»).
  Después arma el paquete con `dotnet pack` (que lo valida contra `PackageValidationBaselineVersion`), lo prueba con
  `PackageTest` en `net8.0` y lo sube como artifact `paquete`.
- `verify` / `package-windows`, cuando termina `build-test`: la suite en `net48` (unidad y conformidad, con los
  mismos vectores: es la que prueba el decodificador propio sobre .NET Framework) y `PackageTest` en `net8.0` y en
  `net48` con ese mismo paquete, sin armar otro. Corre en cada push, no solo al publicar.
- `smoke` (Ubuntu): `PrismTests` contra Prism 5.14.2, con Node 22.
- `sandbox` (Ubuntu): `SandboxTests`; informa y no frena el merge (`continue-on-error`). Es lo único que corre en la
  ejecución nocturna.

Los checks de los jobs de `verify.yml` llevan delante el nombre del job que lo llama: «Verify / Build and test» y
«Verify / Package and net48 (Windows)».

`.github/workflows/mutation.yml` corre Stryker.NET sobre `Utf8.cs` y `EscanerJson.cs` en los pull requests que los
tocan (arriba, «Las mutaciones»), con las mismas acciones fijadas que `ci.yml` y solo `contents: read`.

`.github/workflows/contract-drift.yml` (decisión 11) corre los lunes a las 12:00 UTC, y a mano desde Actions: baja el
contrato publicado con `dotnet run --project tools/Generator -- pull` y falla si `contract/` cambia
(`git diff --exit-code contract/`). Si falla, corra `pull` y `generate`, revise el diff y publique una versión (abajo,
«El código generado»). Usa las mismas acciones fijadas que `ci.yml` y solo `contents: read`.

`.github/workflows/release.yml` publica una versión; se corre a mano sobre `main`, con la versión (ver
[RELEASING.md](RELEASING.md)). `checks` comprueba la versión, la rama, que la etiqueta no exista, que la versión sea
`VersionDelPaquete` y que el CHANGELOG la tenga con fecha, y saca las notas; `suite` llama a `verify.yml` sobre ese
commit (que arma el paquete y lo prueba en Ubuntu y Windows); `verify` comprueba que la suite probó ese commit; y
`release`, en el environment `release` (con revisor obligatorio), sube a NuGet el paquete que armó `suite`, crea la
etiqueta con la GitHub App `enrolamiento-etiquetas` y deja el borrador de la Release. `release` no baja el
repositorio ni corre su código; su paso que mira qué tiene nuget.org de la versión lo prueban
`tests/Enrolamiento.Tests/VersionEnNugetTests.cs`, que lo leen de `release.yml` y lo corren con bash. Cada job pide
solo sus permisos: `id-token: write` solo `release`; el `GITHUB_TOKEN` no escribe en ningún job de ese flujo.

`.github/workflows/publicar-borradores.yml` corre cada hora y publica los borradores de GitHub Release cuya versión
ya está en nuget.org (`tools/ReleaseNotes -- borradores`), con `contents: write`. `.github/workflows/probar-app.yml`
prueba la App sin publicar: crea y borra una etiqueta `v0.0.0-prueba.<corrida>`.

## Los vectores de conformidad

Las pruebas de conformidad (`tests/Enrolamiento.Tests/Conformance/`) leen los vectores de
[enrolamiento/sdk-conformance](https://github.com/enrolamiento/sdk-conformance) desde la carpeta `vectors` que
indique la variable `ENROLAMIENTO_VECTORES`; la integración continua los toma de la rama `vectors-v4`, fijados a un
commit (`.github/workflows/verify.yml`) hasta que exista la etiqueta `vectors-v4`.

```sh
git clone https://github.com/enrolamiento/sdk-conformance ../sdk-conformance
git -C ../sdk-conformance checkout vectors-v4
ENROLAMIENTO_VECTORES=$PWD/../sdk-conformance/vectors dotnet test
```

Sin la variable, las pruebas de conformidad fallan con un mensaje que dice cómo definirla: no se saltan.
`Vectores.Cargar("<archivo>")` devuelve la raíz de un archivo y cada caso de `casos[]` es un caso de un `[Theory]`,
con el `nombre` del vector como nombre visible. Antes, `FormatoDeVectores` (como `test/formato-de-vectores.ts` del SDK
de Node) rechaza una `version` que no conoce y toda clave que no conoce en el caso, en `entrada`, en `esperado` y en
cada respuesta simulada: un ejecutor que ignorara `cuerpoBase64` correría el caso con el cuerpo vacío. En el formato
2 (`errores.json` y `reintentos.json`), una respuesta trae `cuerpo` (texto, que se envía en UTF-8) o `cuerpoBase64`
(los bytes exactos, en base64 canónico), exactamente uno, y `reintentos.json` puede traer `esperado.datos`, que se
compara con `RespuestaCruda.Datos`, el valor que lee la capa tipada. `CorpusUtf8Tests` corre `utf8-corpus.json` (los
code points que da un oráculo independiente, con el BOM conservado) por el camino real: un 500 con esos bytes, cuyo
`Cuerpo` es el texto que decodificó el cliente.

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

Los comentarios XML de lo generado, los que muestra IntelliSense, salen del contrato, como el JSDoc de Node: el
`summary` de cada operación es el de su método (con `<param>`, `<returns>`, las tres `<exception>` y un `<seealso>` a
la referencia, el `@see` de Node), y la `description` de cada esquema, propiedad, parámetro y miembro de enum
(`x-enum-descriptions`) es su `<summary>`. Una propiedad sin `description` toma la del esquema al que apunta con
`$ref`; si tampoco hay, la de `DescripcionesDelSdk` (`tools/Generator/Overrides.cs`, hoy los campos de
`ErrorFramework`), y el generador falla si esa tabla nombra una propiedad que no existe o que el contrato ya describe.
El Markdown pasa a XML (`EscritorCSharp.Bloques`): `` `código` `` a `<c>`, un enlace a «texto (URL absoluta)», las
negritas se quitan, cada párrafo va en su `<para>` y una lista en `<list type="bullet">`; todo lo demás se escapa, sin
HTML crudo. `ambiente` lleva el texto del SDK (abajo). `GenerateDocumentationFile` está encendido y CS1591 es error
(`TreatWarningsAsErrors`, sin `NoWarn`): un miembro público sin comentario, escrito a mano o generado, no compila. El
`Enrolamiento.xml` de cada destino va en el paquete; lo prueban `tests/Enrolamiento.Tests/DocumentacionXmlTests.cs`
y `tests/PackageTest`.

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
  un tipo valor no anulable y requerido queda sin `?`: si la API lo omitiera, violando el contrato, se leería como
  `0` (o el miembro 0 del enum), sin error.
- Un entero que el contrato no declara con `$ref` a un enum queda `int`, aunque sus valores sean los de un enum:
  `ResultadoCafVencidos.Ambiente` es `int`, no `Ambiente`, y se queda `int` hasta la 1.0, porque cambiarlo a
  `Ambiente` rompería a quien lo lee como `int`. Si el contrato pasa a usar `$ref`, el generador lo cambiaría: el
  diff de `Generated/PublicAPI.Unshipped.txt` lo muestra, y hay que decidirlo antes de publicar.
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
  como vacío: falta el requerido, con el mismo mensaje. Todo requerido del catálogo (`Operacion.Requeridos`: los de
  ruta, query, cabecera y cuerpo) se exige antes de enviar: los de ruta en `Pedido.ArmarRuta`, los demás en
  `Pedido.ExigirRequeridos`, con el mismo mensaje que la ruta («falta el parámetro de query …»). Un texto vacío
  (`""`, sin recortar espacios) cuenta como faltante, igual que en la ruta (`Validacion.EsTextoVacio`). Node solo
  exige los de ruta; aquí lo promete el comentario de cada clase `…Parametros`, y ningún vector envía sin un
  requerido.
- La respuesta se lee de `RespuestaCruda.Datos` (abajo, «Unicode mal formado») con `Json.Opciones`. Un 2xx con
  cuerpo vacío, con `null` o con un JSON que no tiene la forma de `T` lanza `ErrorDeApi` con el status y el mensaje fijo de `Pedido.ErrorDeCuerpoIlegible` (el cuerpo queda en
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

## Unicode mal formado

Las reglas U1 a U5 de la guía (sección 5, «Unicode mal formado»), en el orden en que se aplican:

- **U1.** `Pedido.LeerTexto` decodifica el cuerpo, en un 2xx y en un error, con `src/Enrolamiento/Utf8.cs`, un
  decodificador propio de la tabla 3-7 de Unicode: un U+FFFD por subparte maximal, sin quitar el BOM, sin mirar el
  `charset`, lineal y sin expresiones regulares. Se usa en los dos destinos porque el `UTF8Encoding` de .NET
  Framework, el que carga el destino `netstandard2.0`, no garantiza la subparte maximal.
- **U2.** `Pedido.ExigirJson`, en un 2xx: sin un BOM inicial (`SinBom`, uno solo), «sin datos» si solo queda blanco
  de JSON (`EsSinDatos`); si no, `Json.Leer`, y «2xx no JSON» si no da un valor.
- **U3.** `Json.Leer` pasa el texto por `src/Enrolamiento/EscanerJson.cs` antes del parser: tres estados (fuera de una
  cadena, en una cadena, tras `\`) y cada `\uD800`–`\uDFFF` sin pareja cambia por `\uFFFD`, un escape de la misma
  forma y el mismo largo, así que el parser ve la misma estructura (U3 nunca vuelve error un éxito ni cambia la familia
  de un error). La barra escapada (`"\\ud800"`) no cambia, y un escape cortado se deja para que el parser lo rechace.
  `ClasificadorDeErrores` lee el `Message` del framework con el mismo `Json.Leer`.
- **U5.** `JsonDocument` rechaza `NaN`, `Infinity` y `-Infinity`. Si hay claves repetidas (también las que quedan
  iguales tras U3), `Json.Leer` reescribe el valor con la última de cada una, entera, en el lugar de la primera, como
  `JSON.parse`; así no depende de lo que haga cada versión de `System.Text.Json`. El resultado queda en
  `RespuestaCruda.Datos`, que es lo que deserializa la capa tipada.
- **U4.** La clasificación trabaja sobre el texto de U1, así que `Mensaje`, `Codigo` y `Subcodigo` nunca traen
  bytes inválidos.

Pruebas: `Utf8Tests` (la tabla 3-8, cada borde de la tabla 3-7 con el esperado del oráculo de Python, y en .NET
(Core) todos los pares de bytes y las secuencias de borde de tres y cuatro contra `UTF8Encoding`), `SurrogatesTests`
(U3 y U5, por `Json.Leer`, el diccionario, la capa tipada y el `Message`), `PropiedadesUnicodeTests` (las invariantes,
con un generador sembrado: corre igual en `net8.0` y en `net48` sin sumar FsCheck ni FSharp.Core) y
`RendimientoUnicodeTests` (cuerpos de 10 MB, sin otras pruebas en paralelo: menos de 2 s, y menos de 6 veces lo que
tarda el mismo cuerpo con 2,5 MB; lineal son 4 veces, cuadrático 16. No se compara con el ASCII válido: cuánto más
rápido es ese camino depende de la máquina).

### Las mutaciones

El decodificador y el escáner se prueban además con mutaciones, con Stryker.NET: una versión exacta, fijada como
herramienta local en `.config/dotnet-tools.json`, y la configuración en `tests/Enrolamiento.Tests/stryker-config.json`
(muta solo `Utf8.cs` y `EscanerJson.cs`, contra el destino `net8.0`). `dotnet-stryker` 5 es una herramienta
`net10.0`: necesita el SDK de .NET 10, además del runtime 8 de las pruebas. Con los vectores de conformidad, como
`dotnet test`:

```sh
dotnet tool restore
cd tests/Enrolamiento.Tests
ENROLAMIENTO_VECTORES=$PWD/../../../sdk-conformance/vectors dotnet stryker   # informe en StrykerOutput/ (ignorado)
```

- **Cuándo corre.** `.github/workflows/mutation.yml`, en cada pull request que toca `Utf8.cs`, `EscanerJson.cs`,
  `tests/Enrolamiento.Tests/**` (las pruebas que matan mutantes están repartidas por todo el proyecto, conformidad
  incluida), `.config/dotnet-tools.json` o el propio workflow; y a mano desde Actions. No corre en cada push ni de
  noche. El puntaje queda en el resumen del job.
- **Qué umbral corta.** Bajo 90 % el job falla (`thresholds.break`). A mano, el input `umbral` (un entero de 0 a 100)
  cambia ese corte (`--break-at`).
- **Sin las pruebas de tiempos.** `stryker-config.json` filtra `RendimientoUnicodeTests` (`test-case-filter`): miden
  tiempos, así que con la carga de varios mutantes en paralelo darían muertos que no son, y son las más lentas. El
  puntaje sale solo de pruebas deterministas; el tiempo lineal lo sigue vigilando `dotnet test`.
- **Los sobrevivientes conocidos son equivalentes**: `unidad < 0` → `unidad <= 0` y `return -1` → `return +1` en
  `Hexadecimal` cuando faltan dígitos (`EscanerJson.cs`), y `>>` → `>>>` sobre valores no negativos (`Utf8.cs`). Un
  sobreviviente nuevo se mata con una prueba, no ignorando el mutador.

## La superficie pública

`Microsoft.CodeAnalysis.PublicApiAnalyzers` vigila todo símbolo público y las advertencias son errores. Lo público
escrito a mano va en `src/Enrolamiento/PublicAPI.Unshipped.txt`; lo público generado lo escribe el generador en
`src/Enrolamiento/Generated/PublicAPI.Unshipped.txt` (el analizador junta los dos archivos, y `generate --check`
vigila el segundo). Al preparar una versión, `preparar X.Y.Z` pasa las líneas de los dos a
`PublicAPI.Shipped.txt`; el generador ya no repite las que estén ahí. Si un cambio del contrato quita algo ya
publicado, la línea `*REMOVED*` que pide el analizador va a mano en `src/Enrolamiento/PublicAPI.Unshipped.txt`.

Lo que el analizador deja pasar con un `*REMOVED*`, el paquete no: `EnablePackageValidation` hace que
`dotnet pack` compare el paquete con la última versión publicada (`PackageValidationBaselineVersion`, que
`preparar X.Y.Z` sube con cada versión, [RELEASING.md](RELEASING.md)) y falle, CP0001 o CP0002, si algo de su API
desapareció o cambió. Un cambio así hecho a propósito se deja pasar con
`src/Enrolamiento/CompatibilitySuppressions.xml`, que escribe
`dotnet pack src/Enrolamiento -c Release -p:GenerateCompatibilitySuppressionFile=true`, y se anota en el CHANGELOG.
El archivo se borra cuando `PackageValidationBaselineVersion` ya es una versión publicada con el cambio.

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
   modelos). La documentación es una sola: los comentarios XML de lo generado son el texto del contrato
   (`DocumentacionXmlTests.cs`).
2. **`ambiente`**: `src/Enrolamiento/Validacion.cs` (`ResolverAmbiente`) y `src/Enrolamiento/Pedido.cs` (dónde va,
   según `Operacion.Ambiente` del catálogo); vectores en `tests/Enrolamiento.Tests/Conformance/ParametrosVectorTests.cs`.
3. **Claves desconocidas**: `src/Enrolamiento/Validacion.cs` (`RechazarDesconocidas`, `ParecidaA`); vectores en
   `ParametrosVectorTests.cs` y pruebas en `tests/Enrolamiento.Tests/PedidoTests.cs`.
4. **Reintentos solo según el contrato**: `src/Enrolamiento/Reintentos.cs` (`Reintentos.Decidir`: las reglas 1 a 6
   en orden, los límites, la espera `500 · 2^(intento − 1)` ms con tope de 8000 y factor 0,75-1,25, y
   `Retry-After` en segundos enteros) y `src/Enrolamiento/ClienteEnrolamiento.cs` (`EnviarAsync`: el ciclo de
   intentos, el tiempo de espera por intento enlazado al `CancellationToken` de quien llama, y lo cancelado, que no
   se repite nunca; no se envía nada si ese token ya está cancelado, porque `HttpClient` no lo garantiza: el de
   .NET 8 envía y lanza después, y el de .NET Framework devuelve la respuesta si el handler no mira el token. Antes
   del primer intento lo frena `EnviarAsync` con `ErrorDeConexion.CanceladoAntesDeEnviar`, cuyo mensaje dice que no
   se envió nada; entre intentos, `IntentarAsync`, con el mensaje de lo cancelado en curso, porque un intento
   anterior ya salió).
   Las pruebas sustituyen `Esperar` y `Azar` del cliente para no esperar de verdad. Pruebas en
   `tests/Enrolamiento.Tests/ReintentosTests.cs` y vectores en
   `tests/Enrolamiento.Tests/Conformance/ReintentosVectorTests.cs`.
5. **Errores**: `src/Enrolamiento/Errors.cs` (la jerarquía) y `src/Enrolamiento/ClasificadorDeErrores.cs` (la
   clasificación de una respuesta, en el orden de la guía); pruebas en `tests/Enrolamiento.Tests/ErrorsTests.cs` y
   vectores en `tests/Enrolamiento.Tests/Conformance/ErroresVectorTests.cs`. Un 2xx cuyo cuerpo no es JSON (una
   página HTML del SII o de un intermediario) sale como `ErrorDeApi` con su status y un mensaje fijo, nunca como
   `JsonException`: lo valida `Pedido.ExigirJson` (con `Json.Leer`) y el error lo arma `Pedido.ErrorDeCuerpoIlegible`, que la capa
   tipada (`ClienteEnrolamiento.LeerRespuesta`) usa también si el cuerpo viene vacío, es `null` o no tiene la forma de
   la respuesta. Llamar a un cliente ya liberado lanza `ErrorDeConexion` con motivo `Liberado`, sin enviar nada
   (`ErrorDeConexion.ClienteYaLiberado`), y no `ObjectDisposedException`, que es lo habitual en .NET: la guía pide
   que todo lo que lanza el SDK herede de `EnrolamientoError`, y así un `catch (EnrolamientoError)` lo atrapa.
6. **Mensajes**: `src/Enrolamiento/Errors.cs` (los mensajes de los errores) y `src/Enrolamiento/Validacion.cs`
   (los de la validación: `Describir` da el largo de un texto, nunca su valor; la URL base no se copia);
   `Pedido.Armar` lanza un mensaje fijo si falla algo que no es del SDK. Los vectores lo comprueban en
   `ParametrosVectorTests.cs`. `ErrorDeConexion` distingue en el mensaje la red, el tiempo agotado, la cancelación
   de quien llama con el pedido en curso, el token ya cancelado antes de enviar (no envió nada), el cliente liberado
   con el pedido en curso y el cliente que ya estaba liberado (no envió nada).
7. **Webhooks**: `src/Enrolamiento/Webhooks.cs` (`Webhooks.Verificar`, `Webhooks.Firmar`); pruebas en
   `tests/Enrolamiento.Tests/WebhooksTests.cs` y vectores en
   `tests/Enrolamiento.Tests/Conformance/WebhooksVectorTests.cs`. Los receptores del README, compilados, en
   `samples/ReadmeSnippets/WebhooksController.cs` (ASP.NET Core) y
   `samples/ReadmeSnippets.NetFramework/WebhookEnrolamiento.cs` (ASP.NET, `NameValueCollection`).
8. **Credenciales del entorno**: `src/Enrolamiento/ClienteEnrolamiento.cs` (`ResolverAutorizacion`, en el primer
   pedido); pruebas en `PedidoTests.cs` (`CredencialesDelEntornoTests`).
9. **Sandbox**: `src/Enrolamiento/ClienteEnrolamiento.cs` (`URL_DEL_SANDBOX`) y `src/Enrolamiento/Validacion.cs`
   (`ResolverUrlBase`); pruebas en `PedidoTests.cs` y, contra el sandbox de verdad,
   `tests/Enrolamiento.SmokeTests/SandboxTests.cs`. El README lo muestra en «Probar sin cuenta».
10. **Publicación**: `.github/workflows/release.yml`, paso a paso en [RELEASING.md](RELEASING.md). Se corre a mano
    con la versión: vuelve a correr la verificación de la integración continua sobre el commit de `main`, que arma el
    paquete (metadatos, SourceLink, `.snupkg` y compilación determinista en `src/Enrolamiento/Enrolamiento.csproj`), y
    espera la aprobación del environment `release`; aprobado, publica en NuGet con trusted publishing (OIDC, sin API
    key guardada), crea la etiqueta con la GitHub App y deja un borrador de GitHub Release con la sección del
    CHANGELOG (`tools/ReleaseNotes`, que también prepara la versión con `preparar X.Y.Z` y dice qué borradores publica
    `publicar-borradores.yml`). Pruebas en `tests/Enrolamiento.Tests/NotasDeVersionTests.cs` (las notas y
    `--verificar`), `PreparacionTests.cs` (`preparar`: la versión, el CHANGELOG, la API pública y la línea base),
    `BorradoresTests.cs` (`borradores`), `VersionEnNugetTests.cs` (el paso de `release.yml` que compara el commit del
    paquete ya publicado, y que el job `release` no corre código del repositorio), `ReadmeTests.cs` (los enlaces del
    README sirven en nuget.org) y `tests/PackageTest/Paquete.cs` (el `.nuspec` y el `.snupkg` del paquete armado).
11. **Versión del contrato**: `src/Enrolamiento/ClienteEnrolamiento.cs` (`VERSION`),
    `src/Enrolamiento/Generated/Contrato.g.cs` (`VERSION_DEL_CONTRATO`, generado), `src/Enrolamiento/Pedido.cs`
    (`User-Agent: enrolamiento-dotnet/<VERSION>`, siempre primero; el de las `Cabeceras` va detrás) y `tools/Generator` (`generate --check`); pruebas en
    `tests/Enrolamiento.Tests/GeneratorTests.cs`. Las dos versiones son `static readonly`, no `const`: un `const` se
    copia en el ensamblado de quien lo usa, y una librería compilada contra la 0.1.0 que corre con la 0.2.0 informaría
    «0.1.0» (`ConstantesTests` lo vigila). `URL_DEL_SANDBOX` sí es `const`. La integración continua falla si
    regenerar da diff (job `build-test` de `.github/workflows/verify.yml`: `generate --check` y el contrato en formato
    canónico), y `.github/workflows/contract-drift.yml` avisa cada semana si el contrato publicado cambió.
12. **Conformidad**: `tests/Enrolamiento.Tests/Conformance/` (`Vectores.cs` carga los archivos);
    `webhooks.json` en `WebhooksVectorTests.cs`; `ambiente.json` y `parametros.json` en `ParametrosVectorTests.cs`;
    `errores.json` en `ErroresVectorTests.cs`; `reintentos.json` en `ReintentosVectorTests.cs`. La integración
    continua los corre fijados a un commit de la rama `vectors-v4`, hasta que exista su etiqueta (jobs `build-test`,
    contra los dos destinos, y `package-windows`, en `net48`, de `.github/workflows/verify.yml`).
