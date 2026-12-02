# Publicar una versión

Para quien mantiene el SDK. Cómo se trabaja en el repositorio está en [CONTRIBUTING.md](CONTRIBUTING.md).

## Lo que se configura una vez

- En nuget.org, una política de **trusted publishing** para el dueño del paquete (la organización `Enrolamiento`):
  dueño del repositorio `enrolamiento`, repositorio `enrolamiento-dotnet`, archivo `release.yml` y environment
  `release`. Renombrar el archivo o el environment la rompe. Si la política queda «temporalmente activa», se vuelve
  permanente con la primera publicación; sin publicar en 7 días se desactiva y hay que reactivarla en nuget.org.
- En GitHub, el environment `release` con el usuario como **revisor obligatorio** (sin «Prevent self-review» si es
  el único revisor), solo para etiquetas `v*` («Deployment branches and tags»), y la variable de environment
  `NUGET_USER` con el nombre de perfil de nuget.org de la cuenta que creó la política (`enrolabot`), no su correo.
  Desmarque **«Allow administrators to bypass configured protection rules»**: marcada, un administrador del
  repositorio puede correr `publish` sin la aprobación, y la aprobación es el único paso humano antes de nuget.org.

## Cada versión

1. Suba la versión en `VersionDelPaquete` (`Directory.Build.props`), en `ClienteEnrolamiento.VERSION`
   (`src/Enrolamiento/ClienteEnrolamiento.cs`) y en `ConstantesTests`: las pruebas y
   `tests/PackageTest` fallan si no coinciden.
   En `CHANGELOG.md`, cambie el título `## Sin publicar` por el de la versión, con la fecha del día en que etiqueta:
   `## X.Y.Z - AAAA-MM-DD`. Si la fecha cambia antes de etiquetar, corríjala en un commit. El flujo `Release` falla
   antes de publicar si el CHANGELOG no tiene ese título con fecha
   (`dotnet run --project tools/ReleaseNotes -- --verificar X.Y.Z`). Para la 0.1.0 la versión ya está: solo falta
   el título del CHANGELOG.
2. Con la integración continua en verde sobre `main`, etiquete el commit: `git tag vX.Y.Z && git push origin vX.Y.Z`.
3. El flujo `Release` (`.github/workflows/release.yml`) vuelve a comprobar todo antes de publicar: que la etiqueta
   sea `VersionDelPaquete`, el título del CHANGELOG, el contrato en formato canónico, `generate --check`,
   `dotnet build -c Release` y las dos corridas de `dotnet test` con los vectores `vectors-v1`. Arma el paquete
   (determinista, con SourceLink al commit y los símbolos en un `.snupkg`) y lo prueba con `tests/PackageTest`, que
   también revisa el `.nuspec`. En Windows corre la suite en `net48` y `PackageTest` en `net8.0` y `net48` con ese
   mismo paquete.
4. El job `publish` **espera la aprobación** del environment `release`: el revisor la da en la ejecución del flujo,
   en GitHub › Actions › **Review deployments**. NuGet no tiene versiones en espera, así que esta aprobación es el
   paso humano: sin ella nada llega a nuget.org, y rechazarla no publica nada (abajo, qué hacer después). Apruebe
   dentro de los **7 días** que dura el artifact `paquete` de la ejecución: pasado ese plazo `publish` no tiene qué
   subir, y hay que volver a etiquetar. Aprobado, el job cambia su token de
   OIDC por una API key de NuGet que dura una hora (`NuGet/login`, publicación de confianza; el repositorio no
   guarda ningún token) y sube el `.nupkg` y el `.snupkg` con `dotnet nuget push`. Una versión subida a nuget.org no
   se borra: solo se puede ocultar de la búsqueda (*unlist*).
5. Después de publicar, el mismo flujo crea un **borrador** de GitHub Release titulado con la etiqueta y con la
   sección de esa versión del `CHANGELOG.md` como notas (`dotnet run --project tools/ReleaseNotes -- X.Y.Z`).
   NuGet valida e indexa el paquete en unos minutos: cuando
   `https://api.nuget.org/v3-flatcontainer/enrolamiento/index.json` muestre la versión, publique el borrador de
   GitHub Release.
6. Con la versión publicada, en un commit: pase las líneas de `src/Enrolamiento/PublicAPI.Unshipped.txt` y de
   `src/Enrolamiento/Generated/PublicAPI.Unshipped.txt` a `src/Enrolamiento/PublicAPI.Shipped.txt` (y corra
   `dotnet run --project tools/Generator -- generate`, que ya no repite lo enviado), y ponga la versión recién
   publicada en `PackageValidationBaselineVersion`, con `EnablePackageValidation` (se activa por primera vez después
   de la 0.1.0). Lo que cambie después se anota en una sección `## Sin publicar` nueva, arriba de la publicada.

## Cuando algo sale mal

Si el flujo falla antes de `publish`, no se publicó nada: corrija en `main`, borre la etiqueta
(`git push origin :refs/tags/vX.Y.Z` y `git tag -d vX.Y.Z`) y vuelva a etiquetar. Si falla en `publish` por la
política o por `NUGET_USER`, corrija la configuración y use **Re-run failed jobs**: no hace falta otra etiqueta.

**Si nadie aprobó a tiempo.** Pasados los 7 días el artifact `paquete` ya no está y `publish` no puede correr. Borre la
etiqueta y vuelva a etiquetar el mismo commit: el flujo arma y prueba el paquete otra vez y vuelve a pedir la
aprobación.

**Si el revisor rechazó el deployment.** `publish` termina rechazado, no sube nada y `github-release` no corre. Si el
rechazo fue porque algo está mal, corrija en `main`, borre la etiqueta y vuelva a etiquetar. Si fue un error y el
paquete está bien, use **Re-run failed jobs** dentro de los 7 días: `publish` vuelve a esperar la aprobación, con el
mismo paquete.

**Si la versión quedó en nuget.org y el flujo no terminó.** `dotnet nuget push` va sin `--skip-duplicate` a propósito:
si la versión ya existe, nuget.org responde 409 y el job falla. Un 409 ruidoso es mejor que dar por publicado un
paquete que pudo salir de otra corrida. Por eso, una vez que el `.nupkg` llegó (la versión aparece en
`https://api.nuget.org/v3-flatcontainer/enrolamiento/index.json`), volver a correr `publish` falla siempre. Una versión
publicada no se reemplaza: termine a mano lo que faltó.

- Si `publish` terminó bien y falló `github-release`: **Re-run failed jobs**, que corre solo `github-release`.
- Si `publish` falló después de subir el `.nupkg` (por ejemplo, al subir el `.snupkg`, o porque se cortó la conexión
  aunque nuget.org lo aceptó): no lo vuelva a correr. Baje el artifact `paquete` de la ejecución (dentro de los 7 días)
  y suba su `.snupkg` en nuget.org › **Upload**, con la cuenta dueña del paquete; es el mismo archivo de la corrida,
  así que si ya estaba no cambia nada. Después cree el borrador de GitHub Release que `github-release` no llegó a
  crear, desde el commit de la etiqueta:

  ```sh
  dotnet run --project tools/ReleaseNotes -c Release -- X.Y.Z > notas.md
  gh release create vX.Y.Z --verify-tag --draft --title vX.Y.Z --notes-file notas.md
  ```

  y siga desde el paso 5.
