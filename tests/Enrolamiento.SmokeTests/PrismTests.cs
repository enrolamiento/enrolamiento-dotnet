using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Enrolamiento.SmokeTests
{
    /// <summary>
    /// Una operación por grupo del cliente contra Prism: el SDK arma un pedido que el contrato acepta (si no, Prism
    /// responde un 4xx y el SDK lanza) y lee la respuesta 200 de ejemplo como su tipo.
    /// </summary>
    public class PrismTests
    {
        private static ClienteEnrolamiento Cliente() => new ClienteEnrolamiento(new OpcionesCliente
        {
            UrlBase = Humo.UrlDePrism,
            Usuario = "demo",
            Apikey = "demo",
            Ambiente = Ambiente.Homologacion,
            MaxReintentos = 0,
        });

        [FactContraPrism]
        public async Task Caf()
        {
            using var cliente = Cliente();
            var cafs = await cliente.Caf.ListarAsync(new CafListarParametros
            {
                rut = Humo.Rut,
                tipoDocumento = 33,
                Contrasenna = Humo.Contrasenna,
                Data = Humo.Data,
            });
            Assert.Equal(new long?[] { 1101, 1001 }, cafs!.Cafs!.Select(c => c.FolioInicial));
        }

        [FactContraPrism]
        public async Task CertificacionesV1()
        {
            using var cliente = Cliente();
            var certificacion = await cliente.Certificaciones.V1.ConsultarAsync(new CertificacionesV1ConsultarParametros { rut = Humo.Rut });
            Assert.Equal("Calle Ejemplo 123, Santiago", certificacion!.Direccion);
        }

        [FactContraPrism]
        public async Task CertificacionesV2()
        {
            using var cliente = Cliente();
            var iniciada = await cliente.Certificaciones.V2.IniciarAsync(new CertificacionesV2IniciarParametros
            {
                rut = Humo.Rut,
                Certificado = new Certificado { Contrasenna = Humo.Contrasenna, Data = Humo.Data },
                Productos = new[] { new Producto { Nombre = "Licencia mensual", Precio = 10000 } },
                Servicios = new[] { new Servicio { Nombre = "Implementación", Precio = 100000 } },
                Sets = new[] { Set.SetBasico },
            });
            Assert.True(iniciada);
        }

        [FactContraPrism]
        public async Task Certificados()
        {
            using var cliente = Cliente();
            var valido = await cliente.Certificados.ValidarAsync(new CertificadosValidarParametros
            {
                rut = Humo.Rut,
                actualizar = true,
                Contrasenna = Humo.Contrasenna,
                Data = Humo.Data,
            });
            Assert.True(valido);
        }

        [FactContraPrism]
        public async Task Empresas()
        {
            using var cliente = Cliente();
            var empresa = await cliente.Empresas.DatosAsync(new EmpresasDatosParametros
            {
                rut = Humo.Rut,
                representantes = true,
                Contrasenna = Humo.Contrasenna,
                Data = Humo.Data,
            });
            Assert.Equal("Calle Ejemplo 123, Santiago", empresa!.Direccion);
        }

        [FactContraPrism]
        public async Task Portabilidad()
        {
            using var cliente = Cliente();
            var sesion = await cliente.Portabilidad.SesionesAsync(new PortabilidadSesionesParametros
            {
                rut = Humo.Rut,
                email = "contacto@ejemplo.cl",
                prueba = false,
                referencia_externa = "cliente-4821",
                url_retorno = "https://erp.ejemplo.cl/portabilidad/volver",
            });
            Assert.Equal("9b1e4c7a2d5f48e0b3a6c9d2e5f8a1b4", sesion!.id);
        }

        [FactContraPrism]
        public async Task Respaldos()
        {
            using var cliente = Cliente();
            var lista = await cliente.Respaldos.ListarAsync(new RespaldosListarParametros { rut = Humo.Rut });
            Assert.Equal("3f9c2a7e5b1d4c08a6e2f0b9d7c41e53", lista!.respaldos.First().id);
        }
    }
}
