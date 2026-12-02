using System;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Enrolamiento.Tests.Fakes;
using Xunit;

namespace Enrolamiento.Tests.Conformance
{
    /// <summary>
    /// Los casos de <c>errores.json</c>, según la sección «<c>errores.json</c>» del README de los vectores: el transporte
    /// devuelve la respuesta del caso y el cliente llama con <c>MaxReintentos = 0</c>.
    /// </summary>
    public class ErroresVectorTests
    {
        public static TheoryData<string> Casos() => Vectores.Nombres("errores");

        [Theory]
        [MemberData(nameof(Casos))]
        public async Task Caso(string nombre)
        {
            var caso = Vectores.Caso("errores", nombre);
            var entrada = caso.GetProperty("entrada");
            var esperado = caso.GetProperty("esperado");
            var operacion = entrada.GetProperty("operacion").GetString()!;

            var transporte = new TransporteFalso(Vectores.Respuesta(entrada.GetProperty("respuesta")));
            using var http = new HttpClient(transporte);
            using var cliente = new ClienteEnrolamiento(new OpcionesCliente
            {
                Usuario = "11111111-1",
                Apikey = "apikey-de-prueba",
                MaxReintentos = 0,
                HttpClient = http,
            });

            var error = await Assert.ThrowsAnyAsync<ErrorDeApi>(
                () => cliente.EnviarAsync(operacion, Vectores.Parametros(entrada), null, CancellationToken.None));
            Assert.Single(transporte.Pedidos);

            Assert.Equal(esperado.GetProperty("clase").GetString(), error.GetType().Name);
            Assert.Equal(esperado.GetProperty("jerarquia").EnumerateArray().Select(e => e.GetString()!), Vectores.Jerarquia(error));
            Assert.Equal(esperado.GetProperty("status").GetInt32(), error.Status);
            Assert.Equal(TextoONull(esperado, "codigo"), error.Codigo);
            Assert.Equal(TextoONull(esperado, "subcodigo"), error.Subcodigo);
            Assert.Equal(esperado.GetProperty("mensaje").GetString(), error.Mensaje);
            Assert.Equal(TextoONull(esperado, "reintentable"), error.Reintentable);
            Assert.Equal(esperado.GetProperty("operacion").GetString(), error.Operacion);
            Assert.Equal(esperado.GetProperty("urlDeAyuda").GetString(), error.UrlDeAyuda);
        }

        private static string? TextoONull(JsonElement esperado, string campo)
        {
            var valor = esperado.GetProperty(campo);
            return valor.ValueKind == JsonValueKind.Null ? null : valor.GetString();
        }
    }
}
