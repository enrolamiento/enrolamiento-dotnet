using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Enrolamiento.Tests.Conformance
{
    /// <summary>Los casos de <c>webhooks.json</c>, según la sección «<c>webhooks.json</c>» del README de los vectores.</summary>
    public class WebhooksVectorTests
    {
        public static TheoryData<string> Casos() => Vectores.Nombres("webhooks");

        /// <summary>Cuerpo, cabeceras y opciones de un caso.</summary>
        internal static (byte[] Cuerpo, Dictionary<string, string> Cabeceras, OpcionesVerificar Opciones) Entrada(
            JsonElement caso)
        {
            var entrada = caso.GetProperty("entrada");
            var cuerpo = Convert.FromBase64String(entrada.GetProperty("cuerpoBase64").GetString()!);
            var cabeceras = entrada.GetProperty("cabeceras").EnumerateObject()
                .ToDictionary(p => p.Name, p => p.Value.GetString()!);
            var opciones = new OpcionesVerificar
            {
                Secreto = entrada.GetProperty("secreto").GetString(),
                AhoraMs = entrada.GetProperty("ahora").GetInt64(),
            };
            if (entrada.TryGetProperty("toleranciaMs", out var tolerancia)) opciones.ToleranciaMs = tolerancia.GetInt32();
            return (cuerpo, cabeceras, opciones);
        }

        [Theory]
        [MemberData(nameof(Casos))]
        public void Caso(string nombre)
        {
            var caso = Vectores.Caso("webhooks", nombre);
            var (cuerpo, cabeceras, opciones) = Entrada(caso);
            var esperado = caso.GetProperty("esperado");

            if (!esperado.GetProperty("valido").GetBoolean())
            {
                Assert.Equal("ErrorDeFirma", esperado.GetProperty("error").GetString());
                Assert.Throws<ErrorDeFirma>(() => Webhooks.Verificar(cuerpo, cabeceras, opciones));
                return;
            }

            var evento = Webhooks.Verificar(cuerpo, cabeceras, opciones);
            var esperadoEvento = esperado.GetProperty("evento");
            Assert.True(
                Vectores.IgualJson(esperadoEvento, evento.Cuerpo),
                $"Esperado {esperadoEvento.GetRawText()}, recibido {evento.Cuerpo.GetRawText()}");
            Assert.Equal(esperadoEvento.GetProperty("evento").GetString(), evento.Evento);

            var fecha = cabeceras.First(c => c.Key.Equals("X-Enrolamiento-Fecha", StringComparison.OrdinalIgnoreCase)).Value;
            var firmadas = Webhooks.Firmar(cuerpo, opciones.Secreto!, fecha);
            Assert.Equal(cabeceras.Count, firmadas.Count);
            foreach (var cabecera in cabeceras)
            {
                var firmada = firmadas.Single(f => f.Key.Equals(cabecera.Key, StringComparison.OrdinalIgnoreCase));
                Assert.Equal(cabecera.Value, firmada.Value);
            }
        }
    }
}
