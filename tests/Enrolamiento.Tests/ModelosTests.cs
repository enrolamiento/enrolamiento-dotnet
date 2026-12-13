using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// Los modelos y los enums que <c>tools/Generator</c> escribe desde <c>components/schemas</c>, leídos y escritos con
    /// <see cref="Json.Opciones"/>.
    /// </summary>
    public class ModelosTests
    {
        private static JsonElement Esquemas(JsonDocument contrato) =>
            contrato.RootElement.GetProperty("components").GetProperty("schemas");

        private static JsonDocument Contrato() => JsonDocument.Parse(File.ReadAllBytes(GeneratorTests.RutaDelContrato()));

        private static Type? TipoPublico(string nombre) => typeof(ClienteEnrolamiento).Assembly.GetType("Enrolamiento." + nombre);

        [Fact]
        public void ElEjemploDeStatsSeLeeComoEstadisticas()
        {
            using var contrato = Contrato();
            var ejemplo = contrato.RootElement.GetProperty("paths").GetProperty("/v1/certificaciones/stats").GetProperty("get")
                .GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json")
                .GetProperty("example").GetRawText();

            var stats = JsonSerializer.Deserialize<Estadisticas>(ejemplo, Json.Opciones)!;

            Assert.Equal(3970, stats.Total);
            Assert.Equal(120, stats.PorEstado!["Creada"]);
            Assert.Equal(60, stats.PorEtapa!["VerificacionSII"]);
            Assert.Equal(3300, stats.PorPasoEnSII!["MuestrasImpresas"]);
        }

        [Fact]
        public void UnValorDeEnumQueElContratoNoListaSeConservaAlLeerYAlEscribir()
        {
            var certificacion = JsonSerializer.Deserialize<Certificacion>("{\"Estado\":7}", Json.Opciones)!;

            Assert.Equal((EstadoCertificacion)7, certificacion.Estado);
            using var escrito = JsonDocument.Parse(JsonSerializer.Serialize(certificacion, Json.Opciones));
            Assert.Equal(JsonValueKind.Number, escrito.RootElement.GetProperty("Estado").ValueKind);
            Assert.Equal(7, escrito.RootElement.GetProperty("Estado").GetInt32());
        }

        [Fact]
        public void LosEnumsSeEscribenComoNumero()
        {
            var cuerpo = new CrearCertificacion { Sets = new[] { Set.SetBasico, Set.SetExportacion } };

            using var escrito = JsonDocument.Parse(JsonSerializer.Serialize(cuerpo, Json.Opciones));

            Assert.Equal("[33,110]", escrito.RootElement.GetProperty("Sets").GetRawText());
        }

        [Fact]
        public void LosValoresDeLosEnumsSonLosDelContrato()
        {
            Assert.Equal((Set)110, Set.SetExportacion);
            Assert.Equal((Set)33, Set.SetBasico);
            Assert.Equal(0, (int)Ambiente.Homologacion);
            Assert.Equal(1, (int)Ambiente.Produccion);
            Assert.Equal(3, (int)ClasificacionError.Cliente);
            Assert.Equal(5, (int)PasoCertificacion.MuestrasImpresas);
            Assert.Equal(2, (int)ReiniciarProceso.VerificacionSII);
            Assert.Equal(4, (int)EtapaCertificacion.Completada);
        }

        [Fact]
        public void UnAnyOfConNullSeLeeComoElTipoReferidoAnulable()
        {
            var sinTotales = JsonSerializer.Deserialize<ResultadoDetalleFolios>("{\"Totales\":null,\"Rut\":\"1-9\"}", Json.Opciones)!;
            Assert.Null(sinTotales.Totales);
            Assert.Equal("1-9", sinTotales.Rut);

            var conTotales = JsonSerializer.Deserialize<ResultadoDetalleFolios>(
                "{\"Totales\":{\"Anulados\":1,\"Disponibles\":2,\"Utilizados\":3}}", Json.Opciones)!;
            Assert.IsType<ConteoDeFolios>(conTotales.Totales);
            Assert.Equal(1, conTotales.Totales!.Anulados);
            Assert.Equal(2, conTotales.Totales.Disponibles);
            Assert.Equal(3, conTotales.Totales.Utilizados);
        }

        [Fact]
        public void UnEnteroOUnEnumNoRequeridoQueNoVieneQuedaNull()
        {
            var certificacion = JsonSerializer.Deserialize<Certificacion>("{\"RUT\":\"1-9\"}", Json.Opciones)!;

            // 0 es Creada, VerificacionSII, Ninguno: «no vino» tiene que distinguirse de un estado real.
            Assert.Null(certificacion.Estado);
            Assert.Null(certificacion.Etapa);
            Assert.Null(certificacion.PasoEnSII);
            Assert.Null(certificacion.ClasificacionError);
            Assert.Null(certificacion.Reinicios);
            Assert.Equal(typeof(EstadoCertificacion?), typeof(Certificacion).GetProperty("Estado")!.PropertyType);
            Assert.Equal(typeof(int?), typeof(Estadisticas).GetProperty("Total")!.PropertyType);

            var conCero = JsonSerializer.Deserialize<Certificacion>("{\"Estado\":0,\"Reinicios\":0}", Json.Opciones)!;
            Assert.Equal(EstadoCertificacion.Creada, conCero.Estado);
            Assert.Equal(0, conCero.Reinicios);
        }

        [Fact]
        public void UnTipoValorRequeridoNoEsAnulable()
        {
            // CafVencidoPorAnular.TipoDocumento está en required y no admite null.
            Assert.Equal(typeof(int), typeof(CafVencidoPorAnular).GetProperty("TipoDocumento")!.PropertyType);
            Assert.Equal(typeof(bool), typeof(DetalleDeCaf).GetProperty("DisponiblesSinVerificar")!.PropertyType);
        }

        [Fact]
        public void UnaPropiedadNullNoSeEscribe()
        {
            var producto = new Producto { Nombre = "Servicio" };
            Assert.Equal("{\"Nombre\":\"Servicio\"}", JsonSerializer.Serialize(producto, Json.Opciones));

            var certificado = new ActualizarCertificacion { Giro = "Venta" };
            Assert.Equal("{\"Giro\":\"Venta\"}", JsonSerializer.Serialize(certificado, Json.Opciones));

            Assert.Equal("{}", JsonSerializer.Serialize(new Certificacion(), Json.Opciones));
        }

        [Fact]
        public void LosAnyOfConNullSonPropiedadesDelTipoReferido()
        {
            Assert.Equal(typeof(ConteoDeFolios), typeof(ResultadoDetalleFolios).GetProperty("Totales")!.PropertyType);
            Assert.Equal(typeof(Certificado), typeof(ActualizarCertificacion).GetProperty("Certificado")!.PropertyType);
            Assert.Equal(typeof(RangosPorEstado), typeof(DetalleDeCaf).GetProperty("Rangos")!.PropertyType);
        }

        [Fact]
        public void LosNombresDeLasPropiedadesSonLosDelContrato()
        {
            var respaldo = JsonSerializer.Deserialize<Respaldo>(
                "{\"id\":\"abc\",\"estado\":\"listo\",\"completo_hasta\":\"2026-11-30\",\"bytes\":10,\"documentos\":{\"emitidos\":4,\"recibidos\":null,\"faltantes\":0}}",
                Json.Opciones)!;

            Assert.Equal("abc", respaldo.id);
            Assert.Equal("listo", respaldo.estado);
            Assert.Equal("2026-11-30", respaldo.completo_hasta);
            Assert.Equal(10L, respaldo.bytes);
            Assert.Equal(4, respaldo.documentos!.emitidos);
            Assert.Null(respaldo.documentos.recibidos);

            // Sin política de nombres: la clave sale tal cual, y una clave con otra capitalización no se lee.
            var sesion = new NuevaSesionDePortabilidad { rut = "1-9", referencia_externa = "r" };
            using var escrito = JsonDocument.Parse(JsonSerializer.Serialize(sesion, Json.Opciones));
            Assert.Equal("1-9", escrito.RootElement.GetProperty("rut").GetString());
            Assert.Equal("r", escrito.RootElement.GetProperty("referencia_externa").GetString());
            Assert.Null(JsonSerializer.Deserialize<Estadisticas>("{\"total\":5}", Json.Opciones)!.Total);
        }

        [Fact]
        public void ElEstadoDePortabilidadLeeSusObjetosEnLineaYSusNull()
        {
            var estado = JsonSerializer.Deserialize<EstadoDePortabilidad>(
                "{\"rut\":\"11111111-1\",\"paso\":8,\"pantalla\":\"cierre\"," +
                "\"etapas\":[{\"clave\":\"configuracion\",\"estado\":\"hecha\"}]," +
                "\"accion\":{\"codigo\":\"CERT_EXPIRADO\"}," +
                "\"avance\":{\"etapa\":\"buscando\",\"listados\":null,\"completos\":null,\"proximo_intento\":null}," +
                "\"finalizada\":true,\"resolucion\":{\"numero\":80,\"fecha\":null}," +
                "\"resumen\":{\"emitidos\":120,\"recibidos\":null,\"faltantes\":0}," +
                "\"siguiente_consulta_en\":0,\"actualizado\":\"2026-11-20T12:00:00-03:00\",\"nueva\":1}",
                Json.Opciones)!;

            Assert.Equal(typeof(IReadOnlyList<EstadoDePortabilidadEtapasElemento>), typeof(EstadoDePortabilidad).GetProperty("etapas")!.PropertyType);
            Assert.Equal("configuracion", Assert.Single(estado.etapas).clave);
            Assert.Equal("CERT_EXPIRADO", estado.accion!.codigo);
            Assert.Equal("buscando", estado.avance!.etapa);
            Assert.Null(estado.avance.listados);
            Assert.Null(estado.avance.completos);
            Assert.Null(estado.avance.proximo_intento);
            Assert.True(estado.finalizada);
            Assert.Equal(80L, estado.resolucion!.numero);
            Assert.Null(estado.resolucion.fecha);
            Assert.Equal(120, estado.resumen!.emitidos);
            Assert.Null(estado.resumen.recibidos);
            Assert.Equal(0, estado.resumen.faltantes);
            Assert.Equal(0, estado.siguiente_consulta_en);
        }

        [Fact]
        public void CadaEsquemaObjetoEsUnaClasePublicaSelladaConLasPropiedadesDelContrato()
        {
            using var contrato = Contrato();
            var objetos = 0;
            foreach (var esquema in Esquemas(contrato).EnumerateObject())
            {
                if (!esquema.Value.TryGetProperty("type", out var tipo) || tipo.ToString() != "object") continue;
                objetos++;
                var clase = TipoPublico(esquema.Name);
                Assert.True(clase != null, $"falta la clase {esquema.Name}");
                Assert.True(clase!.IsClass && clase.IsSealed && clase.IsPublic, $"{esquema.Name} no es public sealed class");
                Assert.NotNull(clase.GetConstructor(Type.EmptyTypes));
                var esperadas = esquema.Value.GetProperty("properties").EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal);
                var reales = clase.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal);
                Assert.Equal(esperadas, reales);
                Assert.All(clase.GetProperties(), p => Assert.True(p.CanRead && p.CanWrite, $"{esquema.Name}.{p.Name}"));
            }
            Assert.Equal(42, objetos);
        }

        [Fact]
        public void CadaEnumDelContratoEsUnEnumConSusNombresYValores()
        {
            using var contrato = Contrato();
            var enums = new List<string>();
            foreach (var esquema in Esquemas(contrato).EnumerateObject())
            {
                if (!esquema.Value.TryGetProperty("x-enum-varnames", out var nombres)) continue;
                enums.Add(esquema.Name);
                var tipo = TipoPublico(esquema.Name);
                Assert.True(tipo != null && tipo.IsEnum && tipo.IsPublic, $"falta el enum {esquema.Name}");
                Assert.Equal(typeof(int), Enum.GetUnderlyingType(tipo!));
                var esperados = nombres.EnumerateArray().Select(n => n.GetString()!)
                    .Zip(esquema.Value.GetProperty("enum").EnumerateArray().Select(v => v.GetInt32()), (n, v) => n + "=" + v);
                var reales = Enum.GetNames(tipo!).Select(n => n + "=" + (int)Enum.Parse(tipo!, n));
                Assert.Equal(esperados, reales);
            }
            Assert.Equal(new[] { "Ambiente", "ClasificacionError", "EstadoCertificacion", "EtapaCertificacion", "PasoCertificacion", "ReiniciarProceso", "Set" }, enums);
        }

        /// <summary>
        /// Cada ejemplo de una respuesta 2xx del contrato cuyo esquema es un <c>$ref</c> se lee con su modelo sin
        /// lanzar: los tipos generados admiten lo que el contrato muestra.
        /// </summary>
        [Fact]
        public void LosEjemplosDeRespuestaDelContratoSeLeenConSuModelo()
        {
            using var contrato = Contrato();
            var leidos = 0;
            foreach (var ruta in contrato.RootElement.GetProperty("paths").EnumerateObject())
            {
                foreach (var metodo in ruta.Value.EnumerateObject())
                {
                    if (metodo.Value.ValueKind != JsonValueKind.Object || !metodo.Value.TryGetProperty("responses", out var respuestas)) continue;
                    foreach (var respuesta in respuestas.EnumerateObject().Where(r => r.Name.StartsWith("2", StringComparison.Ordinal)))
                    {
                        if (!respuesta.Value.TryGetProperty("content", out var contenido) ||
                            !contenido.TryGetProperty("application/json", out var json) ||
                            !json.TryGetProperty("schema", out var esquema) ||
                            !esquema.TryGetProperty("$ref", out var referencia)) continue;
                        var tipo = TipoPublico(referencia.GetString()!.Split('/').Last());
                        if (tipo == null) continue;
                        foreach (var ejemplo in Ejemplos(json))
                        {
                            var leido = JsonSerializer.Deserialize(ejemplo.GetRawText(), tipo, Json.Opciones);
                            Assert.True(leido != null, $"{metodo.Name.ToUpperInvariant()} {ruta.Name} {respuesta.Name}");
                            leidos++;
                        }
                    }
                }
            }
            Assert.True(leidos >= 10, $"solo {leidos} ejemplos leídos");
        }

        private static IEnumerable<JsonElement> Ejemplos(JsonElement json)
        {
            if (json.TryGetProperty("example", out var ejemplo)) yield return ejemplo;
            if (json.TryGetProperty("examples", out var ejemplos) && ejemplos.ValueKind == JsonValueKind.Object)
            {
                foreach (var uno in ejemplos.EnumerateObject())
                {
                    if (uno.Value.TryGetProperty("value", out var valor)) yield return valor;
                }
            }
        }
    }
}
