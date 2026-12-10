using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Enrolamiento;

namespace PackageTest
{
    /// <summary>
    /// El paquete instalado funciona: una llamada tipada (lee JSON con System.Text.Json) y un webhook firmado y
    /// verificado. Sale con 0 si todo calza; con una excepción si no.
    /// </summary>
    internal static class Program
    {
        private static int Main()
        {
            // Sin SynchronizationContext en una consola: igual que una app clásica que llama .GetAwaiter().GetResult().
            return Probar().GetAwaiter().GetResult();
        }

        private static async Task<int> Probar()
        {
            var ensamblado = typeof(ClienteEnrolamiento).Assembly;
            Console.WriteLine("Enrolamiento " + ClienteEnrolamiento.VERSION + " (" +
                ensamblado.GetCustomAttribute<TargetFrameworkAttribute>()!.FrameworkName + ") desde " + ensamblado.Location);
            Console.WriteLine("Contrato " + ClienteEnrolamiento.VERSION_DEL_CONTRATO);
            // VERSION no es const: se lee del ensamblado cargado, no de lo que copió el compilador en este.
            var esperada = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Single(a => a.Key == "VersionDelPaquete").Value;
            if (ClienteEnrolamiento.VERSION != esperada)
            {
                throw new InvalidOperationException("Se esperaba el paquete " + esperada + " y se cargó " + ClienteEnrolamiento.VERSION + ".");
            }
            // Y es la del ensamblado que corre (la informativa lleva +<commit> de SourceLink).
            var delEnsamblado = ensamblado.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
            if (ClienteEnrolamiento.VERSION != delEnsamblado)
            {
                throw new InvalidOperationException(
                    "ClienteEnrolamiento.VERSION es " + ClienteEnrolamiento.VERSION + " y el ensamblado cargado es " + delEnsamblado + ".");
            }

            var transporte = new TransporteFalso();
            using (var http = new HttpClient(transporte))
            using (var cliente = new ClienteEnrolamiento(new OpcionesCliente
            {
                Usuario = "11111111-1",
                Apikey = "apikey-de-prueba",
                Ambiente = Ambiente.Homologacion,
                HttpClient = http,
            }))
            {
                var stats = await cliente.Certificaciones.V1.StatsAsync().ConfigureAwait(false)
                    ?? throw new InvalidOperationException("StatsAsync devolvió null.");
                Console.WriteLine("StatsAsync: Total " + stats.Total + ", " + transporte.Url);
                if (stats.Total != 42) throw new InvalidOperationException("StatsAsync no leyó Total.");
            }

            var cuerpo = Encoding.UTF8.GetBytes("{\"evento\":\"prueba\"}");
            var cabeceras = Webhooks.Firmar(cuerpo, "secreto-de-prueba");
            var evento = Webhooks.Verificar(cuerpo, cabeceras, new OpcionesVerificar { Secreto = "secreto-de-prueba" });
            Console.WriteLine("Webhooks.Verificar: " + evento.Evento);
            if (evento.Evento != "prueba") throw new InvalidOperationException("Webhooks.Verificar no leyó el evento.");

            Paquete.Verificar();

            Console.WriteLine("OK");
            return 0;
        }

        private sealed class TransporteFalso : HttpMessageHandler
        {
            public string? Url { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Url = request.Method + " " + request.RequestUri;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"Total\":42,\"PorEstado\":{\"Completada\":40}}", Encoding.UTF8, "application/json"),
                    RequestMessage = request,
                });
            }
        }
    }
}
