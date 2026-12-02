namespace Enrolamiento
{
    /// <summary>
    /// Ambiente del SII en el que opera la API, para las operaciones que lo reciben. Sin él la API opera en producción,
    /// así que el SDK no envía esas operaciones sin un ambiente (decisión 2 de la guía).
    /// </summary>
    public enum Ambiente
    {
        /// <summary>Homologación (certificación) del SII: <c>0</c>.</summary>
        Homologacion = 0,

        /// <summary>Producción del SII: <c>1</c>.</summary>
        Produccion = 1,
    }
}
