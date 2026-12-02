using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// Colección de las pruebas que cambian variables de entorno del proceso. Corre sin paralelismo y después de las
    /// colecciones paralelas, así ninguna otra prueba ve los valores que estas dejan un momento.
    /// </summary>
    [CollectionDefinition(Nombre, DisableParallelization = true)]
    public class EnvironmentCollection
    {
        public const string Nombre = "Variables de entorno";
    }
}
