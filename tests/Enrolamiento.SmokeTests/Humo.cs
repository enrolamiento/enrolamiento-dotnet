using System;
using Xunit;

namespace Enrolamiento.SmokeTests
{
    /// <summary>Una prueba contra Prism: se salta, con el motivo, si falta <c>ENROLAMIENTO_PRISM_URL</c>.</summary>
    public sealed class FactContraPrismAttribute : FactAttribute
    {
        public FactContraPrismAttribute()
        {
            if (string.IsNullOrEmpty(Humo.UrlDePrism))
            {
                Skip = "Defina ENROLAMIENTO_PRISM_URL (p. ej. http://127.0.0.1:4010) con Prism sirviendo contract/openapi.json.";
            }
        }
    }

    /// <summary>
    /// Una prueba contra el sandbox público: se salta, con el motivo, si <c>ENROLAMIENTO_HUMO_SANDBOX</c> no es
    /// <c>1</c>. El sandbox es compartido (5 llamadas por segundo): estas pruebas hacen pocas.
    /// </summary>
    public sealed class FactContraElSandboxAttribute : FactAttribute
    {
        public FactContraElSandboxAttribute()
        {
            if (Environment.GetEnvironmentVariable("ENROLAMIENTO_HUMO_SANDBOX") != "1")
            {
                Skip = "Defina ENROLAMIENTO_HUMO_SANDBOX=1 para probar contra " + ClienteEnrolamiento.URL_DEL_SANDBOX + ".";
            }
        }
    }

    internal static class Humo
    {
        public static string? UrlDePrism => Environment.GetEnvironmentVariable("ENROLAMIENTO_PRISM_URL");

        /// <summary>RUT y certificado de los ejemplos del contrato; Prism y el sandbox aceptan cualquier valor válido.</summary>
        public const string Rut = "11111111-1";

        public const string Contrasenna = "********";

        public const string Data = "MIIC";
    }
}
