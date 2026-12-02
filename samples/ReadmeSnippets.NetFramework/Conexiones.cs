using System.Net;

namespace ReadmeSnippets.NetFramework
{
    internal static class Conexiones
    {
        public static void AlArrancar()
        {
            #region readme
            // Al arrancar la consola o el servicio, antes del primer pedido a la API: más de 2 pedidos simultáneos.
            ServicePointManager.DefaultConnectionLimit = 20;
            #endregion
        }
    }
}
