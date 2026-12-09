using System;
using System.IO;
using System.Linq;
using System.Net.Http;

namespace Enrolamiento.ReleaseNotes
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            // Las notas van a un archivo: sin '\r' en Windows, como las escribe el CHANGELOG del repositorio.
            Console.Out.NewLine = "\n";
            if (args.Length > 0 && args[0] == "preparar")
            {
                return Preparacion.Ejecutar(args.Skip(1).ToList(), Directory.GetCurrentDirectory(), Console.Out, Console.Error,
                    ConsultarNuget, () => DateTime.UtcNow);
            }
            if (args.Length > 0 && args[0] == "borradores")
            {
                return Borradores.Ejecutar(args.Skip(1).ToList(), Console.Out, Console.Error);
            }
            return NotasDeVersion.Ejecutar(args, Directory.GetCurrentDirectory(), Console.Out, Console.Error);
        }

        /// <summary>El <c>index.json</c> de nuget.org. Sin red, <c>preparar</c> acepta <c>--linea-base X.Y.Z</c>.</summary>
        private static string ConsultarNuget()
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                return http.GetStringAsync(Preparacion.IndiceDeNuget).GetAwaiter().GetResult();
            }
            catch (Exception error) when (error is HttpRequestException || error is OperationCanceledException)
            {
                throw new InvalidOperationException("No se pudo leer " + Preparacion.IndiceDeNuget + " (" + error.Message +
                    "). Sin red, pase la última versión publicada con --linea-base X.Y.Z.");
            }
        }
    }
}
