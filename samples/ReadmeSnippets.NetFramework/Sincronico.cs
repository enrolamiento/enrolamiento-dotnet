using Enrolamiento;

namespace ReadmeSnippets.NetFramework
{
    #region readme
    public static class Api
    {
        // Una sola instancia para toda la aplicación.
        public static readonly ClienteEnrolamiento Cliente =
            new ClienteEnrolamiento(new OpcionesCliente { Ambiente = Ambiente.Homologacion });
    }
    #endregion

    internal static class Sincronico
    {
        public static int? Total()
        {
            #region readme
            // Desde código sincrónico (un Page_Load, un controlador MVC 5 que no es async): no se cuelga.
            var estadisticas = Api.Cliente.Certificaciones.V1.StatsAsync().GetAwaiter().GetResult();
            #endregion
            return estadisticas?.Total;
        }
    }
}
