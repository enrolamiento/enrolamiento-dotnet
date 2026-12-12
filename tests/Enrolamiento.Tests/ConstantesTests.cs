using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace Enrolamiento.Tests
{
    public class ConstantesTests
    {
        [Fact]
        public void Constantes()
        {
            Assert.Equal("0.4.0", ClienteEnrolamiento.VERSION);
            Assert.Equal("https://sandbox.enrolamiento.cl", ClienteEnrolamiento.URL_DEL_SANDBOX);
        }

        /// <summary>
        /// Las versiones no son <c>const</c>: un <c>const</c> se copia en el ensamblado de quien lo usa, y una librería
        /// compilada contra una versión informaría esa aunque corra con otra.
        /// </summary>
        [Theory]
        [InlineData(nameof(ClienteEnrolamiento.VERSION))]
        [InlineData(nameof(ClienteEnrolamiento.VERSION_DEL_CONTRATO))]
        public void LasVersionesSeLeenEnEjecucion(string nombre)
        {
            var campo = typeof(ClienteEnrolamiento).GetField(nombre, BindingFlags.Public | BindingFlags.Static)!;
            Assert.False(campo.IsLiteral, nombre + " es const.");
            Assert.True(campo.IsInitOnly, nombre + " no es readonly.");
            Assert.Equal(typeof(string), campo.FieldType);
        }

        [Fact]
        public void Firmado() =>
            Assert.NotEmpty(typeof(ClienteEnrolamiento).Assembly.GetName().GetPublicKeyToken()!);

        [Fact]
        public void InternosVisiblesParaLasPruebasConLaMismaClave()
        {
            var sdk = typeof(ClienteEnrolamiento).Assembly.GetName().GetPublicKey()!;
            var pruebas = typeof(ConstantesTests).Assembly.GetName().GetPublicKey()!;
            Assert.Equal(sdk, pruebas);

            var visibles = typeof(ClienteEnrolamiento).Assembly
                .GetCustomAttributes(typeof(InternalsVisibleToAttribute), false)
                .Cast<InternalsVisibleToAttribute>()
                .Select(a => a.AssemblyName);
            var esperado = "Enrolamiento.Tests, PublicKey=" + string.Concat(pruebas.Select(b => b.ToString("x2")));
            Assert.Contains(esperado, visibles, StringComparer.OrdinalIgnoreCase);
        }
    }
}
