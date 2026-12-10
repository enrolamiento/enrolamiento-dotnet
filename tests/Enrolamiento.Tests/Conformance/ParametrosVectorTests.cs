using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Enrolamiento.Tests.Fakes;
using Xunit;

namespace Enrolamiento.Tests.Conformance
{
    /// <summary>
    /// Los casos de <c>ambiente.json</c> y <c>parametros.json</c>, según la sección «<c>ambiente.json</c> y
    /// <c>parametros.json</c>» del README de los vectores. Entran por la entrada por diccionario del cliente, que usa
    /// los nombres del catálogo, los mismos de los vectores (un parámetro de cabecera por su clave de <c>enCabecera</c>,
    /// <c>consultarSii</c>): no hay nada que traducir. En el formato 2, las <c>cabeceras</c> de las opciones van en
    /// <see cref="OpcionesCliente.Cabeceras"/> y <see cref="OpcionesLlamada.Cabeceras"/>, con <c>null</c> tal cual, y se
    /// comparan la query sin decodificar y el <c>User-Agent</c>.
    /// </summary>
    public class ParametrosVectorTests
    {
        public static TheoryData<string> CasosDeAmbiente() => Vectores.Nombres("ambiente");

        public static TheoryData<string> CasosDeParametros() => Vectores.Nombres("parametros");

        [Theory]
        [MemberData(nameof(CasosDeAmbiente))]
        public Task CasoDeAmbiente(string nombre) => Correr(Vectores.Caso("ambiente", nombre));

        [Theory]
        [MemberData(nameof(CasosDeParametros))]
        public Task CasoDeParametros(string nombre) => Correr(Vectores.Caso("parametros", nombre));

        private static async Task Correr(JsonElement caso)
        {
            var entrada = caso.GetProperty("entrada");
            var esperado = caso.GetProperty("esperado");
            var operacion = entrada.GetProperty("operacion").GetString()!;

            // `metodo` es el de Node; el catálogo guarda grupo y nombre en esa forma.
            var op = Catalogo.Operaciones[operacion];
            Assert.Equal(entrada.GetProperty("metodo").GetString(), string.Join(".", op.Grupo.Concat(new[] { op.Nombre })));

            var parametros = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var propiedad in entrada.GetProperty("params").EnumerateObject()) parametros[propiedad.Name] = propiedad.Value;

            var transporte = TransporteFalso.Ok();
            using var http = new HttpClient(transporte);
            var ambienteDelCliente = entrada.GetProperty("ambienteDelCliente");
            using var cliente = new ClienteEnrolamiento(new OpcionesCliente
            {
                Usuario = "11111111-1",
                Apikey = "apikey-de-prueba",
                Ambiente = ambienteDelCliente.ValueKind == JsonValueKind.Null ? null : (Enrolamiento.Ambiente?)ambienteDelCliente.GetInt32(),
                HttpClient = http,
                Cabeceras = Cabeceras(entrada, "opcionesDelCliente"),
            });
            var deLaLlamada = entrada.TryGetProperty("opcionesDeLlamada", out _)
                ? new OpcionesLlamada { Cabeceras = Cabeceras(entrada, "opcionesDeLlamada") }
                : null;

            if (!esperado.GetProperty("envia").GetBoolean())
            {
                Assert.Equal("ErrorDeConfiguracion", esperado.GetProperty("error").GetString());
                var error = await Assert.ThrowsAsync<ErrorDeConfiguracion>(
                    () => cliente.EnviarAsync(operacion, parametros, deLaLlamada, CancellationToken.None));
                Assert.Empty(transporte.Pedidos);
                ComprobarMensaje(entrada.GetProperty("params"), error.Message);
                foreach (var opciones in new[] { "opcionesDelCliente", "opcionesDeLlamada" })
                {
                    if (entrada.TryGetProperty(opciones, out var conOpciones)) ComprobarMensaje(conOpciones.GetProperty("cabeceras"), error.Message);
                }
                if (esperado.TryGetProperty("sugerencia", out var sugerencia))
                {
                    Assert.Contains("la operación no recibe ", error.Message);
                    if (sugerencia.ValueKind == JsonValueKind.Null)
                    {
                        Assert.DoesNotContain("¿quiso decir", error.Message);
                    }
                    else
                    {
                        var propuestas = Regex.Matches(error.Message, "¿quiso decir `([^`]+)`\\?").Cast<Match>().Select(m => m.Groups[1].Value);
                        Assert.Equal(new[] { sugerencia.GetString() }, propuestas);
                    }
                }
                return;
            }

            await cliente.EnviarAsync(operacion, parametros, deLaLlamada, CancellationToken.None);
            var pedido = Assert.Single(transporte.Pedidos);
            Assert.Equal(esperado.GetProperty("metodoHttp").GetString(), pedido.Metodo);
            Assert.Equal(esperado.GetProperty("ruta").GetString(), pedido.Ruta);

            var query = esperado.GetProperty("query").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
            Assert.Equal(query.OrderBy(p => p.Key, StringComparer.Ordinal), pedido.Query.OrderBy(p => p.Key, StringComparer.Ordinal));

            var cuerpo = esperado.GetProperty("cuerpo");
            if (cuerpo.ValueKind == JsonValueKind.Null)
            {
                Assert.Null(pedido.Cuerpo);
            }
            else
            {
                Assert.NotNull(pedido.Cuerpo);
                using var enviado = JsonDocument.Parse(pedido.Cuerpo!);
                Assert.True(Vectores.IgualJson(cuerpo, enviado.RootElement), $"Esperado {cuerpo.GetRawText()}, enviado {pedido.Cuerpo}");
            }

            var cabecerasX = pedido.Cabeceras
                .Where(c => c.Key.StartsWith("x-", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(c => c.Key.ToLowerInvariant(), c => c.Value);
            var cabecerasEsperadas = esperado.TryGetProperty("cabeceras", out var conCabeceras)
                ? conCabeceras.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!)
                : new Dictionary<string, string>();
            Assert.Equal(cabecerasEsperadas.OrderBy(p => p.Key, StringComparer.Ordinal), cabecerasX.OrderBy(p => p.Key, StringComparer.Ordinal));

            // Formato 2: la query tal como va en la URL, sin decodificar; el orden no importa.
            if (esperado.TryGetProperty("queryCodificada", out var queryCodificada))
            {
                var esperada = queryCodificada.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
                Assert.Equal(esperada.OrderBy(p => p.Key, StringComparer.Ordinal), QueryCodificada(pedido.Url).OrderBy(p => p.Key, StringComparer.Ordinal));
            }
            // Formato 2: el User-Agent del SDK, siempre primero, y el del integrador detrás.
            if (esperado.TryGetProperty("userAgentDelIntegrador", out var delIntegrador))
            {
                var propio = "enrolamiento-dotnet/" + ClienteEnrolamiento.VERSION;
                var userAgent = Assert.Single(pedido.Cabeceras, c => c.Key.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)).Value;
                Assert.Equal(delIntegrador.ValueKind == JsonValueKind.Null ? propio : propio + " " + delIntegrador.GetString(), userAgent);
            }
        }

        /// <summary>Las <c>cabeceras</c> de <c>entrada.&lt;clave&gt;</c> (formato 2), con <c>null</c> tal cual; si no vienen, <see langword="null"/>.</summary>
        private static IDictionary<string, string>? Cabeceras(JsonElement entrada, string clave)
        {
            if (!entrada.TryGetProperty(clave, out var opciones)) return null;
            return opciones.GetProperty("cabeceras").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!, StringComparer.Ordinal);
        }

        /// <summary>La query de una URL sin decodificar: de nombre a valor, partida en <c>&amp;</c> y cada par en el primer <c>=</c>.</summary>
        private static Dictionary<string, string> QueryCodificada(string url)
        {
            var resultado = new Dictionary<string, string>(StringComparer.Ordinal);
            var inicio = url.IndexOf('?');
            if (inicio < 0) return resultado;
            var fin = url.IndexOf('#', inicio);
            var query = fin < 0 ? url.Substring(inicio + 1) : url.Substring(inicio + 1, fin - inicio - 1);
            foreach (var par in query.Length == 0 ? Array.Empty<string>() : query.Split('&'))
            {
                var igual = par.IndexOf('=');
                var nombre = igual < 0 ? par : par.Substring(0, igual);
                Assert.False(resultado.ContainsKey(nombre), "La query repite el parámetro `" + nombre + "`.");
                resultado[nombre] = igual < 0 ? "" : par.Substring(igual + 1);
            }
            return resultado;
        }

        /// <summary>Decisión 6: el mensaje no repite como palabra ningún valor de texto de 4 caracteres o más.</summary>
        private static void ComprobarMensaje(JsonElement parametros, string mensaje)
        {
            foreach (var propiedad in parametros.EnumerateObject())
            {
                if (propiedad.Value.ValueKind != JsonValueKind.String) continue;
                var valor = propiedad.Value.GetString()!;
                if (valor.Length < 4) continue;
                var patron = "(?<![\\p{L}\\p{N}_-])" + Regex.Escape(valor) + "(?![\\p{L}\\p{N}_-])";
                Assert.False(Regex.IsMatch(mensaje, patron), $"El mensaje repite el valor de `{propiedad.Name}`: {mensaje}");
            }
        }
    }
}
