#if NET
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Xunit;

namespace Enrolamiento.Tests
{
    /// <summary>
    /// El job <c>release</c> de <c>.github/workflows/release.yml</c>, que corre con la clave de la App y la publicación
    /// de confianza, no baja el repositorio ni corre su código. Su paso «The version on nuget.org, if any, is this
    /// commit» decide si se sube el paquete: estas pruebas leen ese paso del archivo y lo corren con bash, con un
    /// <c>curl</c> falso en lugar de nuget.org y un paquete armado aquí. Solo en Linux y macOS (en Windows,
    /// <c>bash</c> puede ser el de WSL); la integración continua las corre en Ubuntu, que trae <c>unzip</c>.
    /// </summary>
    public sealed class VersionEnNugetTests : IDisposable
    {
        private const string Paso = "The version on nuget.org, if any, is this commit";
        private const string Version = "7.3.0";
        private const string Probado = "be1e599d8649c93bbc3f014d26542e9cd6851338";
        private const string Otro = "3c18b540fb915a9342a42249d3b25ecdcaf436e1";

        private readonly string carpeta = Path.Combine(Path.GetTempPath(), "version-en-nuget-" + Guid.NewGuid().ToString("N"));

        public VersionEnNugetTests()
        {
            Directory.CreateDirectory(Path.Combine(carpeta, "bin"));
            Directory.CreateDirectory(Path.Combine(carpeta, "artifacts"));
            Directory.CreateDirectory(Path.Combine(carpeta, "tmp"));
            // Lo que responde nuget.org: el estado HTTP en --write-out y el .nuspec en --output. Anota los argumentos.
            File.WriteAllText(Path.Combine(carpeta, "bin", "curl"), string.Join("\n", new[]
            {
                "#!/usr/bin/env bash",
                "printf '%s\\n' \"$@\" > \"$FALSO/curl-argumentos\"",
                "salida=''",
                "while [ $# -gt 0 ]; do case \"$1\" in --output) salida=\"$2\"; shift 2 ;; *) shift ;; esac; done",
                "if [ -n \"${FALSO_NUSPEC+x}\" ] && [ -n \"$FALSO_NUSPEC\" ]; then printf '%s' \"$FALSO_NUSPEC\" > \"$salida\"; fi",
                "printf '%s' \"$FALSO_ESTADO\"",
                "exit \"${FALSO_SALIDA:-0}\"",
                "",
            }));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(Path.Combine(carpeta, "bin", "curl"),
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            File.WriteAllText(Path.Combine(carpeta, "artifacts", "Enrolamiento." + Version + ".snupkg"), "símbolos");
        }

        public void Dispose() => Directory.Delete(carpeta, recursive: true);

        [Fact]
        public void SinLaVersionEnNugetSeSube()
        {
            if (!HayBash()) return;
            Paquete(Probado);

            var corrida = Correr(estado: "404", nuspec: "<Error><Code>BlobNotFound</Code></Error>");

            Assert.Equal(0, corrida.Codigo);
            Assert.Equal("subir=true\n", corrida.Salidas);
            Assert.Contains("https://api.nuget.org/v3-flatcontainer/enrolamiento/7.3.0/enrolamiento.nuspec",
                File.ReadAllLines(Path.Combine(carpeta, "curl-argumentos")));
        }

        [Fact]
        public void ConLaVersionDelMismoCommitSigueSinSubirla()
        {
            if (!HayBash()) return;
            Paquete(Probado);

            var corrida = Correr(estado: "200", nuspec: Nuspec(Probado));

            Assert.Equal(0, corrida.Codigo);
            Assert.Equal("subir=false\n", corrida.Salidas);
            Assert.Contains("::notice::nuget.org ya tiene 7.3.0 de " + Probado, corrida.Salida);
        }

        [Fact]
        public void ConLaVersionDeOtroCommitFalla()
        {
            if (!HayBash()) return;
            Paquete(Probado);

            var corrida = Correr(estado: "200", nuspec: Nuspec(Otro));

            Assert.Equal(1, corrida.Codigo);
            Assert.Equal("", corrida.Salidas);
            Assert.Contains("::error::nuget.org ya tiene 7.3.0, del commit «" + Otro + "» y no de " + Probado, corrida.Salida);
        }

        [Theory]
        [InlineData("<package><metadata><id>Enrolamiento</id></metadata></package>")]
        [InlineData("<package><metadata><repository type=\"git\" url=\"https://github.com/x/y\" /></metadata></package>")]
        [InlineData("<package><metadata><repository commit=\"be1e599\" /></metadata></package>")]
        [InlineData("")]
        public void ConLaVersionSinCommitFalla(string nuspec)
        {
            if (!HayBash()) return;
            Paquete(Probado);

            var corrida = Correr(estado: "200", nuspec: nuspec);

            Assert.Equal(1, corrida.Codigo);
            Assert.Equal("", corrida.Salidas);
            Assert.Contains("::error::nuget.org ya tiene 7.3.0, del commit «» y no de " + Probado, corrida.Salida);
        }

        [Theory]
        [InlineData("000", 7)]
        [InlineData("000", 28)]
        [InlineData("503", 0)]
        [InlineData("500", 0)]
        [InlineData("403", 0)]
        [InlineData("", 6)]
        public void ConNugetCaidoFalla(string estado, int salida)
        {
            if (!HayBash()) return;
            Paquete(Probado);

            var corrida = Correr(estado: estado, nuspec: null, salidaDeCurl: salida);

            Assert.Equal(1, corrida.Codigo);
            Assert.Equal("", corrida.Salidas);
            Assert.Contains("::error::No se pudo consultar https://api.nuget.org/v3-flatcontainer/enrolamiento/7.3.0/" +
                "enrolamiento.nuspec (HTTP " + estado + ")", corrida.Salida);
        }

        [Fact]
        public void UnPaqueteDelArtifactDeOtroCommitFallaSinConsultarNuget()
        {
            if (!HayBash()) return;
            Paquete(Otro);

            var corrida = Correr(estado: "404", nuspec: null);

            Assert.Equal(1, corrida.Codigo);
            Assert.Equal("", corrida.Salidas);
            Assert.Contains("::error::El paquete del artifact declara el commit «" + Otro + "», no el probado", corrida.Salida);
            Assert.False(File.Exists(Path.Combine(carpeta, "curl-argumentos")));
        }

        [Fact]
        public void SinElPaqueteDeLaVersionFallaSinConsultarNuget()
        {
            if (!HayBash()) return;
            Paquete(Probado, version: "7.2.0");

            var corrida = Correr(estado: "404", nuspec: null);

            Assert.Equal(1, corrida.Codigo);
            Assert.Contains("::error::El artifact paquete no trae Enrolamiento.7.3.0.nupkg y .snupkg.", corrida.Salida);
            Assert.False(File.Exists(Path.Combine(carpeta, "curl-argumentos")));
        }

        [Fact]
        public void SinLosSimbolosFallaSinConsultarNuget()
        {
            if (!HayBash()) return;
            Paquete(Probado);
            File.Delete(Path.Combine(carpeta, "artifacts", "Enrolamiento." + Version + ".snupkg"));

            var corrida = Correr(estado: "404", nuspec: null);

            Assert.Equal(1, corrida.Codigo);
            Assert.Contains("no trae Enrolamiento.7.3.0.nupkg y .snupkg", corrida.Salida);
        }

        /// <summary>
        /// El job que ve los secretos no baja el repositorio ni corre su código, y hace lo irreversible en el orden del
        /// diseño: el token de la App antes de publicar, publicar antes de etiquetar, etiquetar antes del borrador.
        /// </summary>
        [Fact]
        public void ElJobReleaseNoCorreCodigoDelRepositorioYVaEnOrden()
        {
            var job = Job(Flujo(), "release");

            foreach (var prohibido in new[] { "actions/checkout", "dotnet run", "dotnet build", "dotnet test", "tools/", "./", "bash " })
            {
                Assert.DoesNotContain(prohibido, job);
            }
            Assert.Contains("    environment: release\n", job);
            var orden = new[]
            {
                "- name: Installation token of the tagging App",
                "- name: The token reaches only this repository",
                "- name: " + Paso,
                "- name: NuGet login (OIDC, short-lived API key)",
                "- name: Push to nuget.org",
                "- name: Create the annotated tag",
                "- name: Create the draft release",
            }.Select(paso => job.IndexOf(paso, StringComparison.Ordinal)).ToList();
            Assert.DoesNotContain(-1, orden);
            Assert.Equal(orden.OrderBy(i => i), orden);
        }

        private (int Codigo, string Salida, string Salidas) Correr(string estado, string? nuspec, int salidaDeCurl = 0)
        {
            Assert.True((Environment.GetEnvironmentVariable("PATH") ?? "").Split(':')
                    .Any(ruta => ruta.Length > 0 && File.Exists(Path.Combine(ruta, "unzip"))),
                "Estas pruebas necesitan unzip, como el runner de GitHub: instálelo (apt install unzip).");
            var script = Path.Combine(carpeta, "paso.sh");
            File.WriteAllText(script, ScriptDelPaso(Flujo(), Paso));
            var salidas = Path.Combine(carpeta, "github-output");
            File.WriteAllText(salidas, "");
            var inicio = new ProcessStartInfo("bash")
            {
                WorkingDirectory = carpeta,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            // Como corre GitHub un `run` sin `shell`: bash -e.
            inicio.ArgumentList.Add("-e");
            inicio.ArgumentList.Add(script);
            inicio.Environment["PATH"] = Path.Combine(carpeta, "bin") + ":" + Environment.GetEnvironmentVariable("PATH");
            inicio.Environment["VERSION"] = Version;
            inicio.Environment["SHA"] = Probado;
            inicio.Environment["GITHUB_OUTPUT"] = salidas;
            inicio.Environment["RUNNER_TEMP"] = Path.Combine(carpeta, "tmp");
            inicio.Environment["FALSO"] = carpeta;
            inicio.Environment["FALSO_ESTADO"] = estado;
            inicio.Environment["FALSO_SALIDA"] = salidaDeCurl.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (nuspec != null) inicio.Environment["FALSO_NUSPEC"] = nuspec;
            using var proceso = Process.Start(inicio)!;
            var error = proceso.StandardError.ReadToEndAsync();
            var salida = proceso.StandardOutput.ReadToEnd();
            proceso.WaitForExit();
            return (proceso.ExitCode, salida + error.Result, File.ReadAllText(salidas));
        }

        private void Paquete(string commit, string version = Version)
        {
            using var zip = ZipFile.Open(Path.Combine(carpeta, "artifacts", "Enrolamiento." + version + ".nupkg"), ZipArchiveMode.Create);
            using (var escritor = new StreamWriter(zip.CreateEntry("Enrolamiento.nuspec").Open(), new UTF8Encoding(false)))
            {
                escritor.Write(Nuspec(commit));
            }
            using (var escritor = new StreamWriter(zip.CreateEntry("lib/net8.0/Enrolamiento.dll").Open()))
            {
                escritor.Write("no es un ensamblado");
            }
        }

        /// <summary>Como lo escribe <c>dotnet pack</c>: el elemento en una línea, con el commit de SourceLink.</summary>
        private static string Nuspec(string commit) =>
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
            "<package xmlns=\"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd\">\n" +
            "  <metadata>\n" +
            "    <id>Enrolamiento</id>\n" +
            "    <version>" + Version + "</version>\n" +
            "    <projectUrl>https://developers.enrolamiento.cl/</projectUrl>\n" +
            "    <repository type=\"git\" url=\"https://github.com/enrolamiento/enrolamiento-dotnet\" commit=\"" + commit + "\" />\n" +
            "  </metadata>\n" +
            "</package>";

        private static bool HayBash() => !OperatingSystem.IsWindows();

        private static string Flujo()
        {
            var raiz = Path.GetDirectoryName(Path.GetDirectoryName(GeneratorTests.RutaDelContrato()))!;
            return File.ReadAllText(Path.Combine(raiz, ".github", "workflows", "release.yml")).Replace("\r\n", "\n");
        }

        /// <summary>Las líneas de un job, desde <c>  nombre:</c> hasta el job siguiente o el final del archivo.</summary>
        internal static string Job(string flujo, string nombre)
        {
            var lineas = flujo.Split('\n');
            var inicio = Array.IndexOf(lineas, "  " + nombre + ":");
            Assert.True(inicio >= 0, "release.yml no tiene el job " + nombre);
            var fin = inicio + 1;
            while (fin < lineas.Length && !(lineas[fin].StartsWith("  ", StringComparison.Ordinal)
                && lineas[fin].Length > 2 && lineas[fin][2] != ' ' && lineas[fin][2] != '#'))
            {
                fin++;
            }
            return string.Join("\n", lineas.Skip(inicio).Take(fin - inicio)) + "\n";
        }

        /// <summary>El bloque <c>run: |</c> del paso con ese nombre, sin la sangría: lo que GitHub le pasa a bash.</summary>
        internal static string ScriptDelPaso(string flujo, string nombre)
        {
            var lineas = flujo.Split('\n');
            var paso = Array.FindIndex(lineas, l => l.Trim() == "- name: " + nombre);
            Assert.True(paso >= 0, "release.yml no tiene el paso «" + nombre + "»");
            var sangriaDelPaso = lineas[paso].IndexOf('-');
            var run = paso + 1;
            while (lineas[run].Trim() != "run: |")
            {
                Assert.True(Sangria(lineas[run]) > sangriaDelPaso, "el paso «" + nombre + "» no tiene un run: |");
                run++;
            }
            var sangriaDeRun = Sangria(lineas[run]);
            var cuerpo = new List<string>();
            for (var i = run + 1; i < lineas.Length && (lineas[i].Trim().Length == 0 || Sangria(lineas[i]) > sangriaDeRun); i++)
            {
                cuerpo.Add(lineas[i]);
            }
            var sangria = cuerpo.Where(l => l.Trim().Length > 0).Min(Sangria);
            return string.Join("\n", cuerpo.Select(l => l.Length >= sangria ? l.Substring(sangria) : "")).TrimEnd() + "\n";
        }

        private static int Sangria(string linea) => linea.Length - linea.TrimStart(' ').Length;
    }
}
#endif
