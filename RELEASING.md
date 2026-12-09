# Publicar una versión

Para quien mantiene el SDK. Cómo se trabaja en el repositorio está en [CONTRIBUTING.md](CONTRIBUTING.md).

Una versión se publica con el flujo `Release` (`.github/workflows/release.yml`), que se corre a mano sobre `main`
con la versión. Prueba el commit, espera la aprobación de un revisor y, en un solo job, sube el paquete a nuget.org,
crea la etiqueta `vX.Y.Z` con una GitHub App y deja el borrador de GitHub Release. Nadie crea etiquetas de versión a
mano (abajo, por qué).

## Lo que se configura una vez

- **En nuget.org**, el paquete es de la organización `Enrolamiento`, y su política de **trusted publishing**,
  «enrolamiento-dotnet release», nombra al dueño del repositorio `enrolamiento`, el repositorio
  `enrolamiento-dotnet`, el archivo `release.yml` y el environment `release`. Renombrar el archivo o el environment
  la rompe.
- **La GitHub App `enrolamiento-etiquetas`**, de la organización `enrolamiento`: sin webhook, con los permisos de
  repositorio **Contents: Read and write** y **Metadata: Read-only** y ningún otro, instalable solo en esa cuenta, e
  instalada **solo** en `enrolamiento-node` y `enrolamiento-dotnet`. Es la única que puede crear etiquetas de versión
  (la regla de abajo). No es la App `enrolamiento-release` del SDK de PHP: en PHP una etiqueta es una publicación en
  Packagist, y una clave que sirviera para los tres repositorios alcanzaría para publicar PHP desde otro.
- **El environment `release`** del repositorio:
  - el mantenedor que aprueba las versiones como **revisor obligatorio** (sin «Prevent self-review» si es el único
    revisor);
  - **«Allow administrators to bypass configured protection rules»** desmarcada: marcada, un administrador del
    repositorio puede correr el job `release` sin la aprobación, y la aprobación es el único paso humano antes de
    nuget.org;
  - en «Deployment branches and tags», **solo la rama `main`**. El flujo se corre sobre `main`; una etiqueta `v*` en
    esta lista ya no sirve de nada (era el disparador del flujo anterior) y dejaría pedir los secretos desde otra
    referencia;
  - la variable de environment `NUGET_USER`, con el nombre de perfil de nuget.org de la cuenta que creó la política
    (`enrolabot`), no su correo;
  - la variable de environment `RELEASE_APP_CLIENT_ID`, con el **Client ID** de la App (empieza con `Iv`; está en la
    página de configuración de la App, en «General» › «About», junto al App ID, que no es lo mismo), y el secreto de
    environment `RELEASE_APP_PRIVATE_KEY`, con su clave privada (abajo, cómo se guarda y se rota). Al ser del
    environment, el secreto solo llega al job `release`, y solo después de la aprobación.
- **La regla de etiquetas de versión** (Settings › Rules › Rulesets), activa: objetivo las etiquetas `v*`, con
  «Restrict creations», «Restrict updates», «Restrict deletions» y «Block force pushes», y en la lista de excepciones
  solo la App `enrolamiento-etiquetas`, siempre (`actor_type: Integration`, `bypass_mode: always`).

Las variables y el secreto son del environment `release`: si lo renombra, en el flujo o en GitHub, el job `release`
deja de verlos y falla antes de publicar.

## Cada versión

1. Con lo que la versión cambia ya escrito en la sección `## Sin publicar` de `CHANGELOG.md`, prepare la versión con
   un comando, sobre `main` al día:

   ```sh
   dotnet run --project tools/ReleaseNotes -c Release -- preparar X.Y.Z
   dotnet run --project tools/ReleaseNotes -c Release -- preparar X.Y.Z --fecha AAAA-MM-DD   # otra fecha
   ```

   Hace en el árbol de trabajo, sin commitear:
   - sube la versión en `VersionDelPaquete` (`Directory.Build.props`), en `ClienteEnrolamiento.VERSION`
     (`src/Enrolamiento/ClienteEnrolamiento.cs`), en `ConstantesTests` y en el `User-Agent` de `PedidoTests`: las
     pruebas y `tests/PackageTest` fallan si no coinciden;
   - en `CHANGELOG.md`, cambia el título `## Sin publicar` por `## X.Y.Z - AAAA-MM-DD`, con la fecha de hoy en UTC, y
     deja arriba una sección `## Sin publicar` vacía, donde se anota lo que cambie después;
   - pasa la API pública a `src/Enrolamiento/PublicAPI.Shipped.txt`: las líneas de
     `src/Enrolamiento/PublicAPI.Unshipped.txt` y de `src/Enrolamiento/Generated/PublicAPI.Unshipped.txt`, con
     `#nullable enable` una sola vez al principio y el resto en orden ordinal (`LC_ALL=C sort`, como el generador).
     Una línea `*REMOVED*` no se copia: borra de `PublicAPI.Shipped.txt` la línea que nombra. Los dos `Unshipped`
     quedan con solo `#nullable enable`, que es lo que escribe el generador cuando todo ya está en `Shipped`; así el
     analizador muestra como nuevo solo lo que cambie desde X.Y.Z;
   - pone en `PackageValidationBaselineVersion` (`src/Enrolamiento/Enrolamiento.csproj`) la última versión estable
     publicada en nuget.org (`https://api.nuget.org/v3-flatcontainer/enrolamiento/index.json`). La validación del
     paquete compara lo que arma `dotnet pack` con esa versión y falla (CP0001, CP0002...) si algo de su API
     desapareció o cambió. Sin red, pásela con `--linea-base X.Y.Z`.

   Antes de escribir comprueba que X.Y.Z sea `X.Y.Z` (sin `v` ni sufijos) y mayor que `VersionDelPaquete`, que el
   CHANGELOG no la tenga ya y que `## Sin publicar` exista y no esté vacía; si algo falla, no toca ningún archivo.
   Revise el diff, corra `dotnet run --project tools/Generator -- generate --check` (tiene que estar al día),
   commitéelo, llévelo a `main` con un pull request y espere la integración continua en verde. Si la fecha cambia
   antes de publicar, corríjala en un commit.

   Entre una publicación y la preparación de la siguiente, la línea base queda una versión atrás (la penúltima
   publicada, porque al preparar X.Y.Z esa versión todavía no está en nuget.org), y está bien: lo que X.Y.Z publicó
   ya está en `PublicAPI.Shipped.txt`, que no deja quitarlo sin una línea `*REMOVED*`, y el paquete que se publica
   siempre se compara con la última, porque `preparar` sube la línea base justo antes.

   Lo que la versión cambia de cara al integrador va en el CHANGELOG con la misma voz del README: esa sección es el
   texto del GitHub Release.
2. En GitHub › Actions › **Release** › **Run workflow**, con «Use workflow from» en `main`, escriba la versión sin la
   `v` (`X.Y.Z`). El flujo toma el commit de `main` de ese momento (el que muestra la ejecución): si alguien pushea a
   `main` mientras corre, se publica y se etiqueta igual el commit que se probó.
3. Antes de pedir la aprobación, tres jobs sin secretos comprueban el commit. `checks` (**Release checks**): que la
   versión tenga la forma `X.Y.Z`, que el flujo corra sobre `main`, que la etiqueta `vX.Y.Z` todavía no exista, que
   la versión sea `VersionDelPaquete` y que el CHANGELOG tenga el título con una fecha que exista y una sección no
   vacía (`dotnet run --project tools/ReleaseNotes -- --verificar X.Y.Z`); saca las notas (la sección de la versión,
   sin su título: `dotnet run --project tools/ReleaseNotes -- X.Y.Z`) al artifact `notas`. `suite` (**Suite / Build
   and test** y **Suite / Package and net48 (Windows)**) corre sobre ese commit el mismo flujo que la integración
   continua (`.github/workflows/verify.yml`): el contrato en formato canónico, `generate --check`,
   `dotnet build -c Release`, las dos corridas de `dotnet test` con los vectores `vectors-v3`, y arma el paquete
   (determinista, con SourceLink al commit y los símbolos en un `.snupkg`), lo valida contra
   `PackageValidationBaselineVersion` y lo prueba con `tests/PackageTest`, que también revisa el `.nuspec`; en Windows
   corre la suite en `net48` y `PackageTest` en `net8.0` y `net48` con ese mismo paquete, el artifact `paquete`.
   `verify` (**Verify the commit to release**) comprueba que la suite probó ese commit.
4. El job `release` **espera la aprobación** del environment `release`: el revisor la da en la ejecución del flujo,
   en GitHub › Actions › **Review deployments**. Antes de aprobar, revise que el commit de la ejecución sea el que
   quiere publicar y que `verify` esté en verde. Rechazar no publica ni crea nada. Apruebe dentro de los **7 días**
   que duran los artifacts `paquete` y `notas`: pasado ese plazo `release` no tiene qué subir (abajo). Aprobado, el
   job no baja el repositorio ni corre su código, y en este orden:
   1. pide con la clave de la App un token de instalación que vence en una hora (`actions/create-github-app-token`,
      revocado al terminar el job) y comprueba que alcanza a este repositorio y a ningún otro. Si la clave, la
      variable o la instalación están mal, falla acá, antes de publicar;
   2. mira qué tiene nuget.org de la versión (abajo, «Si el job `release` se cortó») y, si no la tiene, cambia su
      token de OIDC por una API key de NuGet que dura una hora (`NuGet/login`, publicación de confianza; el
      repositorio no guarda ningún token) y sube el `.nupkg` y el `.snupkg` con `dotnet nuget push`. Una versión
      subida a nuget.org no se borra: solo se puede ocultar de la búsqueda (*unlist*);
   3. crea con el token de la App la etiqueta anotada `vX.Y.Z` sobre el commit que `verify` probó, con reintentos
      ante cortes de red y errores 5xx;
   4. deja un **borrador** de GitHub Release titulado `vX.Y.Z` con las notas.

   Publica antes de etiquetar porque la regla no deja borrar una etiqueta: si etiquetara primero y nuget.org
   rechazara el paquete, `vX.Y.Z` quedaría quemada.
5. NuGet valida e indexa el paquete en unos minutos. El borrador de GitHub Release se publica solo: el flujo
   **Publish drafts** (`.github/workflows/publicar-borradores.yml`) corre cada hora y publica cada borrador `vX.Y.Z`
   cuya versión ya lista `https://api.nuget.org/v3-flatcontainer/enrolamiento/index.json` y cuya etiqueta existe
   (`dotnet run --project tools/ReleaseNotes -- borradores`); los demás los deja para la hora siguiente. Para no
   esperar, córralo a mano en GitHub › Actions › **Publish drafts** › **Run workflow**. Si falla, o el borrador sigue
   sin publicar una hora después de que nuget.org lista la versión, mire su ejecución (dice por qué deja cada
   borrador) y publíquelo a mano: Releases › el borrador › **Publish release**, o
   `gh release edit vX.Y.Z --draft=false`. Hasta entonces no es público.

Una versión publicada no se cambia: ni la etiqueta ni lo que nuget.org tiene. Si salió con un error, publique
`X.Y.Z+1` con la corrección.

## Por qué no hay etiquetas a mano

En este repositorio una etiqueta no publica nada: lo que publica es el flujo `Release`, a mano y con la aprobación.
Pero una etiqueta `vX.Y.Z` dice qué commit es esa versión, y si alguien la crea o la mueve a mano deja de decirlo. La
regla de etiquetas de versión impide crearlas, moverlas o borrarlas a todos, también a `enrolabot` y a los
administradores; la única excepción es la App, y su clave solo la usan el job `release`, después de la aprobación, y
`probar-app.yml` (abajo).

Un `git push origin vX.Y.Z` es rechazado: es lo esperado. El `GITHUB_TOKEN` de `release.yml` tampoco puede
etiquetar: el flujo no le da `contents: write`, y las reglas de etiquetas no lo aceptan como excepción. Por eso hace
falta la App.

## Rotar la clave de la App

La clave privada de la App es una credencial de larga vida. Rótela una vez al año, cuando alguien que la tuvo deja de
mantener el SDK, o en cuanto sospeche que se expuso. La clave vive en el secreto del environment `release` de
`enrolamiento-dotnet` y en el de `enrolamiento-node`: nadie la guarda en otro lado. Una clave nueva tiene que llegar
a los dos repositorios.

1. En GitHub › la organización `enrolamiento` › Settings › Developer settings › GitHub Apps › `enrolamiento-etiquetas`
   › **Private keys**, use **Generate a private key**. El navegador baja un archivo `.pem`.
2. Guárdela en los dos secretos, desde la carpeta donde quedó el archivo, y borre el archivo. Cambie `clave.pem` por
   el nombre del archivo que bajó (`enrolamiento-etiquetas.AAAA-MM-DD.private-key.pem`). La cuenta de `gh` que corre
   `gh secret set` tiene que ser administradora de los repositorios: los secretos de un environment no los escribe
   otra.

   ```sh
   gh secret set RELEASE_APP_PRIVATE_KEY --env release --repo enrolamiento/enrolamiento-dotnet < clave.pem
   gh secret set RELEASE_APP_PRIVATE_KEY --env release --repo enrolamiento/enrolamiento-node < clave.pem
   rm clave.pem
   ```

3. Pruebe la clave nueva con `probar-app.yml` en los dos repositorios (abajo).
4. En la misma página de la App, borre la clave anterior (**Delete**). Hasta que la borre, las dos funcionan.

**Si la clave se expuso**, el orden cambia, porque GitHub no deja borrar la única clave de una App:

1. Genere la clave nueva (paso 1 de arriba).
2. Borre en seguida la clave expuesta (**Delete**): desde ese momento no sirve para nada.
3. Guarde la nueva en los dos secretos (paso 2 de arriba) y pruébela (paso 3).

Entre el segundo y el tercer paso no se puede etiquetar, y es lo que se quiere. Para cortar todo al instante, antes
incluso de generar la clave nueva, suspenda la instalación de la App: en la organización `enrolamiento` › Settings ›
GitHub Apps › `enrolamiento-etiquetas` › **Configure** › **Suspend**. Suspendida, ninguna clave obtiene un token; para
volver a publicar, **Unsuspend** en la misma página. Con la App suspendida, el job `release` falla en el primer paso,
antes de subir nada a nuget.org.

### Probar la App sin publicar

Pruebe la App con el flujo **Check the release App** (`.github/workflows/probar-app.yml`) antes de la primera
publicación, después de guardar una clave nueva y después de cambiar la regla de etiquetas: GitHub › Actions ›
**Check the release App** › **Run workflow**, sobre `main`. Espera la aprobación del environment `release`, como una
publicación, y recorre el mismo camino que el job `release`, sin nuget.org: pide un token de instalación con la misma
acción y las mismas entradas, comprueba que alcanza a este repositorio y a ningún otro, crea con él una etiqueta
anotada de prueba, `v0.0.0-prueba.<número de la corrida>`, sobre el HEAD de `main`, comprueba que existe y la borra.
La borra siempre, aunque un paso anterior haya fallado, y al final comprueba que ya no está.

- Si falla en «Installation token of the tagging App», la clave, la variable `RELEASE_APP_CLIENT_ID` o la instalación
  de la App están mal; corríjalas y vuelva a correrlo.
- Si falla en «Create the test tag», la regla de etiquetas no deja crearlas a la App: revise que la App sea la
  excepción de la regla.
- Si falla en «Delete the test tag» y la etiqueta quedó (`git ls-remote --tags origin 'v0.0.0-prueba.*'`), use
  **Re-run failed jobs** en esa misma ejecución: el intento nuevo usa el mismo nombre, encuentra la etiqueta, la
  comprueba y la borra. Mientras tanto no molesta: no es `vX.Y.Z`, así que no publica nada ni la toma
  `publicar-borradores.yml`.

La etiqueta de prueba dispara `ci.yml`, que corre en todo push, pero sus jobs se saltean para las etiquetas
`v0.0.0-prueba.<n>`: la etiqueta ya no existe cuando llegarían al checkout, y es el mismo commit de `main`.

## Cuando algo sale mal

**Si falla `checks`, `suite` o `verify`, o el revisor rechaza la aprobación.** No se publicó ni se creó nada.
Corrija en `main` si hace falta y vuelva a correr el flujo.

**Si nadie aprueba a tiempo.** El job `release` espera hasta 30 días, pero los artifacts `paquete` y `notas` duran 7:
pasado ese plazo `release` no tiene qué subir. Vuelva a correr el flujo desde Actions; arma y prueba el paquete otra
vez y vuelve a pedir la aprobación. No se creó nada.

**Si `release` falla al pedir el token o al comprobarlo** (falta la variable o el secreto, la clave no es de la App,
la App no está instalada en el repositorio o está suspendida). No se publicó nada. Corrija la configuración y use
**Re-run failed jobs**: `release` vuelve a pedir la aprobación y usa el mismo commit, el mismo paquete y las mismas
notas.

**Si `release` falla en NuGet** (`NUGET_USER` vacía o equivocada, la política de publicación de confianza que no
nombra este repositorio, el archivo o el environment). No se publicó nada. Corrija la configuración y use **Re-run
failed jobs**.

**Si el job `release` se cortó** después de subir el paquete (al subir el `.snupkg`, al crear la etiqueta, al crear el
borrador, o porque se cortó la conexión aunque nuget.org lo aceptó). Use **Re-run failed jobs**, dentro de los 7
días. El job no da por bueno lo que encuentre:

- antes de subir, baja de nuget.org el `.nuspec` de la versión
  (`https://api.nuget.org/v3-flatcontainer/enrolamiento/X.Y.Z/enrolamiento.nuspec`). Si no está (404), sube el
  paquete. Si está y su `repository commit` es el commit probado, no vuelve a subir el `.nupkg`: sube solo el
  `.snupkg`, con `--skip-duplicate`, por si no había llegado. Si declara otro commit, falla: un paquete que salió de
  otra corrida no se etiqueta. Si nuget.org no responde, falla sin subir nada; vuelva a correrlo;
- si la etiqueta ya existe sobre el commit probado, sigue; sobre otro commit, falla y no la mueve;
- si el GitHub Release ya existe, no crea otro.

Justo después de un corte, nuget.org puede tardar unos minutos en mostrar el `.nuspec` de una versión que ya aceptó:
el job lo da por ausente, la sube, y nuget.org responde 409. Espere a que la versión aparezca en
`https://api.nuget.org/v3-flatcontainer/enrolamiento/index.json` y vuelva a correr el job.

**Si nuget.org tiene la versión de otro commit** («nuget.org ya tiene X.Y.Z, del commit … y no de …»). Otra corrida
publicó esa versión desde otro commit, y una versión publicada no se reemplaza. Mire de qué commit salió (el mensaje
lo dice), prepare `X.Y.Z+1` y publíquela. Si la etiqueta `vX.Y.Z` no existe, esa versión queda sin etiqueta: no la
cree a mano.

**Si la etiqueta existe sobre otro commit** («La etiqueta vX.Y.Z ya existe sobre …»). No se mueve. Si nuget.org ya
tiene la versión de este commit, quedaron desparejas: avise en un issue y publique `X.Y.Z+1`.

**Si pasaron los 7 días y la versión quedó a medias** (en nuget.org, sin etiqueta o sin borrador). Ya no se puede
volver a correr el job. Si falta el borrador, créelo a mano desde el commit de la etiqueta (la regla no lo impide: la
etiqueta ya existe) y siga desde el paso 5:

```sh
git fetch origin tag vX.Y.Z && git checkout vX.Y.Z
dotnet run --project tools/ReleaseNotes -c Release -- X.Y.Z > notas.md
gh release create vX.Y.Z --verify-tag --draft --title vX.Y.Z --notes-file notas.md
```

Si falta la etiqueta, solo la App puede crearla. Si `main` sigue en el commit de esa corrida, vuelva a correr el
flujo `Release` con la misma versión: arma un paquete del mismo commit, encuentra la versión en nuget.org con ese
commit, no la vuelve a subir, y crea la etiqueta y el borrador. Si `main` avanzó, la corrida nueva prueba otro commit
y falla al ver la versión de nuget.org: publique `X.Y.Z+1`.
