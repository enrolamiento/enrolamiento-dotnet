using System.Threading.Tasks;
using Xunit;

namespace Enrolamiento.SmokeTests
{
    /// <summary>
    /// El sandbox público (<see cref="ClienteEnrolamiento.URL_DEL_SANDBOX"/>) responde los ejemplos del contrato, sin
    /// estado y con cualquier credencial: lo que prueba un integrador sin cuenta.
    /// </summary>
    public class SandboxTests
    {
        [FactContraElSandbox]
        public async Task StatsRespondeConCertificaciones()
        {
            using var cliente = new ClienteEnrolamiento(new OpcionesCliente
            {
                UrlBase = ClienteEnrolamiento.URL_DEL_SANDBOX,
                Usuario = "11111111-1",
                Apikey = "cualquiera",
                Ambiente = Ambiente.Homologacion,
            });
            var stats = await cliente.Certificaciones.V1.StatsAsync();
            Assert.True(stats!.Total > 0);
        }
    }
}
