# Enrolamiento

SDK oficial de la [API de Enrolamiento](https://developers.enrolamiento.cl) para .NET: certificación de emisores de
documentos tributarios electrónicos ante el SII, folios (CAF), certificados digitales, datos de empresas,
portabilidad y respaldos MiPyme. Arma la autenticación, clasifica los errores, reintenta lo que el contrato de la API
permite reintentar y verifica los webhooks. En .NET 8 no tiene dependencias; en .NET Framework y `netstandard2.0`,
solo `System.Text.Json`.

## Instalación

```sh
dotnet add package Enrolamiento
```

Requiere .NET Framework 4.6.2 o posterior, o .NET 8 o posterior (también cualquier runtime compatible con
`netstandard2.0`). Vea [Requisitos](#requisitos).

## Probar sin cuenta

El sandbox, `ClienteEnrolamiento.URL_DEL_SANDBOX` (`https://sandbox.enrolamiento.cl`), responde los ejemplos del
contrato, sin estado y sin tocar el SII. Acepta cualquier usuario y APIKey: use valores de prueba, nunca su APIKey
real. Es compartido y admite 5 llamadas por segundo.

```csharp
using Enrolamiento;

// El sandbox responde los ejemplos del contrato, sin estado: sirve cualquier usuario y APIKey de prueba.
using var cliente = new ClienteEnrolamiento(new OpcionesCliente
{
    UrlBase = ClienteEnrolamiento.URL_DEL_SANDBOX,
    Usuario = "11111111-1",
    Apikey = "cualquiera",
    Ambiente = Ambiente.Homologacion,
});

var estadisticas = await cliente.Certificaciones.V1.StatsAsync();
Console.WriteLine($"Certificaciones en el sandbox: {estadisticas?.Total}");
```

## Primera llamada

El cliente lee las credenciales de `ENROLAMIENTO_USUARIO` y `ENROLAMIENTO_APIKEY` si no se las pasa en
`OpcionesCliente` (`Usuario`, `Apikey`). En la API conviven dos RUT. El usuario es el RUT de su empresa, como
proveedor de software, el mismo con el que entra al portal del cliente; la APIKey es la «Llave de acceso» de
**Mi cuenta › API**. El RUT de cada llamada es el de la empresa cliente que usted certifica. No escriba la APIKey en
el código ni la mande al navegador.

```csharp
using Enrolamiento;

// Lee ENROLAMIENTO_USUARIO y ENROLAMIENTO_APIKEY del entorno. Sin Ambiente, ninguna operación que lo recibe sale.
using var cliente = new ClienteEnrolamiento(new OpcionesCliente { Ambiente = Ambiente.Homologacion });

// Una lectura de su cuenta, sin RUT ni ambiente: si responde, sus credenciales sirven.
var estadisticas = await cliente.Certificaciones.V1.StatsAsync();
Console.WriteLine($"Certificaciones de su cuenta: {estadisticas?.Total}");

try
{
    var certificacion = await cliente.Certificaciones.V1.ConsultarAsync(
        new CertificacionesV1ConsultarParametros { rut = "11111111-1" });
    Console.WriteLine(certificacion?.Estado);
}
catch (ErrorDeApi error) when (error.Status == 404)
{
    // Una empresa que todavía no se certifica con usted no tiene certificación: la API responde 404.
    Console.WriteLine("Esa empresa no tiene certificación.");
}
```

`Certificaciones.V1.StatsAsync` no recibe RUT: es lo primero que conviene probar. `ConsultarAsync` responde **404**
cuando la empresa todavía no tiene una certificación con su cuenta; no es una falla de sus credenciales ni del SDK.
Cree la certificación con `Certificaciones.V2.CrearAsync` y vuelva a consultar. El ejemplo decide por
`error.Status == 404` porque ese 404 no trae `Codigo`, solo el mensaje; con cualquier otro error, decida por `Codigo`
(ver [Errores](#errores)).

El cliente tiene un método por operación de la API, agrupados como en la
[referencia](https://developers.enrolamiento.cl/docs/referencia/):

| Grupo | Métodos |
|---|---|
| `Certificaciones.V1` | `ActualizarAsync`, `ActualizarCasillasIntercambioAsync`, `BuscarAsync`, `ConsultarAsync`, `CrearAsync`, `DeclararCumplimientoAsync`, `IniciarAsync`, `ReiniciarAsync`, `StatsAsync` |
| `Certificaciones.V2` | `ActualizarAsync`, `CrearAsync`, `IniciarAsync` |
| `Caf` | `AnulacionMasivaAnularAsync`, `AnulacionMasivaListarAsync`, `AnuladosAsync`, `AnularAsync`, `ConsultaAsync`, `DescargarAsync`, `DetalleFoliosAsync`, `DetalleFoliosTodosAsync`, `EstadoFoliosAsync`, `ListarAsync`, `OlvidarMemoriaAsync`, `ReobtenerAsync`, `VencidosAsync` |
| `Certificados` | `DescargarECertAsync`, `SolicitarAsync`, `ValidarAsync` |
| `Empresas` | `DatosAsync`, `PermisosAsync` |
| `Portabilidad` | `EstadoAsync`, `SesionesAsync` |
| `Respaldos` | `ConsultarAsync`, `DescargarAsync`, `ListarAsync` |

Cada método recibe una clase de parámetros con el nombre del grupo y del método (`CafListarParametros`,
`CertificacionesV1ConsultarParametros`), cuyas propiedades son los nombres de campo de la API, sin traducir (`rut`,
`tipoDocumento`, `Data`, `Contrasenna`): una errata no compila. Las propiedades que usted no asigna no se envían.
Devuelve la respuesta 200 como su modelo (`Certificacion?`, `Estadisticas?`, `bool?`…), con los nombres del contrato,
o `null` si la API respondió con éxito sin datos (un cuerpo vacío) o con el JSON `null`. Todos aceptan además
`OpcionesLlamada` y un `CancellationToken`.

## `Ambiente`

**Advertencia:** una operación que recibe `ambiente` corre en **producción** del SII si `ambiente` falta o la API no
lo reconoce. Por eso el SDK:

- acepta solo `Ambiente.Homologacion` (0) y `Ambiente.Produccion` (1), y lanza `ErrorDeConfiguracion` ante
  cualquier otro valor (`(Ambiente)2`), sin enviar el pedido;
- toma el `ambiente` de los parámetros de la llamada o, si falta, el de `OpcionesCliente.Ambiente`;
- no envía sin `ambiente` ninguna de las 15 operaciones que lo reciben (las de `Caf` salvo `OlvidarMemoriaAsync`,
  `Certificaciones.V1.ActualizarCasillasIntercambioAsync`, `Certificados.ValidarAsync` y `Empresas.PermisosAsync`):
  lanza `ErrorDeConfiguracion`.

Defina `Ambiente` en el cliente, siempre explícito: así ninguna llamada queda sin él. Cámbielo a
`Ambiente.Produccion` solo donde corresponde:

```csharp
using Enrolamiento;

using var cliente = new ClienteEnrolamiento(new OpcionesCliente { Ambiente = Ambiente.Homologacion });

// El certificado digital de la empresa, en base64, y su contraseña.
var pfx = Convert.ToBase64String(File.ReadAllBytes("certificado.pfx"));
var clave = Environment.GetEnvironmentVariable("CLAVE_DEL_PFX");

// El de la llamada gana al del cliente.
var cafs = await cliente.Caf.ListarAsync(new CafListarParametros
{
    rut = "11111111-1",
    tipoDocumento = 33,
    ambiente = Ambiente.Produccion,
    Data = pfx,
    Contrasenna = clave,
});
```

## Errores

Lo que lanza el SDK hereda de `EnrolamientoError`. Cuando la API respondió con un status que no es 2xx, o con un 2xx
que el SDK no puede leer, el error hereda además de `ErrorDeApi`, con `Status`, `Codigo`, `Subcodigo`, `Mensaje`, `Reintentable`, `Operacion`,
`Cabeceras`, `Cuerpo` y `UrlDeAyuda`, la dirección donde la guía explica ese `Codigo`.

| Clase | Cuándo |
|---|---|
| `ErrorDeNegocio` | La API rechazó el pedido, con código o sin él. También cualquier respuesta que no calza en las demás familias. |
| `ErrorDeAutenticacion` | HTTP 401: credenciales inválidas o ausentes. |
| `ErrorDeLimite` | HTTP 409 sin `X-Codigo-Error`: se excedió el límite de pedidos. El pedido no se ejecutó. |
| `ErrorDeTiempoAgotado` | HTTP 504 sin `X-Codigo-Error`: la capa de entrada cortó a los 60 segundos. El pedido puede seguir en curso. |
| `ErrorDeFramework` | Cuerpo JSON con `Message`: ruta, verbo o parámetro inválido, o una excepción no controlada. |
| `ErrorDeApi` | Un 2xx cuyo cuerpo no es JSON (por ejemplo, una página HTML de un intermediario), o un JSON que no es la respuesta de la operación. La operación pudo realizarse: verifique su resultado antes de repetirla. |
| `ErrorDeConexion` | No llegó respuesta: la conexión falló, venció `TimeoutMs` o el `Timeout` de su `HttpClient` (`TiempoAgotado` es `true`), o se canceló con su `CancellationToken` (`TiempoAgotado` es `false`). También al llamar a un cliente ya liberado con `Dispose()`: no se envió nada. |
| `ErrorDeConfiguracion` | El SDK no pudo armar el pedido (faltan credenciales o un parámetro requerido, falta `ambiente` o no es 0 ni 1, una opción fuera de rango) y no llamó a la API. También si falta el secreto de los webhooks. |
| `ErrorDeFirma` | Un webhook no pasó la verificación. |

Dos reglas más, que valen en todas las operaciones:

- **Un 2xx cuyo cuerpo no es JSON lanza `ErrorDeApi`**, la clase base y no una subclase: por ejemplo, la página HTML
  de un firewall o de un proxy que llegó con status 200, o un JSON cortado. Trae el `Status` 2xx, `Codigo`,
  `Subcodigo` y `Reintentable` en `null` y la respuesta completa en `Cabeceras` y `Cuerpo`, BOM incluido. La
  operación pudo realizarse: verifique su resultado antes de repetirla. El SDK **nunca** lo reintenta. Un JSON que
  no tiene la forma de la respuesta del método lanza también `ErrorDeApi`, con otro mensaje que dice lo mismo. Un 2xx
  «sin datos» (un cuerpo vacío, con solo blanco de JSON o con solo un BOM) no es un error: el método devuelve `null`.
- **`Mensaje` nunca trae HTML.** Si el texto que iba a quedar en `Mensaje` es una página HTML o XML, en su lugar va
  un texto fijo que lo dice, y el HTML sigue entero en `Cuerpo`.

**Decida por `Codigo`, nunca por el status HTTP ni por el texto del mensaje.** Los rechazos de negocio llegan casi
siempre como HTTP 500, también los que no son fallas, y el mensaje puede cambiar. La acción que corresponde a
cada código está en la guía [Errores y reintentos](https://developers.enrolamiento.cl/docs/errores-y-reintentos/).
Ningún mensaje del SDK copia el valor de un parámetro de texto ni una credencial.

```csharp
using Enrolamiento;

try
{
    await cliente.Certificaciones.V1.IniciarAsync(new CertificacionesV1IniciarParametros { rut = "11111111-1" });
}
catch (ErrorDeNegocio error) when (error.Codigo == "CERT_EXPIRADO")
{
    // El certificado está vencido: pida uno vigente a la empresa.
}
catch (ErrorDeConexion error) when (error.TiempoAgotado)
{
    // Sin respuesta: el pedido puede haberse ejecutado. Consulte antes de repetirlo.
}
```

## Reintentos

El SDK reintenta solo, con espera exponencial, lo que el contrato de la API dice que se puede repetir sin riesgo.
La decisión es por operación: cada una declara en el contrato si es idempotente y qué códigos se reintentan.

- **Sin respuesta** (`ErrorDeConexion` por una falla de red o por `TimeoutMs`) **o HTTP 504 sin
  `X-Codigo-Error`**: se reintenta solo si la operación es idempotente, porque el primer intento pudo ejecutarse.
- **Un error con código**: se reintenta si la operación lo lista entre los automáticos, respetando `Retry-After`.
  Un código que la operación no lista se reintenta solo si `X-Reintentable` es `si` y la operación es idempotente.
- **El límite de pedidos** (HTTP 409 sin código): no se reintenta por omisión. La API pide esperar 60 segundos y
  el SDK le suma hasta 10 al azar; eso supera `EsperaMaximaMs`. Con `EsperaMaximaMs = 70000` sí se reintenta.
- **Lo que cancela su `CancellationToken`** no se reintenta nunca, y con el token ya cancelado el pedido no se envía.

`Caf.DescargarAsync` timbra folios en el SII: tras una falla de red, un `TimeoutMs` vencido o un 504 sin código no
se repite, porque el primer intento pudo timbrar un CAF. Recupérelo con `Caf.ReobtenerAsync` antes de volver a
descargar, como explica la guía [Errores y reintentos](https://developers.enrolamiento.cl/docs/errores-y-reintentos/).

`MaxReintentos` (por omisión 2, de 0 a 10) y `TimeoutMs` (por omisión 65000, por intento) valen en el cliente y en
cada llamada; `EsperaMaximaMs` (por omisión 30000), solo en el cliente. Los tiempos van en milisegundos.

```csharp
using Enrolamiento;

using var cliente = new ClienteEnrolamiento(new OpcionesCliente
{
    Ambiente = Ambiente.Homologacion,
    MaxReintentos = 2,      // de 0 a 10; con 0 no reintenta nada
    EsperaMaximaMs = 30000, // un error que pide esperar más se lanza sin reintentar
    TimeoutMs = 65000,      // cada intento
});

// En una llamada: sin reintentos, otro tiempo de espera y un CancellationToken.
using var cancelar = new CancellationTokenSource(TimeSpan.FromMinutes(1));
var certificacion = await cliente.Certificaciones.V1.ConsultarAsync(
    new CertificacionesV1ConsultarParametros { rut = "11111111-1" },
    new OpcionesLlamada { MaxReintentos = 0, TimeoutMs = 20000 },
    cancelar.Token);
```

## Webhooks

`Webhooks.Verificar(cuerpoCrudo, leerCabecera)` comprueba la firma de una entrega con el secreto de
`ENROLAMIENTO_WEBHOOK_SECRETO` (**Mi cuenta › Webhooks**), o con el de `OpcionesVerificar.Secreto`, y devuelve su
evento; si no pasa, lanza `ErrorDeFirma`. Use el cuerpo crudo, tal como llegó; responda con un 2xx en menos de
10 segundos y deduplique por el `id` del evento. Una fecha que no existe en el calendario (el 30 de febrero, las
24:00) no pasa. El cuerpo se lee como UTF-8 estricto, sin un BOM inicial: un byte que no es UTF-8 válido, un
surrogate escapado sin pareja (`"\ud800"`) o `NaN` lanzan `ErrorDeFirma`; la API nunca los envía. Los eventos y sus campos están en la guía
[Webhooks](https://developers.enrolamiento.cl/docs/webhooks/).

`leerCabecera` es una función que recibe el nombre de una cabecera y devuelve su valor o `null`: sirve
`n => Request.Headers[n]` tanto en ASP.NET Core como en ASP.NET (.NET Framework). Hay también una sobrecarga que
recibe pares nombre-valor, como un `Dictionary<string, string>`.

### ASP.NET Core

`Request.EnableBuffering()` permite leer el cuerpo completo sin que otro componente lo pierda:

```csharp
using System;
using System.IO;
using System.Threading.Tasks;
using Enrolamiento;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("webhooks/enrolamiento")]
public class WebhooksController : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Recibir()
    {
        // El cuerpo crudo, byte a byte: no use [FromBody], que lo parsea antes de verificar la firma.
        Request.EnableBuffering();
        using var cuerpo = new MemoryStream();
        await Request.Body.CopyToAsync(cuerpo);
        Request.Body.Position = 0;

        EventoWebhook evento;
        try
        {
            // Lee el secreto de ENROLAMIENTO_WEBHOOK_SECRETO.
            evento = Webhooks.Verificar(cuerpo.ToArray(), n => Request.Headers[n]);
        }
        catch (ErrorDeFirma)
        {
            return BadRequest();
        }

        if (evento.Evento == "certificacion.finalizada")
        {
            Console.WriteLine("Certificación terminada: " + evento.Cuerpo.GetProperty("rut").GetString());
        }
        return NoContent();
    }
}
```

### ASP.NET (.NET Framework)

`Request.Headers` es un `NameValueCollection` y el cuerpo está en `Request.InputStream`. Un `IHttpHandler`, que se
registra en `web.config` como cualquier otro:

```csharp
using System.IO;
using System.Web;
using Enrolamiento;

public class WebhookEnrolamiento : IHttpHandler
{
    public bool IsReusable => true;

    public void ProcessRequest(HttpContext context)
    {
        var request = context.Request;
        byte[] cuerpo;
        using (var memoria = new MemoryStream())
        {
            request.InputStream.Position = 0;
            request.InputStream.CopyTo(memoria);
            cuerpo = memoria.ToArray();
        }

        try
        {
            // Request.Headers es un NameValueCollection: devuelve null si la cabecera no vino.
            var evento = Webhooks.Verificar(cuerpo, n => request.Headers[n]);
            context.Response.StatusCode = 204;
            if (evento.Evento == "certificacion.finalizada")
            {
                // Deduplique por evento.Cuerpo.GetProperty("id") y procese el aviso.
            }
        }
        catch (ErrorDeFirma)
        {
            context.Response.StatusCode = 400;
        }
    }
}
```

Para probar su receptor, `Webhooks.Firmar(cuerpo, secreto)` firma un cuerpo como lo hace la API y devuelve las dos
cabeceras que `Verificar` exige.

## Una sola instancia

Cree un `ClienteEnrolamiento` y reutilícelo en toda la aplicación, también entre pedidos simultáneos: así reutiliza
las conexiones. Sin `HttpClient` propio, todos los clientes comparten un mismo handler (en .NET 8, un
`SocketsHttpHandler` que renueva las conexiones cada 2 minutos para seguir los cambios de DNS): crear uno por
pedido no agota los sockets, pero una instancia basta.

`ClienteEnrolamiento` implementa `IDisposable`. `Dispose()` libera solo lo suyo: nunca el handler compartido ni el
`HttpClient` que usted le pasó. Sin `HttpClient` suyo, un pedido en curso al liberarlo termina con
`ErrorDeConexion`. Llamar a un cliente ya liberado también lanza `ErrorDeConexion`, sin enviar nada.

```csharp
// Program.cs: un cliente para toda la aplicación. Es seguro usarlo desde varios hilos a la vez.
builder.Services.AddSingleton(new ClienteEnrolamiento(new OpcionesCliente { Ambiente = Ambiente.Homologacion }));
```

En ASP.NET (.NET Framework), un campo estático:

```csharp
using Enrolamiento;

public static class Api
{
    // Una sola instancia para toda la aplicación.
    public static readonly ClienteEnrolamiento Cliente =
        new ClienteEnrolamiento(new OpcionesCliente { Ambiente = Ambiente.Homologacion });
}
```

En .NET Framework fuera de ASP.NET (una consola, un servicio de Windows), el handler compartido abre **2
conexiones** por servidor como máximo: es el `ServicePointManager.DefaultConnectionLimit` de omisión. El tercer
pedido simultáneo espera en cola a que se libere una, y esa espera cuenta para `TimeoutMs`: puede terminar en
`ErrorDeConexion` con `TiempoAgotado` sin que el pedido haya salido. Si hace pedidos en paralelo, suba el límite al
arrancar, o pase en `OpcionesCliente.HttpClient` un `HttpClient` configurado por usted. ASP.NET ya lo sube solo, y en
.NET 8 no hay límite.

```csharp
using System.Net;

// Al arrancar la consola o el servicio, antes del primer pedido a la API: más de 2 pedidos simultáneos.
ServicePointManager.DefaultConnectionLimit = 20;
```

El SDK es solo asíncrono (`…Async`) y usa `ConfigureAwait(false)` en todo `await`: si su código no es `async`,
`.GetAwaiter().GetResult()` no se cuelga, tampoco bajo el `SynchronizationContext` de ASP.NET o de WinForms.

```csharp
// Desde código sincrónico (un Page_Load, un controlador MVC 5 que no es async): no se cuelga.
var estadisticas = Api.Cliente.Certificaciones.V1.StatsAsync().GetAwaiter().GetResult();
```

## `HttpClient` propio e `IHttpClientFactory`

`OpcionesCliente.HttpClient` recibe un `HttpClient` suyo, por ejemplo para pasar por un proxy o sumar un handler de
registro. El SDK nunca lo libera, no usa su `BaseAddress` (la URL de cada pedido es la de `UrlBase`) y sus
`DefaultRequestHeaders` no reemplazan las que pone el SDK. Su `Timeout` también corta cada intento y cuenta como
`TiempoAgotado`: déjelo mayor que `TimeoutMs` (el de omisión, 100 segundos, lo es).

Con `IHttpClientFactory`, registre el cliente como cliente tipado; la fábrica administra el `HttpClient` y sus
handlers:

```csharp
// Un cliente tipado de IHttpClientFactory: el HttpClient y sus handlers los administra la fábrica.
builder.Services.AddHttpClient("enrolamiento")
    .AddTypedClient((http, servicios) => new ClienteEnrolamiento(new OpcionesCliente
    {
        Ambiente = Ambiente.Homologacion,
        HttpClient = http,
    }));
```

## Requisitos

- **.NET 8 o posterior:** usa el destino `net8.0`, sin dependencias.
- **.NET Framework 4.6.2 o posterior** y otros runtimes de `netstandard2.0`: usa el destino `netstandard2.0`, que
  depende de `System.Text.Json` 10 (y de lo que este arrastra: `System.Memory`, `System.Text.Encodings.Web` y
  otros).
- **.NET 6 y .NET 7**, ya sin soporte de Microsoft, también usan el destino `netstandard2.0`, y `System.Text.Json`
  10 avisa al compilar que «doesn't support net6.0» (o `net7.0`); con las advertencias como errores, el build falla.
  Para compilar igual, agregue `<SuppressTfmSupportBuildWarnings>true</SuppressTfmSupportBuildWarnings>` a su
  proyecto; lo recomendable es pasar a .NET 8 o posterior.
- **Binding redirects.** Un proyecto con formato SDK, o con `AutoGenerateBindingRedirects` activado, los genera solo.
  Una aplicación clásica que los mantiene a mano en `web.config` o `app.config` necesita estos, dentro de
  `<configuration>`, para la versión de `System.Text.Json` que trae el paquete (10.0.16); si instala una posterior,
  use las versiones de ensamblado de esa. Sin ellos, la primera llamada falla al cargar `System.Memory`,
  `System.Text.Encodings.Web` o `System.Text.Json`.

```xml
<runtime>
  <assemblyBinding xmlns="urn:schemas-microsoft-com:asm.v1">
    <dependentAssembly>
      <assemblyIdentity name="System.Memory" publicKeyToken="cc7b13ffcd2ddd51" culture="neutral" />
      <bindingRedirect oldVersion="0.0.0.0-4.0.5.0" newVersion="4.0.5.0" />
    </dependentAssembly>
    <dependentAssembly>
      <assemblyIdentity name="System.Text.Encodings.Web" publicKeyToken="cc7b13ffcd2ddd51" culture="neutral" />
      <bindingRedirect oldVersion="0.0.0.0-10.0.0.16" newVersion="10.0.0.16" />
    </dependentAssembly>
    <dependentAssembly>
      <assemblyIdentity name="System.Text.Json" publicKeyToken="cc7b13ffcd2ddd51" culture="neutral" />
      <bindingRedirect oldVersion="0.0.0.0-10.0.0.16" newVersion="10.0.0.16" />
    </dependentAssembly>
  </assemblyBinding>
</runtime>
```

- **Nombre fuerte.** El ensamblado `Enrolamiento` está firmado con nombre fuerte, así que una aplicación o una
  librería firmada puede referenciarlo. La clave (`Enrolamiento.snk`) es pública y está en el repositorio: da
  identidad al ensamblado, no seguridad.

## Versión del contrato

El SDK se genera del contrato OpenAPI publicado en https://developers.enrolamiento.cl/openapi.json. Esta versión
se generó de la **1.21.0** del contrato, la misma que expone `ClienteEnrolamiento.VERSION_DEL_CONTRATO`:

```csharp
Console.WriteLine($"Enrolamiento {ClienteEnrolamiento.VERSION}, contrato {ClienteEnrolamiento.VERSION_DEL_CONTRATO}");
```

La documentación de la API, con la referencia de cada operación y las guías, está en
https://developers.enrolamiento.cl.

## Soporte

- **Dudas de integración:** en las [Discussions](https://github.com/orgs/enrolamiento/discussions) de la organización.
- **Un error del SDK:** abra un [issue](https://github.com/enrolamiento/enrolamiento-dotnet/issues) con la versión
  del SDK (`ClienteEnrolamiento.VERSION`), la de .NET, la operación y el código de error.
- **Algo de su cuenta** (credenciales, cobros, una certificación o una empresa en particular): soporte@enrolamiento.cl.
- **Una vulnerabilidad:** repórtela en privado, como dice la
  [política de seguridad](https://github.com/enrolamiento/.github/blob/main/SECURITY.md).

Los issues y las discusiones son públicos: no pegue su APIKey, certificados ni RUT de clientes.

Para trabajar en el SDK, vea
[CONTRIBUTING.md](https://github.com/enrolamiento/enrolamiento-dotnet/blob/main/CONTRIBUTING.md).

## Licencia

MIT.
