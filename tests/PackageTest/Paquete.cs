using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace PackageTest
{
    /// <summary>
    /// Lo que publica nuget.org es lo que dice el <c>.nuspec</c> del paquete instalado: el README, la licencia MIT, la
    /// URL del sitio y la del repositorio con su commit (SourceLink), los dos destinos con <c>System.Text.Json</c> solo
    /// en <c>netstandard2.0</c>, cada uno con su <c>Enrolamiento.xml</c> para IntelliSense; y el <c>.snupkg</c> de
    /// <c>artifacts/</c> trae los símbolos de los dos destinos.
    /// </summary>
    internal static class Paquete
    {
        public static void Verificar()
        {
            var carpeta = Metadato("CarpetaDelPaquete");
            var nuspec = XDocument.Load(Path.Combine(carpeta, "enrolamiento.nuspec"));
            var metadata = Hijo(nuspec.Root!, "metadata");

            Exigir(Texto(metadata, "id") == "Enrolamiento", "id");
            Exigir(Texto(metadata, "version") == Metadato("VersionDelPaquete"), "version");
            var licencia = Hijo(metadata, "license");
            Exigir((string?)licencia.Attribute("type") == "expression" && licencia.Value == "MIT", "license: se esperaba la expresión MIT");
            Exigir(Texto(metadata, "readme") == "README.md", "readme");
            Exigir(File.Exists(Path.Combine(carpeta, "README.md")), "el paquete no trae README.md");
            // NuGet escribe la URL normalizada, con «/» al final.
            Exigir(Texto(metadata, "projectUrl") == "https://developers.enrolamiento.cl/", "projectUrl");
            Exigir(Texto(metadata, "description").Length > 0, "description");
            Exigir(Texto(metadata, "tags").Split(' ').Contains("sii"), "tags");

            var repositorio = Hijo(metadata, "repository");
            Exigir((string?)repositorio.Attribute("type") == "git", "repository type");
            Exigir((string?)repositorio.Attribute("url") == "https://github.com/enrolamiento/enrolamiento-dotnet", "repository url");
            Exigir(Regex.IsMatch((string?)repositorio.Attribute("commit") ?? "", "^[0-9a-f]{40}$"), "repository commit (SourceLink)");

            var grupos = Hijo(metadata, "dependencies").Elements().Where(e => e.Name.LocalName == "group")
                .ToDictionary(g => (string)g.Attribute("targetFramework")!, g => g.Elements().Select(d => (string)d.Attribute("id")! + " " + (string)d.Attribute("version")!).ToList());
            Exigir(grupos.Count == 2, "dependencies: se esperaban dos grupos y hay " + grupos.Count);
            Exigir(grupos.TryGetValue("net8.0", out var net8) && net8.Count == 0, "dependencies: net8.0 sin dependencias");
            Exigir(grupos.TryGetValue(".NETStandard2.0", out var ns20) && ns20.SequenceEqual(new[] { "System.Text.Json " + Metadato("SystemTextJsonVersion") }),
                "dependencies: netstandard2.0 solo con System.Text.Json " + Metadato("SystemTextJsonVersion"));
            foreach (var destino in new[] { "net8.0", "netstandard2.0" })
            {
                Exigir(File.Exists(Path.Combine(carpeta, "lib", destino, "Enrolamiento.dll")), "lib/" + destino + "/Enrolamiento.dll");
                Documentacion(Path.Combine(carpeta, "lib", destino, "Enrolamiento.xml"), destino);
            }

            var simbolos = Path.Combine(Metadato("CarpetaDeArtifacts"), "Enrolamiento." + Metadato("VersionDelPaquete") + ".snupkg");
            Exigir(File.Exists(simbolos), "falta " + simbolos);
            using (var zip = ZipFile.OpenRead(simbolos))
            {
                var entradas = new HashSet<string>(zip.Entries.Select(e => e.FullName));
                foreach (var destino in new[] { "net8.0", "netstandard2.0" })
                {
                    Exigir(entradas.Contains("lib/" + destino + "/Enrolamiento.pdb"), "el .snupkg no trae lib/" + destino + "/Enrolamiento.pdb");
                }
            }

            Console.WriteLine("Paquete: README, MIT, repositorio " + (string?)repositorio.Attribute("commit") + ", " +
                string.Join("; ", grupos.Select(g => g.Key + ": " + (g.Value.Count == 0 ? "sin dependencias" : string.Join(", ", g.Value)))) +
                ", documentación XML y símbolos de los dos destinos");
        }

        /// <summary>
        /// El <c>Enrolamiento.xml</c> de un destino, el que lee IntelliSense: existe y documenta el cliente, un método
        /// <c>…Async</c> generado y una propiedad de un modelo.
        /// </summary>
        private static void Documentacion(string ruta, string destino)
        {
            Exigir(File.Exists(ruta), "lib/" + destino + "/Enrolamiento.xml (documentación para IntelliSense)");
            var miembros = XDocument.Load(ruta).Root!.Elements().Where(e => e.Name.LocalName == "members").Elements()
                .ToDictionary(m => (string)m.Attribute("name")!, m => m.Elements().FirstOrDefault(e => e.Name.LocalName == "summary")?.Value.Trim() ?? "");
            foreach (var id in new[]
                     {
                         "T:Enrolamiento.ClienteEnrolamiento",
                         "M:Enrolamiento.GrupoCaf.DescargarAsync(Enrolamiento.CafDescargarParametros,Enrolamiento.OpcionesLlamada,System.Threading.CancellationToken)",
                         "P:Enrolamiento.Certificacion.Estado",
                     })
            {
                Exigir(miembros.TryGetValue(id, out var resumen) && resumen.Length > 0, "lib/" + destino + "/Enrolamiento.xml no documenta " + id);
            }
        }

        private static string Metadato(string clave) =>
            typeof(Paquete).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == clave).Value!;

        private static XElement Hijo(XElement padre, string nombre) =>
            padre.Elements().FirstOrDefault(e => e.Name.LocalName == nombre)
            ?? throw new InvalidOperationException("El .nuspec no tiene <" + nombre + ">.");

        private static string Texto(XElement padre, string nombre) => Hijo(padre, nombre).Value.Trim();

        private static void Exigir(bool condicion, string que)
        {
            if (!condicion) throw new InvalidOperationException("Paquete: " + que + ".");
        }
    }
}
