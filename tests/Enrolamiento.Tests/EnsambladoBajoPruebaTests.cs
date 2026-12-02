using System.Linq;
using System.Reflection;
using System.Runtime.Versioning;
using Xunit;
using Xunit.Abstractions;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// La suite corre contra el destino de Enrolamiento que pidió la corrida (<c>ProbarContra</c>, o netstandard2.0 en
    /// net48) y no contra el que dejó otra corrida en la misma carpeta.
    /// </summary>
    public class EnsambladoBajoPruebaTests
    {
        private readonly ITestOutputHelper _salida;

        public EnsambladoBajoPruebaTests(ITestOutputHelper salida)
        {
            _salida = salida;
        }

        [Fact]
        public void ElEnsambladoCargadoEsElDestinoPedido()
        {
            var esperado = typeof(EnsambladoBajoPruebaTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Single(a => a.Key == "EnsambladoBajoPrueba").Value;
            var ensamblado = typeof(ClienteEnrolamiento).Assembly;
            var cargado = ensamblado.GetCustomAttribute<TargetFrameworkAttribute>()!.FrameworkName;
            _salida.WriteLine("Enrolamiento.dll cargado: " + cargado + " desde " + ensamblado.Location);
            var nombres = new System.Collections.Generic.Dictionary<string, string>
            {
                ["net8.0"] = ".NETCoreApp,Version=v8.0",
                ["netstandard2.0"] = ".NETStandard,Version=v2.0",
            };
            Assert.Equal(nombres[esperado!], cargado);
        }
    }
}
