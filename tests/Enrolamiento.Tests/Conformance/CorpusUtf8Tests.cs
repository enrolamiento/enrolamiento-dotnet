using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Enrolamiento.Tests.Fakes;
using Xunit;

namespace Enrolamiento.Tests.Conformance
{
    /// <summary>
    /// <c>utf8-corpus.json</c> (regla U1): cada caso son bytes y los code points que da decodificarlos con un U+FFFD
    /// por subparte maximal, sin quitar el BOM. El esperado lo da un oráculo independiente (Python).
    /// </summary>
    public class CorpusUtf8Tests
    {
        /// <summary>
        /// Por el camino real del SDK: el transporte responde un 500 con los bytes del caso y el texto leído es el
        /// <see cref="ErrorDeApi.Cuerpo"/> del error, que guarda el cuerpo tal como lo decodificó el cliente.
        /// </summary>
        [Fact]
        public async Task ElCuerpoLeidoPorElClienteEsElDelOraculo()
        {
            var casos = Vectores.CasosDelCorpus();
            var respuestas = casos
                .Select(c => TransporteFalso.Respuesta.ConBytes(500, FormatoDeVectores.BytesDeBase64("bytesBase64", c.GetProperty("bytesBase64"))))
                .ToArray();
            var transporte = new TransporteFalso(respuestas);
            using var http = new HttpClient(transporte);
            using var cliente = new ClienteEnrolamiento(new OpcionesCliente
            {
                Usuario = "11111111-1",
                Apikey = "apikey-de-prueba",
                MaxReintentos = 0,
                HttpClient = http,
            });
            var parametros = new Dictionary<string, object?> { ["rut"] = "11111111-1" };

            var fallas = new List<string>();
            foreach (var caso in casos)
            {
                var error = await Assert.ThrowsAnyAsync<ErrorDeApi>(
                    () => cliente.EnviarAsync("certificaciones_v1_consultar", parametros, null, CancellationToken.None));
                Comparar(caso, error.Cuerpo, fallas);
            }
            Assert.Equal(casos.Count, transporte.Pedidos.Count);
            Assert.True(fallas.Count == 0, $"{fallas.Count} de {casos.Count} casos distintos del oráculo:\n" + string.Join("\n", fallas.Take(10)));
        }

        /// <summary>El decodificador solo, sin el cliente: los mismos casos.</summary>
        [Fact]
        public void ElDecodificadorDaLoDelOraculo()
        {
            var casos = Vectores.CasosDelCorpus();
            var fallas = new List<string>();
            foreach (var caso in casos)
            {
                Comparar(caso, Utf8.Decodificar(FormatoDeVectores.BytesDeBase64("bytesBase64", caso.GetProperty("bytesBase64"))), fallas);
            }
            Assert.True(fallas.Count == 0, $"{fallas.Count} de {casos.Count} casos distintos del oráculo:\n" + string.Join("\n", fallas.Take(10)));
        }

        private static void Comparar(System.Text.Json.JsonElement caso, string texto, List<string> fallas)
        {
            var esperado = caso.GetProperty("esperado").EnumerateArray().Select(e => e.GetInt32()).ToArray();
            var obtenido = CodePoints(texto);
            if (!esperado.SequenceEqual(obtenido))
            {
                fallas.Add($"caso {caso.GetProperty("id").GetInt32()}: esperado [{string.Join(",", esperado)}], obtenido [{string.Join(",", obtenido)}]");
            }
        }

        /// <summary>Los code points de <paramref name="texto"/>; un surrogate suelto cuenta como su propio valor (y no está en el oráculo).</summary>
        internal static int[] CodePoints(string texto)
        {
            var puntos = new List<int>(texto.Length);
            for (var i = 0; i < texto.Length; i++)
            {
                if (char.IsHighSurrogate(texto[i]) && i + 1 < texto.Length && char.IsLowSurrogate(texto[i + 1]))
                {
                    puntos.Add(char.ConvertToUtf32(texto[i], texto[i + 1]));
                    i++;
                }
                else
                {
                    puntos.Add(texto[i]);
                }
            }
            return puntos.ToArray();
        }
    }
}
