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
    }
}
