using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Enrolamiento;

namespace ReadmeSnippets
{
    internal static class Llamadas
    {
        public static async Task ProbarSinCuenta()
        {
            #region readme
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
            #endregion
        }

        public static async Task PrimeraLlamada()
        {
            #region readme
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
            #endregion
        }

        public static async Task AmbienteDeLaLlamada()
        {
            #region readme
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
            #endregion
            GC.KeepAlive(cafs);
        }

        public static async Task Errores(ClienteEnrolamiento cliente)
        {
            #region readme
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
            #endregion
        }

        public static async Task Reintentos()
        {
            #region readme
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
            #endregion
            GC.KeepAlive(certificacion);
        }

        public static void Version()
        {
            #region readme
            Console.WriteLine($"Enrolamiento {ClienteEnrolamiento.VERSION}, contrato {ClienteEnrolamiento.VERSION_DEL_CONTRATO}");
            #endregion
        }
    }
}
