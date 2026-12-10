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

        // --- La fecha del calendario (sdk-conformance, GUIDELINES §7, «La fecha») ---

        [Theory]
        [InlineData("1970-01-01T00:00:00Z", 0L)]
        [InlineData("1970-01-01T00:00:00.001Z", 1L)]
        [InlineData("1970-01-01T00:00:00.9999Z", 999L)]
        [InlineData("1970-01-01T00:00:00.5Z", 500L)]
        [InlineData("1970-01-01T00:00:00.05+00:00", 50L)]
        [InlineData("1969-12-31T23:59:59Z", -1000L)]
        [InlineData("2026-11-30T09:00:00-03:00", 1796040000000L)]
        [InlineData("2026-12-01T11:59:00+23:59", 1796040000000L)]
        [InlineData("2026-11-29T12:01:00-23:59", 1796040000000L)]
        [InlineData("2000-02-29T12:00:00Z", 951825600000L)]
        [InlineData("2028-02-29T12:00:00Z", 1835438400000L)]
        [InlineData("2026-12-31T23:59:59Z", 1798761599000L)]
        [InlineData("0000-01-01T00:00:00Z", -62167219200000L)]
        [InlineData("9999-12-31T23:59:59.999Z", 253402300799999L)]
        public void LaFechaSeLeeConCualquierDesfaseHasta2359(string fecha, long esperado)
        {
            Assert.Equal(esperado, Webhooks.InstanteDeFecha(fecha));
        }

        [Theory]
        [InlineData("2026-02-30T12:00:00Z")]
        [InlineData("2026-02-29T12:00:00Z")]
        [InlineData("2100-02-29T12:00:00Z")]
        [InlineData("1900-02-29T12:00:00Z")]
        [InlineData("2026-04-31T12:00:00Z")]
        [InlineData("2026-11-31T12:00:00Z")]
        [InlineData("2026-12-32T12:00:00Z")]
        [InlineData("2026-12-00T12:00:00Z")]
        [InlineData("2026-00-10T12:00:00Z")]
        [InlineData("2026-13-01T12:00:00Z")]
        [InlineData("2026-11-30T24:00:00Z")]
        [InlineData("2026-11-30T11:60:00Z")]
        [InlineData("2026-11-30T11:59:60Z")]
        [InlineData("2026-12-01T12:00:00+24:00")]
        [InlineData("2026-11-30T13:00:00+00:60")]
        [InlineData("2026-11-30T13:00:00-24:00")]
        [InlineData("2026-11-30T13:00:00.Z")]
        [InlineData("2026-11-30T13:00:00+0300")]
        [InlineData("2026-11-30T13:00Z")]
        [InlineData("2026-11-30T13:00:00z")]
        [InlineData("2026-11-30T13:00:00Z\n")]
        public void UnaFechaFueraDelCalendarioNoSeLee(string fecha)
        {
            Assert.Null(Webhooks.InstanteDeFecha(fecha));
        }

        [Theory]
        [InlineData("2026-02-30T12:00:00Z", 1772452800000L)]
        [InlineData("2026-11-30T24:00:00Z", 1796083200000L)]
        public void UnaFechaFueraDelCalendarioEsErrorDeFirmaAunqueSuCorrimientoCaigaEnLaVentana(string fecha, long corrimiento)
        {
            // Date.parse lee el 30 de febrero como el 2 de marzo y las 24:00 como el día siguiente: con el reloj en ese
            // instante, la entrega pasaría.
            var cuerpo = Utf8("{\"evento\":\"prueba\"}");
            var cabeceras = Webhooks.Firmar(cuerpo, Secreto, fecha);
            var opciones = new OpcionesVerificar { Secreto = Secreto, AhoraMs = corrimiento };
            var error = Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(cuerpo, cabeceras, opciones));
            Assert.Contains("no es una fecha legible", error.Message);
        }

        [Fact]
        public void UnDesfaseDeMasDe14HorasPasa()
        {
            // DateTimeOffset no acepta más de ±14:00; la guía, hasta ±23:59.
            var cuerpo = Utf8("{\"evento\":\"prueba\"}");
            foreach (var fecha in new[] { "2026-12-01T11:59:00+23:59", "2026-11-29T12:01:00-23:59", "2026-11-30T23:00:00+14:00", "2026-11-30T09:00:00-14:30" })
            {
                var cabeceras = Webhooks.Firmar(cuerpo, Secreto, fecha);
                var opciones = new OpcionesVerificar { Secreto = Secreto, AhoraMs = Webhooks.InstanteDeFecha(fecha) };
                Assert.Equal("prueba", Webhooks.Verificar(cuerpo, cabeceras, opciones).Evento);
            }
        }

        // --- El cuerpo (sdk-conformance, GUIDELINES §7, «El cuerpo»): lo mal formado se rechaza ---

        [Theory]
        [InlineData("{\"evento\":\"prueba\",\"dato\":\"a\\ud800b\"}")]
        [InlineData("{\"evento\":\"prueba\",\"dato\":\"a\\udc00b\"}")]
        [InlineData("{\"evento\":\"prueba\",\"dato\":\"\\udc00\\ud800\"}")]
        [InlineData("{\"evento\":\"prueba\",\"dato\":\"a\\ud800\"}")]
        [InlineData("{\"evento\":\"prueba\",\"dato\":\"\\ud800\\\\udc00\"}")]
        [InlineData("{\"evento\":\"prueba\",\"\\ud800\":1}")]
        [InlineData("{\"evento\":\"prueba\",\"lista\":[{\"x\":\"\\uDBFF\"}]}")]
        [InlineData("{\"dato\":\"\\ud800\",\"evento\":\"prueba\",\"dato\":\"bien\"}")]
        [InlineData("{\"\\udc00\":1,\"evento\":\"prueba\",\"\\udc00\":2}")]
        public void UnSurrogateSinParejaEnCualquierParteNoPasa(string json)
        {
            var cuerpo = Utf8(json);
            var error = Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(cuerpo, Firmar(cuerpo), Opciones()));
            Assert.Equal("El cuerpo verificado no es JSON en UTF-8 válido.", error.Message);
        }

        [Fact]
        public void UnParDeSurrogatesYLaBarraEscapadaPasan()
        {
            var cuerpo = Utf8("{\"evento\":\"prueba\",\"cara\":\"\\ud83d\\ude00\",\"literal\":\"\\\\ud800\"}");
            var evento = Webhooks.Verificar(cuerpo, Firmar(cuerpo), Opciones());
            Assert.Equal("\U0001F600", evento.Cuerpo.GetProperty("cara").GetString());
            Assert.Equal("\\ud800", evento.Cuerpo.GetProperty("literal").GetString());
        }

        [Fact]
        public void ConUnaClaveRepetidaGanaLaUltimaEntera()
        {
            var cuerpo = Utf8("{\"evento\":\"viejo\",\"dato\":{\"a\":1},\"evento\":\"prueba\",\"dato\":{\"b\":2}}");
            var evento = Webhooks.Verificar(cuerpo, Firmar(cuerpo), Opciones());
            Assert.Equal("prueba", evento.Evento);
            using var esperado = JsonDocument.Parse("{\"evento\":\"prueba\",\"dato\":{\"b\":2}}");
            Assert.True(Vectores.IgualJson(esperado.RootElement, evento.Cuerpo), evento.Cuerpo.GetRawText());
            Assert.Equal(new[] { "evento", "dato" }, evento.Cuerpo.EnumerateObject().Select(p => p.Name));
        }

        [Theory]
        [InlineData(new byte[] { 0xEF, 0xBB, 0xBF, 0xEF, 0xBB, 0xBF, 0x7B, 0x7D })]
        [InlineData(new byte[] { 0x20, 0xEF, 0xBB, 0xBF, 0x7B, 0x7D })]
        [InlineData(new byte[] { 0xEF, 0xBB, 0x7B, 0x7D })]
        [InlineData(new byte[] { 0xEF, 0xBB, 0xBF })]
        [InlineData(new byte[] { 0x7B, 0x22, 0x65, 0x76, 0x65, 0x6E, 0x74, 0x6F, 0x22, 0x3A, 0x22, 0xED, 0xA0, 0x80, 0x22, 0x7D })]
        public void UnBomDeMasOUnUtf8InvalidoNoPasa(byte[] cuerpo)
        {
            Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(cuerpo, Firmar(cuerpo), Opciones()));
        }

        [Theory]
        [InlineData("{\"evento\":\"prueba\",\"n\":NaN}")]
        [InlineData("{\"evento\":\"prueba\",\"n\":-Infinity}")]
        public void NaNEInfinityNoSonJson(string json)
        {
            var cuerpo = Utf8(json);
            Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(cuerpo, Firmar(cuerpo), Opciones()));
        }

        [Fact]
        public void LaFirmaCubreElBom()
        {
            var sinBom = Utf8("{\"evento\":\"prueba\"}");
            var conBom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(sinBom).ToArray();
            Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(conBom, Firmar(sinBom), Opciones()));
            Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(sinBom, Firmar(conBom), Opciones()));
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
