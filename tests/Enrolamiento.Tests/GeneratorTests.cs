using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>Lo que <c>tools/Generator</c> escribe en <c>src/Enrolamiento/Generated/</c> desde el contrato.</summary>
    public class GeneratorTests
    {
        /// <summary><c>contract/openapi.json</c> del repositorio, buscado hacia arriba desde la carpeta de las pruebas.</summary>
        internal static string RutaDelContrato()
        {
            for (var carpeta = new DirectoryInfo(AppContext.BaseDirectory); carpeta != null; carpeta = carpeta.Parent)
            {
                var ruta = Path.Combine(carpeta.FullName, "contract", "openapi.json");
                if (File.Exists(ruta)) return ruta;
            }
            throw new InvalidOperationException("No se encontró contract/openapi.json sobre " + AppContext.BaseDirectory);
        }

        [Fact]
        public void VersionDelContratoEsLaDeInfoVersion()
        {
            using var contrato = JsonDocument.Parse(File.ReadAllBytes(RutaDelContrato()));
            var version = contrato.RootElement.GetProperty("info").GetProperty("version").GetString();
            Assert.Equal(ClienteEnrolamiento.VERSION_DEL_CONTRATO, version);
            Assert.Equal("1.21.1", ClienteEnrolamiento.VERSION_DEL_CONTRATO);
        }

        [Fact]
        public void CatalogoConLasOperacionesDelContratoSinAlias()
        {
            Assert.Equal(35, Catalogo.Operaciones.Count);
            foreach (var par in Catalogo.Operaciones) Assert.Equal(par.Key, par.Value.Id);
        }

        [Fact]
        public void LosAliasNoEstanEnElCatalogo()
        {
            // empresas_v1_consultar es alias (x-alias-de) de empresas_v1_datos: se salta, como en Node.
            Assert.False(Catalogo.Operaciones.ContainsKey("empresas_v1_consultar"));
            Assert.True(Catalogo.Operaciones.ContainsKey("empresas_v1_datos"));
        }

        [Fact]
        public void CafDescargar()
        {
            var op = Catalogo.Operaciones["caf_v1_descargar"];
            Assert.Equal("POST", op.MetodoHttp);
            Assert.Equal("/v1/caf/{rut}/descargar/{tipoDocumento}/{cantidad}", op.Ruta);
            Assert.Equal(new[] { "rut", "tipoDocumento", "cantidad" }, op.ParametrosRuta);
            Assert.Equal(new[] { "ambiente", "descargarCafAntiguos", "ultimoFolio" }, op.ParametrosQuery);
            Assert.Equal(new[] { "Contrasenna", "Data" }, op.CamposCuerpo);
            Assert.Equal(UbicacionAmbiente.Query, op.Ambiente);
            Assert.False(op.Idempotente);
            Assert.Equal(new[] { "409", "429" }, op.Automatico);
            Assert.Equal(new[] { "caf" }, op.Grupo);
            Assert.Equal("descargar", op.Nombre);
            Assert.Empty(op.QueryFija);
        }

        [Fact]
        public void EmpresasPermisosLlevaElAmbienteEnLaRuta()
        {
            var op = Catalogo.Operaciones["empresas_v1_permisos"];
            Assert.Equal(UbicacionAmbiente.Ruta, op.Ambiente);
            Assert.Equal(new[] { "rutEmpresa", "rutUsuario", "ambiente" }, op.ParametrosRuta);
        }

        [Fact]
        public void SinAmbiente()
        {
            Assert.Equal(UbicacionAmbiente.Ninguna, Catalogo.Operaciones["certificaciones_v1_consultar"].Ambiente);
        }

        [Fact]
        public void CabeceraXConsultarSii()
        {
            var conCabecera = Catalogo.Operaciones.Values.Where(o => o.Cabeceras.Count > 0).Select(o => o.Id).OrderBy(i => i, StringComparer.Ordinal);
            Assert.Equal(new[] { "caf_v1_anulacion_masiva_anular", "caf_v1_descargar" }, conCabecera);
            Assert.Equal("X-Consultar-Sii", Catalogo.Operaciones["caf_v1_descargar"].Cabeceras["consultarSii"]);
        }

        [Fact]
        public void IdempotenteSoloConXIdempotenteTrue()
        {
            // x-idempotente: "desconocido" no es true.
            Assert.False(Catalogo.Operaciones["caf_v1_anulacion_masiva_anular"].Idempotente);
            Assert.True(Catalogo.Operaciones["caf_v1_listar"].Idempotente);
        }

        [Fact]
        public void GrupoYNombreComoEnNode()
        {
            var op = Catalogo.Operaciones["caf_v1_anulacion_masiva_anular"];
            Assert.Equal(new[] { "caf" }, op.Grupo);
            Assert.Equal("anulacionMasivaAnular", op.Nombre);
            var v1 = Catalogo.Operaciones["certificaciones_v1_consultar"];
            Assert.Equal(new[] { "certificaciones", "v1" }, v1.Grupo);
            Assert.Equal("consultar", v1.Nombre);
        }

        [Fact]
        public void PortabilidadEstadoEsUnGetConElRutEnLaQuery()
        {
            var op = Catalogo.Operaciones["portabilidad_v1_estado"];
            Assert.Equal("GET", op.MetodoHttp);
            Assert.Equal("/v1/portabilidad/estado", op.Ruta);
            Assert.Empty(op.ParametrosRuta);
            Assert.Equal(new[] { "rut" }, op.ParametrosQuery);
            Assert.Empty(op.CamposCuerpo);
            // El contrato declara `rut` con required: false: sin él, la API responde el 500 ERROR_GENERAL.
            Assert.Empty(op.Requeridos);
            Assert.Equal(UbicacionAmbiente.Ninguna, op.Ambiente);
            Assert.True(op.Idempotente);
            Assert.Equal(new[] { "409", "FUNCION_NO_VERIFICABLE" }, op.Automatico);
            Assert.Equal(new[] { "ERROR_GENERAL" }, op.Manual);
            Assert.Equal(new[] { "FUNCION_NO_CONTRATADA", "PRODUCCION_NO_HABILITADA" }, op.Nunca);
            Assert.Equal(new[] { "portabilidad" }, op.Grupo);
            Assert.Equal("estado", op.Nombre);
        }

        [Fact]
        public void QueryFijaDeRespaldosDescargar()
        {
            var op = Catalogo.Operaciones["respaldos_v1_descargar"];
            Assert.Equal("json", op.QueryFija["formato"]);
            // El método no ofrece `formato`: va siempre fijo.
            Assert.DoesNotContain("formato", op.ParametrosQuery);
        }

        [Fact]
        public void Requeridos()
        {
            // El cuerpo de caf_v1_listar no es obligatorio (requestBody.required no es true): el certificado puede estar
            // en la plataforma.
            Assert.Equal(new[] { "rut", "tipoDocumento" }, Catalogo.Operaciones["caf_v1_listar"].Requeridos);
            Assert.Equal(new[] { "rut" }, Catalogo.Operaciones["portabilidad_v1_sesiones"].Requeridos);
            Assert.Empty(Catalogo.Operaciones["certificaciones_v1_stats"].Requeridos);
            Assert.Equal(new[] { "rut", "correoContactoEmpresa", "correoContactoSii" },
                Catalogo.Operaciones["certificaciones_v1_actualizar_casillas_intercambio"].Requeridos);
            // `ambiente` nunca es requerido: puede venir del cliente.
            Assert.DoesNotContain("ambiente", Catalogo.Operaciones["empresas_v1_permisos"].Requeridos);
        }
    }
}
