using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Xunit;

namespace Enrolamiento.Tests
{
    public class ConstantesTests
    {
        [Fact]
        public void Constantes()
        {
            Assert.Equal("0.1.0", ClienteEnrolamiento.VERSION);
            Assert.Equal("https://sandbox.enrolamiento.cl", ClienteEnrolamiento.URL_DEL_SANDBOX);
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
