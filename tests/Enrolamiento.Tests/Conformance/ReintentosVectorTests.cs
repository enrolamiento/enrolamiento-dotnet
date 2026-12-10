using System;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Enrolamiento.Tests.Fakes;
using Xunit;

namespace Enrolamiento.Tests.Conformance
{
    /// <summary>
    /// Los casos de <c>reintentos.json</c>, según la sección «<c>reintentos.json</c>» del README de los vectores: el
    /// transporte devuelve la secuencia del caso, la espera no espera y el azar vale 0,5. En el formato 2, si el caso trae
    /// <c>esperado.datos</c>, compara el valor JSON leído del 2xx (<see cref="RespuestaCruda.Datos"/>). En el formato 3,
    /// con <c>esperado.sinDatos</c>, la llamada no devolvió datos y el método tipado de la operación devuelve
    /// <see langword="null"/>, aunque declare un tipo de respuesta.
    /// </summary>
    public class ReintentosVectorTests
    {
        public static TheoryData<string> Casos() => Vectores.Nombres("reintentos");

        [Theory]
        [MemberData(nameof(Casos))]
        public async Task Caso(string nombre)
        {
            var caso = Vectores.Caso("reintentos", nombre);
            var entrada = caso.GetProperty("entrada");
            var esperado = caso.GetProperty("esperado");
            var operacion = entrada.GetProperty("operacion").GetString()!;

            var transporte = new TransporteFalso(entrada.GetProperty("respuestas").EnumerateArray().Select(Vectores.Respuesta).ToArray());
            using var http = new HttpClient(transporte);
            var opciones = new OpcionesCliente { Usuario = "11111111-1", Apikey = "apikey-de-prueba", HttpClient = http };
            if (entrada.TryGetProperty("opcionesDelCliente", out var delCliente))
            {
                foreach (var opcion in delCliente.EnumerateObject())
                {
                    switch (opcion.Name)
                    {
                        case "maxReintentos": opciones.MaxReintentos = opcion.Value.GetInt32(); break;
                        case "esperaMaximaMs": opciones.EsperaMaximaMs = opcion.Value.GetInt32(); break;
                        default: throw new InvalidOperationException("Opción del cliente sin traducir en la prueba: " + opcion.Name);
                    }
                }
            }
            using var cliente = new ClienteEnrolamiento(opciones);
            cliente.Esperar = (_, _) => Task.CompletedTask;
            cliente.Azar = () => 0.5;

            Task<RespuestaCruda> Llamar() => cliente.EnviarAsync(operacion, Vectores.Parametros(entrada), null, CancellationToken.None);
            if (esperado.TryGetProperty("lanza", out var lanza))
            {
                var error = await Assert.ThrowsAnyAsync<EnrolamientoError>(Llamar);
                Assert.Equal(lanza.GetString(), error.GetType().Name);
            }
            else
            {
                var respuesta = await Llamar();
                // Formato 2: el valor JSON que devolvió la llamada, el que lee la capa tipada (U3 y U5 ya aplicados).
                if (esperado.TryGetProperty("datos", out var datos))
                {
                    var leidos = Assert.NotNull(respuesta.Datos);
                    Assert.True(Vectores.IgualJson(datos, leidos), $"datos: se esperaba {datos.GetRawText()} y llegó {leidos.GetRawText()}");
                }
                // Formato 3: «sin datos» no es un error ni un valor, en la entrada por diccionario ni en la capa tipada.
                if (esperado.TryGetProperty("sinDatos", out _))
                {
                    Assert.Null(respuesta.Datos);
                    Assert.Null(LeerComoElMetodoTipado(operacion, respuesta));
                }
            }
            Assert.Equal(esperado.GetProperty("intentos").GetInt32(), transporte.Pedidos.Count);
            // Cada reintento repite el mismo pedido; Query lanza si un parámetro se repite.
            var primero = transporte.Pedidos[0];
            foreach (var pedido in transporte.Pedidos)
            {
                Assert.Equal(primero.Url, pedido.Url);
                Assert.Equal(primero.Query, pedido.Query);
                Assert.Equal(primero.Cuerpo, pedido.Cuerpo);
            }
        }

        /// <summary>
        /// Lo que devolvería el método <c>…Async</c> generado de <paramref name="operacion"/> con
        /// <paramref name="respuesta"/>: <see cref="ClienteEnrolamiento.LeerRespuesta{T}"/> con su tipo de respuesta.
        /// </summary>
        private static object? LeerComoElMetodoTipado(string operacion, RespuestaCruda respuesta)
        {
            var metodo = CapaTipadaTests.MetodosDeLosGrupos()[CapaTipadaTests.CaminoDe(Catalogo.Operaciones[operacion])];
            var tipo = metodo.ReturnType.GetGenericArguments().Single();
            var leer = typeof(ClienteEnrolamiento).GetMethod(nameof(ClienteEnrolamiento.LeerRespuesta), BindingFlags.NonPublic | BindingFlags.Static)!;
            return leer.MakeGenericMethod(tipo).Invoke(null, new object[] { operacion, respuesta });
        }
    }
}
