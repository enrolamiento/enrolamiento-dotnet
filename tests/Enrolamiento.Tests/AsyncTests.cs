using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// Review Focus 2: una app con un <see cref="SynchronizationContext"/> de un hilo (ASP.NET clásico, WinForms) que
    /// bloquea con <c>.GetAwaiter().GetResult()</c> no se cuelga, porque todo <c>await</c> del SDK lleva
    /// <c>.ConfigureAwait(false)</c>.
    /// </summary>
    public class AsyncTests
    {
        /// <summary>
        /// Un contexto de un solo hilo que ejecuta, en orden, lo que se le publica: como el de ASP.NET clásico. Si ese
        /// hilo queda bloqueado esperando una tarea cuya continuación se publicó aquí, no la ejecuta nunca.
        /// </summary>
        private sealed class ContextoDeUnHilo : SynchronizationContext
        {
            private readonly BlockingCollection<(SendOrPostCallback Llamada, object? Estado)> _cola =
                new BlockingCollection<(SendOrPostCallback, object?)>();

            public int Publicadas;

            public override void Post(SendOrPostCallback d, object? state)
            {
                Interlocked.Increment(ref Publicadas);
                _cola.Add((d, state));
            }

            public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

            public override SynchronizationContext CreateCopy() => this;

            /// <summary>Bombea la cola en el hilo actual hasta <see cref="Terminar"/>.</summary>
            public void Bombear()
            {
                SetSynchronizationContext(this);
                foreach (var (llamada, estado) in _cola.GetConsumingEnumerable()) llamada(estado);
            }

            public void Terminar() => _cola.CompleteAdding();
        }

        /// <summary>
        /// Un transporte que responde stats 10 ms después, como uno real: el pedido no termina en el acto y cada
        /// <c>await</c> del SDK se suspende de verdad. Usa <c>ConfigureAwait(false)</c> (y no <c>Task.Yield()</c>, que
        /// publica en el contexto del hilo que llama): lo que se prueba es el SDK, no el transporte.
        /// </summary>
        private sealed class TransporteDiferido : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                await Task.Delay(10, cancellationToken).ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"Total\":3970}", Encoding.UTF8, "application/json"),
                    RequestMessage = request,
                };
            }
        }

        [Fact]
        public void GetResultBajoUnContextoDeUnHiloNoSeCuelga()
        {
            using var http = new HttpClient(new TransporteDiferido());
            using var cliente = new ClienteEnrolamiento(new OpcionesCliente { Usuario = "u", Apikey = "k", HttpClient = http });
            var contexto = new ContextoDeUnHilo();
            Estadisticas? resultado = null;
            Exception? fallo = null;

            var hilo = new Thread(contexto.Bombear) { IsBackground = true };
            hilo.Start();
            contexto.Post(_ =>
            {
                try
                {
                    // El hilo del contexto se bloquea: lo que el SDK publique en él no corre nunca.
                    resultado = cliente.Certificaciones.V1.StatsAsync().GetAwaiter().GetResult();
                }
                catch (Exception error)
                {
                    fallo = error;
                }
                finally
                {
                    contexto.Terminar();
                }
            }, null);

            Assert.True(hilo.Join(TimeSpan.FromSeconds(5)), "StatsAsync().GetAwaiter().GetResult() se colgó bajo un contexto de un hilo.");
            Assert.Null(fallo);
            Assert.Equal(3970, resultado!.Total);
            // Solo la llamada de la prueba pasó por el contexto: el SDK no publicó nada en él.
            Assert.Equal(1, contexto.Publicadas);
        }

        // --- Todo await del SDK lleva .ConfigureAwait(false) ---

        /// <summary>La raíz del repositorio: la carpeta con <c>Enrolamiento.sln</c>, buscada hacia arriba desde las pruebas.</summary>
        private static string RaizDelRepositorio()
        {
            for (var carpeta = new DirectoryInfo(AppContext.BaseDirectory); carpeta != null; carpeta = carpeta.Parent)
            {
                if (File.Exists(Path.Combine(carpeta.FullName, "Enrolamiento.sln"))) return carpeta.FullName;
            }
            throw new InvalidOperationException("No se encontró Enrolamiento.sln sobre " + AppContext.BaseDirectory);
        }

        /// <summary>Los <c>.cs</c> de <c>src/Enrolamiento</c>, también los generados, sin <c>bin</c> ni <c>obj</c>.</summary>
        private static List<string> FuentesDelSdk()
        {
            var carpeta = Path.Combine(RaizDelRepositorio(), "src", "Enrolamiento");
            var separador = Path.DirectorySeparatorChar;
            return Directory.GetFiles(carpeta, "*.cs", SearchOption.AllDirectories)
                .Where(r => !r.Contains(separador + "bin" + separador) && !r.Contains(separador + "obj" + separador))
                .OrderBy(r => r, StringComparer.Ordinal)
                .ToList();
        }

        /// <summary>El texto sin comentarios ni literales de texto (quedan espacios, para no juntar tokens).</summary>
        internal static string SinComentariosNiTextos(string fuente)
        {
            var resultado = new StringBuilder(fuente.Length);
            var i = 0;
            while (i < fuente.Length)
            {
                var c = fuente[i];
                var siguiente = i + 1 < fuente.Length ? fuente[i + 1] : '\0';
                if (c == '/' && siguiente == '/')
                {
                    while (i < fuente.Length && fuente[i] != '\n') i++;
                    continue;
                }
                if (c == '/' && siguiente == '*')
                {
                    var fin = fuente.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = fin < 0 ? fuente.Length : fin + 2;
                    resultado.Append(' ');
                    continue;
                }
                if (c == '\'' )
                {
                    i++;
                    while (i < fuente.Length && fuente[i] != '\'') i += fuente[i] == '\\' ? 2 : 1;
                    i++;
                    resultado.Append("' '");
                    continue;
                }
                if (c == '"' || ((c == '@' || c == '$') && siguiente == '"') || (c == '$' && siguiente == '@') || (c == '@' && siguiente == '$'))
                {
                    var literal = false;
                    while (fuente[i] != '"')
                    {
                        if (fuente[i] == '@') literal = true;
                        i++;
                    }
                    i++;
                    while (i < fuente.Length)
                    {
                        if (literal && fuente[i] == '"' && i + 1 < fuente.Length && fuente[i + 1] == '"') { i += 2; continue; }
                        if (!literal && fuente[i] == '\\') { i += 2; continue; }
                        if (fuente[i] == '"') break;
                        i++;
                    }
                    i++;
                    resultado.Append("\"\"");
                    continue;
                }
                resultado.Append(c);
                i++;
            }
            return resultado.ToString();
        }

        /// <summary>
        /// Cada <c>await</c> cuya expresión no termina en <c>.ConfigureAwait(false)</c>. La expresión va desde el
        /// <c>await</c> hasta el <c>;</c>, la <c>,</c> o el paréntesis que la cierra, fuera de paréntesis anidados.
        /// </summary>
        internal static List<string> AwaitsSinConfigureAwait(string fuente)
        {
            var codigo = SinComentariosNiTextos(fuente);
            var faltan = new List<string>();
            foreach (Match await in Regex.Matches(codigo, @"\bawait\b"))
            {
                var profundidad = 0;
                var fin = await.Index + await.Length;
                for (; fin < codigo.Length; fin++)
                {
                    var c = codigo[fin];
                    if (c == '(' || c == '[' || c == '{') profundidad++;
                    else if (c == ')' || c == ']' || c == '}')
                    {
                        if (profundidad == 0) break;
                        profundidad--;
                    }
                    else if ((c == ';' || c == ',') && profundidad == 0) break;
                }
                var expresion = codigo.Substring(await.Index, fin - await.Index).Trim();
                if (!Regex.IsMatch(expresion, @"\.\s*ConfigureAwait\s*\(\s*false\s*\)$"))
                {
                    var linea = codigo.Take(await.Index).Count(ch => ch == '\n') + 1;
                    faltan.Add("línea " + linea + ": " + Regex.Replace(expresion, @"\s+", " "));
                }
            }
            return faltan;
        }

        [Theory]
        [InlineData("var x = await Hacer().ConfigureAwait(false);", 0)]
        [InlineData("using var r = await http.SendAsync(m, ct)\n    .ConfigureAwait(false);", 0)]
        [InlineData("return (await Leer().ConfigureAwait(false)).Valor;", 0)]
        [InlineData("Llamar(await A().ConfigureAwait(false), await B().ConfigureAwait(false));", 0)]
        [InlineData("// await Comentado();\nvar s = \"await Texto()\";", 0)]
        [InlineData("var x = await Hacer();", 1)]
        [InlineData("var x = await Hacer().ConfigureAwait(true);", 1)]
        [InlineData("var x = await Hacer().ConfigureAwait(false).Algo();", 1)]
        [InlineData("return (await Leer()).Valor;", 1)]
        [InlineData("Llamar(await A().ConfigureAwait(false), await B());", 1)]
        [InlineData("await foreach (var x in Lista()) { }", 1)]
        [InlineData("var s = $\"{a}\"; await Hacer();", 1)]
        public void ElDetectorDeAwaitsSinConfigureAwaitFunciona(string fuente, int esperados)
        {
            Assert.Equal(esperados, AwaitsSinConfigureAwait(fuente).Count);
        }

        [Fact]
        public void TodoAwaitDelSdkLlevaConfigureAwaitFalse()
        {
            var fuentes = FuentesDelSdk();
            var raiz = Path.Combine(RaizDelRepositorio(), "src", "Enrolamiento");
            var relativas = fuentes.Select(f => f.Substring(raiz.Length + 1).Replace('\\', '/')).ToList();
            // Lo generado también se revisa.
            Assert.Contains("ClienteEnrolamiento.cs", relativas);
            Assert.Contains("Generated/Grupos.g.cs", relativas);
            Assert.Contains("Generated/Parametros.g.cs", relativas);

            var awaits = 0;
            var faltan = new List<string>();
            foreach (var (fuente, relativa) in fuentes.Zip(relativas, (f, r) => (f, r)))
            {
                var texto = File.ReadAllText(fuente);
                awaits += Regex.Matches(SinComentariosNiTextos(texto), @"\bawait\b").Count;
                faltan.AddRange(AwaitsSinConfigureAwait(texto).Select(f => relativa + ", " + f));
            }

            Assert.True(awaits >= 5, "Se esperaban los await del núcleo; se encontraron " + awaits + ".");
            Assert.True(faltan.Count == 0, "await sin .ConfigureAwait(false):\n" + string.Join("\n", faltan));
        }
    }
}
