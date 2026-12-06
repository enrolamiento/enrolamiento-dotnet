using System;
using System.Collections.Generic;
using Xunit;

namespace Enrolamiento.Tests
{
    public class ErrorsTests
    {
        private const string Operacion = "certificaciones_v1_consultar";
        private const string Guia = "https://developers.enrolamiento.cl/docs/errores-y-reintentos/";

        private static Dictionary<string, string> Cabeceras(params string[] pares)
        {
            var cabeceras = new Dictionary<string, string>();
            for (var i = 0; i < pares.Length; i += 2) cabeceras[pares[i]] = pares[i + 1];
            return cabeceras;
        }

        private static ErrorDeApi Clasificar(int status, string cuerpo, params string[] cabeceras) =>
            ClasificadorDeErrores.Clasificar(Operacion, status, Cabeceras(cabeceras), cuerpo);

        [Fact]
        public void Status409SinCodigoEsErrorDeLimite()
        {
            var error = Assert.IsType<ErrorDeLimite>(Clasificar(409, ""));
            Assert.Equal(60000, error.ReintentarEnMs);
            Assert.Equal(409, error.Status);
            Assert.Null(error.Codigo);
            Assert.Equal("Se excedió el número de pedidos permitido.", error.Mensaje);
            Assert.Equal(Operacion, error.Operacion);
            Assert.Equal(Guia, error.UrlDeAyuda);
        }

        [Fact]
        public void Status409ConCodigoEsErrorDeNegocio()
        {
            var error = Assert.IsType<ErrorDeNegocio>(
                Clasificar(409, "CERT_EN_PROCESO:Hay un proceso en curso.", "X-Codigo-Error", "CERT_EN_PROCESO"));
            Assert.Equal("CERT_EN_PROCESO", error.Codigo);
            Assert.Equal("Hay un proceso en curso.", error.Mensaje);
            Assert.Equal(Guia + "#error-CERT_EN_PROCESO", error.UrlDeAyuda);
        }

        [Theory]
        [InlineData("{\"Message\":\"Authorization has been denied for this request.\"}", "Authorization has been denied for this request.")]
        [InlineData("", "La API rechazó las credenciales.")]
        [InlineData("{\"Message\":\"\"}", "La API rechazó las credenciales.")]
        [InlineData("No autorizado", "No autorizado")]
        public void Status401EsErrorDeAutenticacion(string cuerpo, string mensaje)
        {
            var error = Assert.IsType<ErrorDeAutenticacion>(Clasificar(401, cuerpo));
            Assert.Equal(mensaje, error.Mensaje);
            Assert.Null(error.Codigo);
        }

        [Fact]
        public void Status504SinCodigoEsErrorDeTiempoAgotado()
        {
            var error = Assert.IsType<ErrorDeTiempoAgotado>(Clasificar(504, "<html>Gateway Timeout</html>"));
            Assert.Equal(
                "La capa de entrada cortó el pedido a los 60 segundos; el pedido puede seguir en curso.", error.Mensaje);
        }

        [Fact]
        public void Status504ConCodigoEsErrorDeNegocio()
        {
            var error = Assert.IsType<ErrorDeNegocio>(
                Clasificar(504, "SII_ERROR_CXN:El SII no respondió.", "X-Codigo-Error", "SII_ERROR_CXN"));
            Assert.Equal("SII_ERROR_CXN", error.Codigo);
            Assert.Equal("El SII no respondió.", error.Mensaje);
        }

        [Fact]
        public void CodigoEnCabeceraConSubcodigoEnElCuerpo()
        {
            var error = Assert.IsType<ErrorDeNegocio>(
                Clasificar(500, "CAF_UNKNOWN:SUB:texto", "X-Codigo-Error", "CAF_UNKNOWN"));
            Assert.Equal("CAF_UNKNOWN", error.Codigo);
            Assert.Equal("SUB", error.Subcodigo);
            Assert.Equal("texto", error.Mensaje);
        }

        [Fact]
        public void CodigoEnCabeceraYCuerpoSinElCodigo()
        {
            var error = Assert.IsType<ErrorDeNegocio>(
                Clasificar(500, "Error desconocido del SII.", "X-Codigo-Error", "UKN", "X-Reintentable", "desconocido"));
            Assert.Equal("UKN", error.Codigo);
            Assert.Null(error.Subcodigo);
            Assert.Equal("Error desconocido del SII.", error.Mensaje);
            Assert.Equal("desconocido", error.Reintentable);
        }

        [Theory]
        [InlineData(" SI ", "si")]
        [InlineData("no", "no")]
        [InlineData("Desconocido", "desconocido")]
        [InlineData("talvez", null)]
        [InlineData("", null)]
        // Minúsculas solo en ASCII: «İ» (U+0130) y «ı» (U+0131) no son «i», con ninguna cultura.
        [InlineData("S\u0130", null)]
        [InlineData("s\u0131", null)]
        [InlineData("DESCONOC\u0130DO", null)]
        public void XReintentableSeNormalizaOQuedaNulo(string valor, string? esperado)
        {
            var error = Clasificar(500, "UKN:x", "X-Codigo-Error", "UKN", "X-Reintentable", valor);
            Assert.Equal(esperado, error.Reintentable);
        }

        [Fact]
        public void SinXReintentableQuedaNulo() =>
            Assert.Null(Clasificar(500, "UKN:x", "X-Codigo-Error", "UKN").Reintentable);

        [Fact]
        public void LasCabecerasSeLeenSinImportarMayusculas()
        {
            var error = Clasificar(500, "UKN:x", "x-codigo-error", " UKN ", "x-reintentable", "si");
            Assert.Equal("UKN", error.Codigo);
            Assert.Equal("x", error.Mensaje);
            Assert.Equal("si", error.Reintentable);
        }

        [Theory]
        [InlineData("RUT_INVALIDO:El RUT no es válido.", "RUT_INVALIDO", null, "El RUT no es válido.")]
        [InlineData("CERT_ERROR:CERT_REVOCADO:El certificado fue revocado.", "CERT_ERROR", "CERT_REVOCADO", "El certificado fue revocado.")]
        [InlineData("COD:línea uno\nlínea dos\n", "COD", null, "línea uno\nlínea dos\n")]
        public void CodigoSoloEnElCuerpo(string cuerpo, string codigo, string? subcodigo, string mensaje)
        {
            var error = Assert.IsType<ErrorDeNegocio>(Clasificar(500, cuerpo));
            Assert.Equal(codigo, error.Codigo);
            Assert.Equal(subcodigo, error.Subcodigo);
            Assert.Equal(mensaje, error.Mensaje);
            Assert.Null(error.Reintentable);
        }

        [Theory]
        [InlineData("{\"Message\":\"x\"}", "x")]
        [InlineData("  {\"Message\":\"No HTTP resource was found.\"}", "No HTTP resource was found.")]
        [InlineData("{\"Message\":\"\"}", "La API respondió con un error sin mensaje.")]
        public void JsonConMessageEsErrorDeFramework(string cuerpo, string mensaje)
        {
            var error = Assert.IsType<ErrorDeFramework>(Clasificar(404, cuerpo));
            Assert.Null(error.Codigo);
            Assert.Equal(mensaje, error.Mensaje);
        }

        [Theory]
        [InlineData(401)]
        [InlineData(404)]
        public void MessageConUnSurrogateEscapadoSueltoNoLanza(int status)
        {
            // JSON válido; Node lo lee como texto y lo clasifica por Message. GetString() no lo decodifica: se deja la
            // secuencia de escape tal cual.
            var error = Clasificar(status, "{\"Message\":\"a\\ud800b\"}");
            Assert.IsType(status == 401 ? typeof(ErrorDeAutenticacion) : typeof(ErrorDeFramework), error);
            Assert.Equal("a\\ud800b", error.Mensaje);
        }

        [Theory]
        [InlineData(401)]
        [InlineData(404)]
        public void CuerpoConUnSurrogateCrudoSueltoNoLanza(int status)
        {
            // Node lo lee como texto y lo clasifica por Message; aquí el surrogate suelto se reemplaza por U+FFFD.
            var error = Clasificar(status, "{\"Message\":\"a\ud800b\"}");
            Assert.IsType(status == 401 ? typeof(ErrorDeAutenticacion) : typeof(ErrorDeFramework), error);
            Assert.Equal("a�b", error.Mensaje);
        }

        [Fact]
        public void TextoConUnSurrogateCrudoSueltoNoLanza()
        {
            var error = Assert.IsType<ErrorDeNegocio>(Clasificar(500, "COD:a\ud800b"));
            Assert.Equal("COD", error.Codigo);
            Assert.Equal("a\ud800b", error.Mensaje);
        }

        [Theory]
        [InlineData("{\"error\":\"x\"}", "{\"error\":\"x\"}")]
        [InlineData("{\"Message\":1}", "{\"Message\":1}")]
        [InlineData("{no es json", "{no es json")]
        [InlineData("Ocurrió un error.", "Ocurrió un error.")]
        [InlineData("", "La API respondió con un error sin mensaje.")]
        [InlineData("  \n", "La API respondió con un error sin mensaje.")]
        [InlineData("minusculas:no es codigo", "minusculas:no es codigo")]
        public void ElRestoEsErrorDeNegocioSinCodigo(string cuerpo, string mensaje)
        {
            var error = Assert.IsType<ErrorDeNegocio>(Clasificar(400, cuerpo));
            Assert.Null(error.Codigo);
            Assert.Null(error.Subcodigo);
            Assert.Equal(mensaje, error.Mensaje);
            Assert.Equal(Guia, error.UrlDeAyuda);
        }

        [Fact]
        public void HtmlCon403EsErrorDeNegocioSinCodigo()
        {
            const string html = "<html><head><title>403 Forbidden</title></head><body>Request blocked.</body></html>";
            var error = Assert.IsType<ErrorDeNegocio>(Clasificar(403, html, "Content-Type", "text/html"));
            Assert.Equal(403, error.Status);
            Assert.Null(error.Codigo);
            Assert.False(string.IsNullOrWhiteSpace(error.Mensaje));
            Assert.Equal(html, error.Cuerpo);
        }

        [Fact]
        public void LaUrlDeAyudaCodificaElCodigo() =>
            Assert.Equal(Guia + "#error-COD%231", Clasificar(500, "COD#1:x", "X-Codigo-Error", "COD#1").UrlDeAyuda);

        [Fact]
        public void ConservaCabecerasYCuerpo()
        {
            var cabeceras = Cabeceras("X-Codigo-Error", "UKN", "Content-Type", "text/plain");
            var error = ClasificadorDeErrores.Clasificar(Operacion, 500, cabeceras, "UKN:x");
            Assert.Equal("text/plain", error.Cabeceras["Content-Type"]);
            Assert.Equal("UKN:x", error.Cuerpo);
        }

        [Fact]
        public void ElMensajeDeLaExcepcionDiceOperacionStatusYCodigo()
        {
            Assert.Equal(
                "certificaciones_v1_consultar (HTTP 500) CERT_ERROR:CERT_EXPIRADO: El certificado está vencido.",
                Clasificar(500, "CERT_ERROR:CERT_EXPIRADO:El certificado está vencido.", "X-Codigo-Error", "CERT_ERROR").Message);
            Assert.Equal("certificaciones_v1_consultar (HTTP 500): Ocurrió un error.", Clasificar(500, "Ocurrió un error.").Message);
        }

        [Fact]
        public void Jerarquia()
        {
            foreach (var tipo in new[] { typeof(ErrorDeNegocio), typeof(ErrorDeAutenticacion), typeof(ErrorDeLimite),
                         typeof(ErrorDeTiempoAgotado), typeof(ErrorDeFramework) })
            {
                Assert.Equal(typeof(ErrorDeApi), tipo.BaseType);
            }
            foreach (var tipo in new[] { typeof(ErrorDeConfiguracion), typeof(ErrorDeConexion), typeof(ErrorDeFirma),
                         typeof(ErrorDeApi) })
            {
                Assert.Equal(typeof(EnrolamientoError), tipo.BaseType);
            }
            Assert.Equal(typeof(Exception), typeof(EnrolamientoError).BaseType);
        }

        [Theory]
        [InlineData(true, "certificaciones_v1_consultar: se agotó el tiempo de espera sin respuesta de la API. La API pudo recibirlo: consulte su estado antes de repetirlo.")]
        [InlineData(false, "certificaciones_v1_consultar: falló la conexión con la API y no llegó respuesta. La API pudo recibirlo: consulte su estado antes de repetirlo.")]
        public void ErrorDeConexion(bool tiempoAgotado, string mensaje)
        {
            var causa = new InvalidOperationException("causa");
            var error = new ErrorDeConexion(Operacion, tiempoAgotado, causa);
            Assert.Equal(Operacion, error.Operacion);
            Assert.Equal(tiempoAgotado, error.TiempoAgotado);
            Assert.Equal(mensaje, error.Message);
            Assert.Same(causa, error.InnerException);
        }

        [Theory]
        [InlineData(true, "se canceló el pedido con el CancellationToken")]
        [InlineData(false, "el cliente se liberó (Dispose)")]
        public void ErrorDeConexionCanceladoOLiberadoNoEsTiempoAgotado(bool cancelado, string mensaje)
        {
            var motivo = cancelado ? MotivoDeConexion.Cancelado : MotivoDeConexion.Liberado;
            var error = new ErrorDeConexion(Operacion, motivo, null);
            Assert.False(error.TiempoAgotado);
            Assert.Equal(motivo, error.Motivo);
            Assert.StartsWith(Operacion + ": " + mensaje, error.Message);
            Assert.Contains("consulte su estado antes de repetirlo", error.Message);
        }

        [Fact]
        public void ErrorDeConexionSinOperacion()
        {
            var error = new ErrorDeConexion(null, tiempoAgotado: true);
            Assert.Null(error.Operacion);
            Assert.Equal("Se agotó el tiempo de espera sin respuesta de la API. La API pudo recibirlo: consulte su estado antes de repetirlo.", error.Message);
        }

        [Fact]
        public void ErroresConMensaje()
        {
            Assert.Equal("m", new ErrorDeConfiguracion("m").Message);
            Assert.Equal("m", new ErrorDeFirma("m").Message);
        }

        // ---- HTML en el mensaje (sdk-conformance, GUIDELINES §5 «HTML») ----

        // Los textos fijos de GUIDELINES §5 «Los textos fijos»: exactos, los vectores comparan el texto completo.
        private const string HtmlConMensaje =
            "El mensaje del error viene en HTML y no se muestra aquí; la respuesta completa está en el error.";
        private const string HtmlDeIntermediario =
            "La API respondió con una página HTML y no con un error de la API; puede venir de un intermediario, como un firewall o un proxy.";
        private const string SinMensaje = "La API respondió con un error sin mensaje.";

        [Theory]
        // La tabla de la tarea: la misma que en Node 0.7.0.
        [InlineData("<header>x", false)]
        [InlineData("<bodyguard>", false)]
        [InlineData("texto <html", true)]
        [InlineData("<HTML>", true)]
        [InlineData("\uFEFF<!doctype html>", true)]
        [InlineData("\u00A0<!DOCTYPE html>", true)]
        [InlineData("\u2003<p>", false)]
        [InlineData("\u2003<html>", true)]
        [InlineData("<?xml version=\"1.0\"?>", true)]
        [InlineData("<head>", true)]
        [InlineData("x <head>", false)]
        // Blanco al comienzo: ASCII, NUL, U+00A0 y el BOM.
        [InlineData("\0\t\n\r\v\f <head>", true)]
        [InlineData("\uFEFF\u00A0 <?XML version=\"1.0\"?>", true)]
        // U+2003 no es blanco: tras él no decide el comienzo, decide «html o body en cualquier parte».
        [InlineData("\u2003<head><title>x</title></head>", false)]
        [InlineData("\u2003<!doctype html>", false)]
        // La etiqueta termina en un espacio ASCII, `>`, `/` o el fin del texto.
        [InlineData("<body/>", true)]
        [InlineData("<html lang=\"es\">", true)]
        [InlineData("x<body\v>", true)]
        [InlineData("x<body\f>", true)]
        [InlineData("<html", true)]
        [InlineData("x <BODY", true)]
        // Un espacio que no es ASCII, o un NUL, después del nombre no cierra la etiqueta.
        [InlineData("x <html\u00A0>", false)]
        [InlineData("x <body\u2003>", false)]
        [InlineData("x <html\0>", false)]
        [InlineData("x <htmlx>", false)]
        // Las mayúsculas no importan, solo en ASCII: las letras de ancho completo no son la etiqueta.
        [InlineData("x <BOdY>", true)]
        [InlineData("x <\uFF48\uFF54\uFF4D\uFF4C>", false)]
        [InlineData("", false)]
        [InlineData("texto plano", false)]
        // Un salto de línea antes de la etiqueta: `^` es el comienzo del texto, no el de una línea.
        [InlineData("x\n<head>", false)]
        [InlineData("x\n<body>", true)]
        public void EsMarcado(string texto, bool esperado) =>
            Assert.Equal(esperado, ClasificadorDeErrores.EsMarcado(texto));

        [Theory]
        // Con IgnoreCase y CultureInvariant, .NET iguala el signo kelvin (U+212A) con «k» y la s larga (U+017F) con
        // «s»; ninguna de las etiquetas lleva esas letras, pero «html» lleva «h», «t», «m» y «l», y «body» lleva
        // «b», «o», «d» e «y»: ninguna letra que no sea ASCII puede pasar por ellas.
        [InlineData("x <\u0130tml>")]
        [InlineData("x <\u0131tml>")]
        [InlineData("x <htm\u0130>")]
        [InlineData("x <bod\u0131>")]
        [InlineData("x <html\u212A>")]
        [InlineData("\u017F<head>")]
        [InlineData("<\u212Aead>")]
        [InlineData("<!doctyp\u0131 html>")]
        [InlineData("<?xm\u0131 version=\"1.0\"?>")]
        public void EsMarcadoSoloIgualaMayusculasAscii(string texto) =>
            Assert.False(ClasificadorDeErrores.EsMarcado(texto));

        [Fact]
        public void EsMarcadoIgnoraMayusculasSinImportarLaCulturaDelHilo()
        {
            // En turco, «I» en minúscula es «\u0131» (U+0131): una comparación según la cultura no iguala «<HTML>» con «html».
            var cultura = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
                Assert.True(ClasificadorDeErrores.EsMarcado("x <HTML>"));
                Assert.True(ClasificadorDeErrores.EsMarcado("<HEAD>"));
                Assert.True(ClasificadorDeErrores.EsMarcado("<?XML?>"));
                Assert.True(ClasificadorDeErrores.EsMarcado("<!DOCTYPE html>"));
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = cultura;
            }
        }

        [Fact]
        public void EsMarcadoEsLineal()
        {
            // Con cuatro veces más blanco antes de un texto que no es marcado, tarda menos de ocho veces más. Se compara
            // n con 4n en la misma máquina; el mínimo de cinco corridas quita las pausas del recolector, y los 50 ms
            // sueltos cubren la resolución del reloj. Un costo cuadrático tarda unas 16 veces más con 4n.
            double Tiempo(int n)
            {
                var texto = string.Concat(System.Linq.Enumerable.Repeat(" \u00A0\uFEFF", n)) + "x";
                var minimo = double.MaxValue;
                for (var corrida = 0; corrida < 5; corrida++)
                {
                    var reloj = System.Diagnostics.Stopwatch.StartNew();
                    Assert.False(ClasificadorDeErrores.EsMarcado(texto));
                    minimo = Math.Min(minimo, reloj.Elapsed.TotalMilliseconds);
                }
                return minimo;
            }
            const int n = 7000;
            Assert.True(Tiempo(4 * n) < 8 * Tiempo(n) + 50);
        }

        [Fact]
        public void CodigoEnCabeceraYHtmlTrasElCodigoDaHtmlConMensaje()
        {
            const string cuerpo = "X:<html><body>…</body></html>";
            var error = Assert.IsType<ErrorDeNegocio>(Clasificar(500, cuerpo, "X-Codigo-Error", "X"));
            Assert.Equal("X", error.Codigo);
            Assert.Equal(HtmlConMensaje, error.Mensaje);
            Assert.Equal(cuerpo, error.Cuerpo);
        }

        [Fact]
        public void CodigoEnCabeceraYCuerpoHtmlSinElCodigoDaHtmlConMensaje()
        {
            var error = Clasificar(500, "<!DOCTYPE html><title>x</title>", "X-Codigo-Error", "UKN");
            Assert.Equal("UKN", error.Codigo);
            Assert.Equal(HtmlConMensaje, error.Mensaje);
        }

        [Fact]
        public void CodigoYSubcodigoEnElCuerpoConHtmlDespuesDaHtmlConMensaje()
        {
            var error = Assert.IsType<ErrorDeNegocio>(Clasificar(500, "UKN:UNKNOWN_ERROR_CAF: <body>x</body>"));
            Assert.Equal("UKN", error.Codigo);
            Assert.Equal("UNKNOWN_ERROR_CAF", error.Subcodigo);
            Assert.Equal(HtmlConMensaje, error.Mensaje);
        }

        [Fact]
        public void Un500SinCodigoConCuerpoHtmlDaHtmlDeIntermediario()
        {
            const string cuerpo = "<html><body><h1>Request Rejected</h1></body></html>";
            var error = Assert.IsType<ErrorDeNegocio>(Clasificar(500, cuerpo));
            Assert.Null(error.Codigo);
            Assert.Equal(HtmlDeIntermediario, error.Mensaje);
            Assert.Equal(cuerpo, error.Cuerpo);
        }

        [Fact]
        public void Un502SinCodigoConHtmlTrasUnTextoDaHtmlDeIntermediario() =>
            Assert.Equal(HtmlDeIntermediario, Clasificar(502, "Bad Gateway <html>").Mensaje);

        [Fact]
        public void HtmlCon403DaHtmlDeIntermediario()
        {
            const string html = "<html><head><title>403 Forbidden</title></head><body>Request blocked.</body></html>";
            var error = Assert.IsType<ErrorDeNegocio>(Clasificar(403, html, "Content-Type", "text/html"));
            Assert.Equal(HtmlDeIntermediario, error.Mensaje);
            Assert.DoesNotContain("Forbidden", error.Message);
        }

        [Fact]
        public void Un404ConMessageHtmlEsErrorDeFrameworkConHtmlConMensaje()
        {
            const string cuerpo = "{\"Message\":\"<html>…</html>\"}";
            var error = Assert.IsType<ErrorDeFramework>(Clasificar(404, cuerpo));
            Assert.Equal(HtmlConMensaje, error.Mensaje);
            Assert.Equal(cuerpo, error.Cuerpo);
        }

        [Fact]
        public void Un409SinCodigoConHtmlDaElTextoPorOmisionDelLimite()
        {
            var error = Assert.IsType<ErrorDeLimite>(Clasificar(409, "<html><body>Too many</body></html>"));
            Assert.Equal("Se excedió el número de pedidos permitido.", error.Mensaje);
        }

        [Theory]
        [InlineData("{\"Message\":\"<html>x</html>\"}")]
        [InlineData("  <html><body>401</body></html>  ")]
        public void Un401ConHtmlDaElTextoPorOmisionDel401(string cuerpo)
        {
            var error = Assert.IsType<ErrorDeAutenticacion>(Clasificar(401, cuerpo));
            Assert.Equal("La API rechazó las credenciales.", error.Mensaje);
        }

        [Fact]
        public void Un504SinCodigoConHtmlDaSuTextoFijoDeSiempre() =>
            Assert.Equal(
                "La capa de entrada cortó el pedido a los 60 segundos; el pedido puede seguir en curso.",
                Clasificar(504, "<html>Gateway Timeout</html>").Mensaje);

        [Fact]
        public void UnMensajeVacioOEnBlancoSigueDandoElTextoPorOmisionDeSuFamilia()
        {
            Assert.Equal(SinMensaje, Clasificar(500, "UKN:", "X-Codigo-Error", "UKN").Mensaje);
            Assert.Equal(SinMensaje, Clasificar(500, "UKN:SUB: \u00A0\uFEFF\0").Mensaje);
            Assert.Equal(SinMensaje, Clasificar(400, "{\"Message\":\"\\u0000\\u00a0\"}").Mensaje);
            Assert.Equal("Se excedió el número de pedidos permitido.", Clasificar(409, "\uFEFF\u00A0\0").Mensaje);
            Assert.Equal("La API rechazó las credenciales.", Clasificar(401, "\uFEFF\u00A0\0").Mensaje);
        }

        // ---- El recorte de la clasificación: el blanco de GUIDELINES §5, no string.Trim() ----

        [Fact]
        public void U2003NoEsBlancoUnCuerpoDeSoloU2003EsElMensaje()
        {
            Assert.Equal("\u2003", Clasificar(500, "\u2003").Mensaje);
            Assert.Equal("\u2003", Clasificar(401, "\u2003").Mensaje);
            Assert.Equal("\u2003", Clasificar(500, "UKN:\u2003", "X-Codigo-Error", "UKN").Mensaje);
        }

        [Fact]
        public void El409RecortaNulU00A0YElBomPeroNoU2003()
        {
            Assert.Equal("límite", Clasificar(409, "\0\u00A0\uFEFF límite \n").Mensaje);
            Assert.Equal("\u2003límite\u2003", Clasificar(409, "\u2003límite\u2003").Mensaje);
        }

        [Fact]
        public void El401RecortaConElMismoBlanco()
        {
            Assert.Equal("no autorizado", Clasificar(401, "\uFEFF\u00A0 no autorizado\0").Mensaje);
            Assert.Equal("\u2003no\u2003", Clasificar(401, "\u2003no\u2003").Mensaje);
        }

        [Theory]
        [InlineData("\0")]
        [InlineData("\0\0 \u00A0")]
        [InlineData("\uFEFF")]
        [InlineData("\v\f")]
        public void NulU00A0YElBomSonBlancoEnLaRevisionDeUnMensajeVacio(string cuerpo) =>
            Assert.Equal(SinMensaje, Clasificar(500, cuerpo).Mensaje);

        [Fact]
        public void UnCuerpoQueEmpiezaConBomNoAbreConCodigoNiEsJsonConMessage()
        {
            var conCodigo = Assert.IsType<ErrorDeNegocio>(Clasificar(500, "\uFEFFUKN:falló"));
            Assert.Null(conCodigo.Codigo);
            Assert.Equal("\uFEFFUKN:falló", conCodigo.Mensaje);
            var conMessage = Assert.IsType<ErrorDeNegocio>(Clasificar(400, "\uFEFF{\"Message\":\"x\"}"));
            Assert.Equal("\uFEFF{\"Message\":\"x\"}", conMessage.Mensaje);
            // En el 401 el Message no se lee y queda el cuerpo recortado, sin el BOM.
            var conMessage401 = Assert.IsType<ErrorDeAutenticacion>(Clasificar(401, "\uFEFF{\"Message\":\"x\"}"));
            Assert.Equal("{\"Message\":\"x\"}", conMessage401.Mensaje);
        }

        [Fact]
        public void UnCuerpoQueEmpiezaConU00A0ONulNoEsJsonConMessage()
        {
            // JSON.parse y PHP rechazan U+00A0 y NUL antes del JSON: el texto sigue como cuerpo sin código.
            Assert.IsType<ErrorDeNegocio>(Clasificar(400, "\u00A0{\"Message\":\"x\"}"));
            Assert.IsType<ErrorDeNegocio>(Clasificar(400, "\0{\"Message\":\"x\"}"));
            // El blanco de JSON sí se acepta.
            Assert.IsType<ErrorDeFramework>(Clasificar(400, " \t\r\n{\"Message\":\"x\"}"));
        }

        [Fact]
        public void XCodigoErrorYXReintentableSeRecortanConU00A0()
        {
            var error = Clasificar(500, "X:hola", "X-Codigo-Error", "\u00A0X\u00A0", "X-Reintentable", "\u00A0SI\u00A0");
            Assert.Equal("X", error.Codigo);
            Assert.Equal("hola", error.Mensaje);
            Assert.Equal("si", error.Reintentable);
            Assert.Null(Clasificar(500, "x", "X-Codigo-Error", "\u00A0").Codigo);
            Assert.Null(Clasificar(500, "x", "X-Codigo-Error", "\uFEFF\0").Codigo);
        }

        [Fact]
        public void XCodigoErrorYXReintentableNoSeRecortanConU2003()
        {
            var error = Clasificar(500, "x", "X-Codigo-Error", "\u2003X", "X-Reintentable", "\u2003si");
            Assert.Equal("\u2003X", error.Codigo);
            Assert.Null(error.Reintentable);
        }

        [Fact]
        public void ElConstructorPublicoUsaElMismoBlancoParaUnMensajeVacio()
        {
            var cabeceras = new Dictionary<string, string>();
            Assert.Equal(SinMensaje, new ErrorDeApi("op", 500, null, null, "\uFEFF\u00A0\0", null, cabeceras, "").Mensaje);
            Assert.Equal("\u2003", new ErrorDeApi("op", 500, null, null, "\u2003", null, cabeceras, "").Mensaje);
        }
    }
}
