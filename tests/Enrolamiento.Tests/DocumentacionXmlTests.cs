using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// El <c>Enrolamiento.xml</c> que acompaña al ensamblado bajo prueba (el mismo que va en el paquete, junto a cada
    /// <c>Enrolamiento.dll</c>): IntelliSense muestra lo que dice. Lo generado toma su texto del contrato, con el
    /// Markdown pasado a XML. Que no falte en ningún miembro público lo exige la compilación (CS1591 es error).
    /// </summary>
    public class DocumentacionXmlTests
    {
        private static readonly Lazy<IReadOnlyDictionary<string, XElement>> Miembros = new Lazy<IReadOnlyDictionary<string, XElement>>(Cargar);

        private static IReadOnlyDictionary<string, XElement> Cargar()
        {
            // La carpeta de salida de las pruebas, no Assembly.Location: en net48 xUnit corre con shadow copy y Location
            // apunta a la copia en caché, donde no está el .xml (como GeneratorTests.RutaDelContrato).
            var ruta = Path.Combine(AppContext.BaseDirectory, "Enrolamiento.xml");
            Assert.True(File.Exists(ruta), "No está la documentación XML junto al ensamblado: " + ruta);
            var documento = XDocument.Load(ruta);
            Assert.Equal("Enrolamiento", documento.Root!.Element("assembly")!.Element("name")!.Value);
            return documento.Root.Element("members")!.Elements("member").ToDictionary(m => (string)m.Attribute("name")!, StringComparer.Ordinal);
        }

        private static XElement Miembro(string id)
        {
            Assert.True(Miembros.Value.TryGetValue(id, out var miembro), "La documentación XML no tiene " + id);
            return miembro!;
        }

        private static XElement MiembroQueEmpiezaCon(string prefijo) =>
            Assert.Single(Miembros.Value, p => p.Key.StartsWith(prefijo, StringComparison.Ordinal)).Value;

        /// <summary>El texto del resumen, con los espacios del XML (sangría, saltos) reducidos a uno.</summary>
        private static string Resumen(XElement miembro) =>
            string.Join(" ", (miembro.Element("summary")?.Value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        private static string Normalizado(string texto) =>
            string.Join(" ", texto.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        private static JsonElement Esquemas(JsonDocument contrato) =>
            contrato.RootElement.GetProperty("components").GetProperty("schemas");

        [Fact]
        public void ClienteEnrolamientoYSusOpcionesEstanDocumentados()
        {
            Assert.NotEmpty(Resumen(Miembro("T:Enrolamiento.ClienteEnrolamiento")));
            Assert.NotEmpty(Resumen(MiembroQueEmpiezaCon("M:Enrolamiento.ClienteEnrolamiento.#ctor(")));
            Assert.NotEmpty(Resumen(Miembro("P:Enrolamiento.OpcionesCliente.Ambiente")));
            Assert.NotEmpty(Resumen(Miembro("T:Enrolamiento.ErrorDeApi")));
        }

        [Fact]
        public void UnMetodoGeneradoTraeElSummaryDelContratoSusParametrosYSusExcepciones()
        {
            using var contrato = JsonDocument.Parse(File.ReadAllBytes(GeneratorTests.RutaDelContrato()));
            var resumen = contrato.RootElement.GetProperty("paths").GetProperty("/v1/caf/{rut}/descargar/{tipoDocumento}/{cantidad}")
                .GetProperty("post").GetProperty("summary").GetString()!;

            var metodo = Miembro("M:Enrolamiento.GrupoCaf.DescargarAsync(Enrolamiento.CafDescargarParametros,Enrolamiento.OpcionesLlamada,System.Threading.CancellationToken)");

            Assert.Equal(Normalizado(resumen), Resumen(metodo));
            Assert.Equal(new[] { "parametros", "opciones", "cancellationToken" }, metodo.Elements("param").Select(p => (string)p.Attribute("name")!));
            Assert.All(metodo.Elements("param"), p => Assert.NotEmpty(p.Value.Trim()));
            Assert.NotEmpty(metodo.Element("returns")!.Value.Trim());
            Assert.Equal(
                new[] { "T:Enrolamiento.ErrorDeApi", "T:Enrolamiento.ErrorDeConexion", "T:Enrolamiento.ErrorDeConfiguracion" },
                metodo.Elements("exception").Select(e => (string)e.Attribute("cref")!).OrderBy(c => c, StringComparer.Ordinal));
        }

        [Fact]
        public void UnaPropiedadDeModeloPasaElMarkdownDelContratoAXml()
        {
            // «Pídala con un GET **sin** el header `Authorization` … `mipyme-backup-<RUT>.zip`.»
            var url = Miembro("P:Enrolamiento.DescargaDeRespaldo.url").Element("summary")!;

            Assert.Equal(new[] { "Authorization", "mipyme-backup-<RUT>.zip" }, url.Elements("c").Select(c => c.Value));
            Assert.Contains("con un GET sin el header Authorization", Normalizado(url.Value));
        }

        [Fact]
        public void UnEnumYSusMiembrosTraenLaDescripcionDelContrato()
        {
            using var contrato = JsonDocument.Parse(File.ReadAllBytes(GeneratorTests.RutaDelContrato()));
            var esquema = Esquemas(contrato).GetProperty("EstadoCertificacion");

            Assert.Equal(esquema.GetProperty("description").GetString(), Resumen(Miembro("T:Enrolamiento.EstadoCertificacion")));
            Assert.Equal(esquema.GetProperty("x-enum-descriptions")[0].GetString(), Resumen(Miembro("F:Enrolamiento.EstadoCertificacion.Creada")));
        }

        [Fact]
        public void UnaPropiedadSinDescripcionTomaLaDelEsquemaQueReferencia()
        {
            // DatosReiniciar.Paso es un $ref a ReiniciarProceso, sin description propia.
            using var contrato = JsonDocument.Parse(File.ReadAllBytes(GeneratorTests.RutaDelContrato()));
            var esquemas = Esquemas(contrato);
            Assert.False(esquemas.GetProperty("DatosReiniciar").GetProperty("properties").GetProperty("Paso").TryGetProperty("description", out _));
            var deReiniciarProceso = esquemas.GetProperty("ReiniciarProceso").GetProperty("description").GetString();

            Assert.Equal(deReiniciarProceso, Resumen(Miembro("P:Enrolamiento.DatosReiniciar.Paso")));
            Assert.Equal(deReiniciarProceso, Resumen(Miembro("P:Enrolamiento.CertificacionesV1ReiniciarParametros.Paso")));
        }

        [Fact]
        public void LasPropiedadesDeErrorFrameworkTienenTextoDelSdk()
        {
            foreach (var propiedad in new[] { "Message", "MessageDetail", "ExceptionMessage", "ExceptionType", "StackTrace" })
            {
                Assert.NotEmpty(Resumen(Miembro("P:Enrolamiento.ErrorFramework." + propiedad)));
            }
        }

        [Fact]
        public void ElAmbienteDeLosParametrosDiceQueEsRequerido()
        {
            // La excepción acordada: el contrato dice «si se omite, opera en producción»; el SDK lo exige.
            var resumen = Resumen(Miembro("P:Enrolamiento.CafDescargarParametros.ambiente"));

            Assert.Contains("Requerido", resumen);
            Assert.DoesNotContain("se omite", resumen);
        }

        [Fact]
        public void NingunTextoQuedaConMarcasDeMarkdown()
        {
            var conMarcas = Miembros.Value
                .Where(p => p.Value.Value.Contains("`") || p.Value.Value.Contains("**") || p.Value.Value.Contains("]("))
                .Select(p => p.Key)
                .ToList();

            Assert.Empty(conMarcas);
        }
    }
}
