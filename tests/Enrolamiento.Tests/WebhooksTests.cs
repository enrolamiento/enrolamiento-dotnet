using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using Enrolamiento.Tests.Conformance;
using Xunit;

namespace Enrolamiento.Tests
{
    public class WebhooksTests
    {
        private const string Secreto = "secreto-de-prueba";
        private const string Fecha = "2026-11-30T09:00:00-03:00";
        private const long Ahora = 1796040000000;

        private static OpcionesVerificar Opciones() => new OpcionesVerificar { Secreto = Secreto, AhoraMs = Ahora };

        private static IReadOnlyDictionary<string, string> Firmar(byte[] cuerpo) => Webhooks.Firmar(cuerpo, Secreto, Fecha);

        private static byte[] Utf8(string texto) => Encoding.UTF8.GetBytes(texto);

        [Fact]
        public void EventoDesconocidoSeDevuelveIgual()
        {
            var cuerpo = Utf8("{\"evento\":\"cosa.nueva\",\"id\":\"entrega-9\",\"dato\":{\"lista\":[1,2.5,null],\"si\":true}}");
            var evento = Webhooks.Verificar(cuerpo, Firmar(cuerpo), Opciones());
            Assert.Equal("cosa.nueva", evento.Evento);
            using var esperado = JsonDocument.Parse(cuerpo);
            Assert.True(Vectores.IgualJson(esperado.RootElement, evento.Cuerpo));
        }

        [Fact]
        public void ElMismoEventoConNameValueCollectionYConHttpRequestHeaders()
        {
            var (cuerpo, cabeceras, opciones) = WebhooksVectorTests.Entrada(Vectores.Caso("webhooks", "firma válida"));

            var porDiccionario = Webhooks.Verificar(cuerpo, cabeceras, opciones);

            var nvc = new NameValueCollection();
            foreach (var cabecera in cabeceras) nvc[cabecera.Key.ToLowerInvariant()] = cabecera.Value;
            var porNameValueCollection = Webhooks.Verificar(cuerpo, n => nvc[n], opciones);

            using var mensaje = new HttpRequestMessage();
            foreach (var cabecera in cabeceras) mensaje.Headers.TryAddWithoutValidation(cabecera.Key, cabecera.Value);
            var h = mensaje.Headers;
            var porHttpRequestHeaders = Webhooks.Verificar(
                cuerpo, n => h.TryGetValues(n, out var v) ? string.Join(",", v) : null, opciones);

            Assert.Equal("certificacion.finalizada", porDiccionario.Evento);
            foreach (var otro in new[] { porNameValueCollection, porHttpRequestHeaders })
            {
                Assert.Equal(porDiccionario.Evento, otro.Evento);
                Assert.True(Vectores.IgualJson(porDiccionario.Cuerpo, otro.Cuerpo));
            }
        }

        [Fact]
        public void FirmarSinFechaUsaLaHoraActualEnIso()
        {
            var cuerpo = Utf8("{\"evento\":\"prueba\",\"id\":\"entrega-1\"}");
            var cabeceras = Webhooks.Firmar(cuerpo, Secreto);
            var fecha = cabeceras["X-Enrolamiento-Fecha"];
            Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z\z", fecha);
            Assert.StartsWith("sha256=", cabeceras["X-Enrolamiento-Firma"]);
            Assert.Equal("prueba", Webhooks.Verificar(cuerpo, cabeceras, new OpcionesVerificar { Secreto = Secreto }).Evento);
        }

        [Fact]
        public void FirmarExigeSecretoYCuerpo()
        {
            Assert.Throws<ErrorDeConfiguracion>(() => Webhooks.Firmar(Utf8("{}"), "", Fecha));
            Assert.Throws<ErrorDeConfiguracion>(() => Webhooks.Firmar(Utf8("{}"), null!, Fecha));
            Assert.Throws<ErrorDeConfiguracion>(() => Webhooks.Firmar(null!, Secreto, Fecha));
        }

        [Fact]
        public void SecretoVacioEnLasOpcionesEsErrorDeConfiguracion()
        {
            var cuerpo = Utf8("{\"evento\":\"prueba\"}");
            Assert.Throws<ErrorDeConfiguracion>(() =>
                Webhooks.Verificar(cuerpo, Firmar(cuerpo), new OpcionesVerificar { Secreto = "", AhoraMs = Ahora }));
        }

        [Fact]
        public void ToleranciaNegativaEsErrorDeConfiguracion()
        {
            var cuerpo = Utf8("{\"evento\":\"prueba\"}");
            var opciones = Opciones();
            opciones.ToleranciaMs = -1;
            Assert.Throws<ErrorDeConfiguracion>(() => Webhooks.Verificar(cuerpo, Firmar(cuerpo), opciones));
        }

        [Fact]
        public void ArgumentosNulosOConOtraForma()
        {
            var cuerpo = Utf8("{\"evento\":\"prueba\"}");
            var cabeceras = Firmar(cuerpo);
            Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(null!, cabeceras, Opciones()));
            Assert.Throws<ErrorDeConfiguracion>(() =>
                Webhooks.Verificar(cuerpo, (IEnumerable<KeyValuePair<string, string>>)null!, Opciones()));
            Assert.Throws<ErrorDeConfiguracion>(() => Webhooks.Verificar(cuerpo, (Func<string, string?>)null!, Opciones()));

            var error = Assert.Throws<ErrorDeConfiguracion>(() =>
                Webhooks.Verificar(cuerpo, _ => throw new InvalidOperationException("detalle " + Secreto), Opciones()));
            Assert.DoesNotContain(Secreto, error.Message);
        }

        [Fact]
        public void CabecerasConEspaciosSeRecortanYVaciasFaltan()
        {
            var cuerpo = Utf8("{\"evento\":\"prueba\"}");
            var cabeceras = Firmar(cuerpo);
            var conEspacios = cabeceras.ToDictionary(c => c.Key, c => "  " + c.Value + " ");
            Assert.Equal("prueba", Webhooks.Verificar(cuerpo, conEspacios, Opciones()).Evento);

            var firmaVacia = new Dictionary<string, string>(cabeceras.ToDictionary(c => c.Key, c => c.Value))
            {
                ["X-Enrolamiento-Firma"] = "  ",
            };
            var error = Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(cuerpo, firmaVacia, Opciones()));
            Assert.Contains("X-Enrolamiento-Firma", error.Message);
        }

        [Fact]
        public void LaFirmaSeCompruebaAntesQueLaFecha()
        {
            var cuerpo = Utf8("{\"evento\":\"prueba\"}");
            var cabeceras = new Dictionary<string, string>
            {
                ["X-Enrolamiento-Fecha"] = "2020-01-01T00:00:00Z",
                ["X-Enrolamiento-Firma"] = "sha256=" + new string('0', 64),
            };
            var error = Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(cuerpo, cabeceras, Opciones()));
            Assert.Contains("no corresponde", error.Message);
            Assert.DoesNotContain(Secreto, error.Message);
        }

        [Fact]
        public void FirmaEnMayusculasNoPasa()
        {
            var cuerpo = Utf8("{\"evento\":\"prueba\"}");
            var cabeceras = Firmar(cuerpo).ToDictionary(c => c.Key, c => c.Value);
            cabeceras["X-Enrolamiento-Firma"] = "sha256=" + cabeceras["X-Enrolamiento-Firma"].Substring(7).ToUpperInvariant();
            Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(cuerpo, cabeceras, Opciones()));
        }

        [Fact]
        public void FechaEnElLimiteDeLaTolerancia()
        {
            var cuerpo = Utf8("{\"evento\":\"prueba\"}");
            var instante = DateTimeOffset.Parse(Fecha, CultureInfo.InvariantCulture).ToUnixTimeMilliseconds();
            var opciones = new OpcionesVerificar { Secreto = Secreto, ToleranciaMs = 1000, AhoraMs = instante + 1000 };
            Assert.Equal("prueba", Webhooks.Verificar(cuerpo, Firmar(cuerpo), opciones).Evento);
            opciones.AhoraMs = instante + 1001;
            Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(cuerpo, Firmar(cuerpo), opciones));
            opciones.AhoraMs = long.MinValue;
            Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(cuerpo, Firmar(cuerpo), opciones));
        }

        [Theory]
        [InlineData("2026-11-30 09:00:00-03:00")]
        [InlineData("2026-11-30T09:00:00")]
        [InlineData("２026-11-30T09:00:00Z")]
        public void FechaSinFormatoIsoConDesfaseNoPasa(string fecha)
        {
            var cuerpo = Utf8("{\"evento\":\"prueba\"}");
            var cabeceras = Webhooks.Firmar(cuerpo, Secreto, fecha);
            var error = Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(cuerpo, cabeceras, Opciones()));
            Assert.Contains("no es una fecha legible", error.Message);
        }

        [Fact]
        public void CuerpoConBomSeAcepta()
        {
            var cuerpo = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Utf8("{\"evento\":\"prueba\"}")).ToArray();
            Assert.Equal("prueba", Webhooks.Verificar(cuerpo, Firmar(cuerpo), Opciones()).Evento);
        }

        [Theory]
        [InlineData(new byte[] { 0x7B, 0x22, 0x65, 0x76, 0x65, 0x6E, 0x74, 0x6F, 0x22, 0x3A, 0x22, 0xC3, 0x28, 0x22, 0x7D })]
        [InlineData(new byte[] { 0x7B, 0x7D })]
        [InlineData(new byte[] { 0x6E, 0x75, 0x6C, 0x6C })]
        [InlineData(new byte[0])]
        public void CuerpoFirmadoQueNoEsUnEventoNoPasa(byte[] cuerpo)
        {
            Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(cuerpo, Firmar(cuerpo), Opciones()));
        }

        [Theory]
        [InlineData("{\"evento\":1}")]
        [InlineData("{\"evento\":null}")]
        [InlineData("{\"evento\":\"\\ud800\"}")]
        [InlineData("{\"evento\":\"prueba\",}")]
        public void EventoQueNoEsTextoNoPasa(string json)
        {
            var cuerpo = Utf8(json);
            Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(cuerpo, Firmar(cuerpo), Opciones()));
        }

        [Fact]
        public void ToStringNoMuestraElSecreto()
        {
            Assert.DoesNotContain(Secreto, Opciones().ToString());
        }
    }

    [Collection(EnvironmentCollection.Nombre)]
    public class WebhooksEntornoTests
    {
        private const string Variable = "ENROLAMIENTO_WEBHOOK_SECRETO";

        private static void ConVariable(string nombre, string? valor, Action prueba)
        {
            var anterior = Environment.GetEnvironmentVariable(nombre);
            Environment.SetEnvironmentVariable(nombre, valor);
            try
            {
                prueba();
            }
            finally
            {
                Environment.SetEnvironmentVariable(nombre, anterior);
            }
        }

        [Fact]
        public void SinSecretoNiVariableEsErrorDeConfiguracion()
        {
            ConVariable(Variable, null, () =>
            {
                // Sin cabeceras: el secreto se comprueba primero.
                var error = Assert.Throws<ErrorDeConfiguracion>(() =>
                    Webhooks.Verificar(Encoding.UTF8.GetBytes("{}"), new Dictionary<string, string>()));
                Assert.Contains(Variable, error.Message);
            });
        }

        [Fact]
        public void LaVariableSeLeeEnCadaLlamada()
        {
            var cuerpo = Encoding.UTF8.GetBytes("{\"evento\":\"prueba\"}");
            var cabeceras = Webhooks.Firmar(cuerpo, "secreto-uno");
            ConVariable(Variable, "secreto-uno", () => Assert.Equal("prueba", Webhooks.Verificar(cuerpo, cabeceras).Evento));
            ConVariable(Variable, "secreto-dos", () => Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(cuerpo, cabeceras)));
            ConVariable(Variable, "otro", () =>
                Assert.Equal("prueba", Webhooks.Verificar(cuerpo, cabeceras, new OpcionesVerificar { Secreto = "secreto-uno" }).Evento));
        }

        [Fact]
        public void SinLaVariableDeLosVectoresLasPruebasFallan()
        {
            ConVariable(Vectores.Variable, null, () =>
            {
                var error = Assert.Throws<InvalidOperationException>(() => Vectores.Cargar("webhooks"));
                Assert.Contains("ENROLAMIENTO_VECTORES=", error.Message);
            });
        }
    }
}
