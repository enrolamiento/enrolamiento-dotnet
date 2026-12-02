using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// Ningún valor de credenciales ni de parámetros sale por <c>ToString()</c> ni por <c>[DebuggerDisplay]</c>
    /// (decisión 6 y Global Constraints): ninguna clase pública es <c>record</c>, cuyo <c>ToString()</c> lista las
    /// propiedades.
    /// </summary>
    public class SinSecretosTests
    {
        private const string Sembrado = "VALOR-SEMBRADO-123";

        private static IEnumerable<Type> TiposPublicos() => typeof(ClienteEnrolamiento).Assembly.GetExportedTypes();

        [Fact]
        public void NingunTipoPublicoEsRecord()
        {
            var records = TiposPublicos()
                .Where(t => t.GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance) != null)
                .Select(t => t.FullName)
                .ToList();

            Assert.Empty(records);
        }

        /// <summary>Las clases públicas que se pueden crear sin argumentos y que tienen propiedades <c>string</c> asignables.</summary>
        private static List<(Type Tipo, List<PropertyInfo> Textos)> ClasesConTextosAsignables() =>
            TiposPublicos()
                .Where(t => t.IsClass && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) != null)
                .Select(t => (Tipo: t, Textos: t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Where(p => p.PropertyType == typeof(string) && p.CanWrite && p.SetMethod!.IsPublic && p.GetIndexParameters().Length == 0)
                    .ToList()))
                .Where(c => c.Textos.Count > 0)
                .ToList();

        [Fact]
        public void LasClasesRevisadasIncluyenOpcionesParametrosYModelos()
        {
            var revisadas = ClasesConTextosAsignables().Select(c => c.Tipo).ToList();

            Assert.Contains(typeof(OpcionesCliente), revisadas);
            Assert.Contains(typeof(OpcionesVerificar), revisadas);
            Assert.Contains(typeof(Certificado), revisadas);
            Assert.Contains(typeof(CafDescargarParametros), revisadas);
            // Toda clase …Parametros con algún texto; certificaciones_v1_stats no tiene parámetros.
            var parametros = TiposPublicos().Where(t => t.Name.EndsWith("Parametros", StringComparison.Ordinal)).ToList();
            Assert.Equal(34, parametros.Count);
            foreach (var tipo in parametros.Where(t => t.GetProperties().Any(p => p.PropertyType == typeof(string))))
            {
                Assert.Contains(tipo, revisadas);
            }
        }

        [Fact]
        public void NiToStringNiDebuggerDisplayMuestranLosTextos()
        {
            var filtran = new List<string>();
            foreach (var (tipo, textos) in ClasesConTextosAsignables())
            {
                var instancia = Activator.CreateInstance(tipo)!;
                foreach (var propiedad in textos) propiedad.SetValue(instancia, Sembrado);

                if ((instancia.ToString() ?? "").Contains(Sembrado)) filtran.Add(tipo.FullName + ".ToString()");
                var mostrado = DebuggerDisplay(tipo, instancia);
                if (mostrado != null && mostrado.Contains(Sembrado)) filtran.Add(tipo.FullName + " [DebuggerDisplay]");
            }

            Assert.True(filtran.Count == 0, "Muestran un valor sembrado: " + string.Join(", ", filtran));
        }

        [Fact]
        public void ElDebuggerDisplayDeUnaPropiedadSeEvalua()
        {
            Assert.Equal("Usuario=" + Sembrado, DebuggerDisplay(typeof(ConDebuggerDisplay), new ConDebuggerDisplay { Usuario = Sembrado }));
        }

        [DebuggerDisplay("Usuario={Usuario,nq}")]
        private sealed class ConDebuggerDisplay
        {
            public string? Usuario { get; set; }
        }

        /// <summary>
        /// El texto que mostraría el depurador por el <see cref="DebuggerDisplayAttribute"/> del tipo, o
        /// <see langword="null"/> si no tiene. Evalúa solo <c>{Propiedad}</c> y <c>{Propiedad,nq}</c>; otra expresión
        /// hace fallar la prueba, para no aprobar lo que no se pudo revisar.
        /// </summary>
        private static string? DebuggerDisplay(Type tipo, object instancia)
        {
            var atributo = tipo.GetCustomAttribute<DebuggerDisplayAttribute>(inherit: true);
            if (atributo is null) return null;
            return Regex.Replace(atributo.Value, @"\{([^}]*)\}", m =>
            {
                var nombre = m.Groups[1].Value.Replace(",nq", "").Trim();
                var propiedad = tipo.GetProperty(nombre, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (propiedad is null)
                {
                    throw new InvalidOperationException("No se sabe evaluar {" + m.Groups[1].Value + "} del [DebuggerDisplay] de " + tipo.FullName);
                }
                return propiedad.GetValue(instancia)?.ToString() ?? "null";
            });
        }
    }
}
