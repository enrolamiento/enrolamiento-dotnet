using System;
using System.IO;

namespace Enrolamiento.ReleaseNotes
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            // Las notas van a un archivo: sin '\r' en Windows, como las escribe el CHANGELOG del repositorio.
            Console.Out.NewLine = "\n";
            return NotasDeVersion.Ejecutar(args, Directory.GetCurrentDirectory(), Console.Out, Console.Error);
        }
    }
}
