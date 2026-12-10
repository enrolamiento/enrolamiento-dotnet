using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Enrolamiento.Generator
{
    /// <summary>
    /// Escribe los archivos de <c>src/Enrolamiento/Generated/</c>. La salida es determinista: el mismo contrato da los
    /// mismos bytes, con fin de línea <c>\n</c>.
    /// </summary>
    internal static class EscritorCSharp
    {
        internal const string Comando = "dotnet run --project tools/Generator -- generate";

        /// <summary>La referencia de la API en el sitio para desarrolladores: el <c>@see</c> de cada método en Node.</summary>
        private const string Referencia = "https://developers.enrolamiento.cl/docs/referencia/";

        /// <summary>Contra qué se resuelve un enlace relativo del contrato: la URL donde se publica.</summary>
        private static readonly System.Uri UrlDelContrato = new System.Uri("https://developers.enrolamiento.cl/openapi.json");

        private static readonly Regex Enlace = new Regex(@"\[([^\]]+)\]\(([^)\s]+)\)");
        private static readonly Regex Parrafo = new Regex(@"\n[ \t]*\n");
        private static readonly Regex ItemDeLista = new Regex(@"^[ \t]*[-*] +");

        /// <summary>
        /// El contenido de cada archivo generado, por nombre. <paramref name="enviadas"/> son las líneas de
        /// <c>src/Enrolamiento/PublicAPI.Shipped.txt</c>: lo ya publicado no se repite en el
        /// <c>PublicAPI.Unshipped.txt</c> generado.
        /// </summary>
        internal static IReadOnlyDictionary<string, string> Escribir(ContratoLeido contrato, IReadOnlyCollection<string> enviadas) =>
            new SortedDictionary<string, string>(System.StringComparer.Ordinal)
            {
                ["Catalogo.g.cs"] = Catalogo(contrato),
                ["Contrato.g.cs"] = Contrato(contrato),
                ["Enums.g.cs"] = Enums(contrato),
                ["Grupos.g.cs"] = Grupos(contrato),
                ["Modelos.g.cs"] = Modelos(contrato),
                ["Parametros.g.cs"] = Parametros(contrato),
                ["PublicAPI.Unshipped.txt"] = ApiPublica(contrato, enviadas),
            };

        /// <summary>
        /// Lo público de los archivos generados, con el formato de <c>Microsoft.CodeAnalysis.PublicApiAnalyzers</c>, que
        /// lo junta con <c>src/Enrolamiento/PublicAPI.Unshipped.txt</c>. Ordenado, sin lo que ya está en Shipped.
        /// </summary>
        private static string ApiPublica(ContratoLeido contrato, IReadOnlyCollection<string> enviadas)
        {
            var lineas = new List<string>
            {
                "static readonly Enrolamiento.ClienteEnrolamiento.VERSION_DEL_CONTRATO -> string!",
            };
            foreach (var e in contrato.Esquemas.Enums)
            {
                lineas.Add("Enrolamiento." + e.Nombre);
                lineas.AddRange(e.Miembros.Select(m =>
                    $"Enrolamiento.{e.Nombre}.{m.Nombre} = {m.Valor.ToString(CultureInfo.InvariantCulture)} -> Enrolamiento.{e.Nombre}"));
            }
            foreach (var modelo in contrato.Esquemas.Modelos)
            {
                var clase = "Enrolamiento." + modelo.Nombre;
                lineas.Add(clase);
                lineas.Add($"{clase}.{modelo.Nombre}() -> void");
                foreach (var propiedad in modelo.Propiedades)
                {
                    lineas.Add($"{clase}.{propiedad.NombreJson}.get -> {propiedad.TipoApi}");
                    lineas.Add($"{clase}.{propiedad.NombreJson}.set -> void");
                }
            }
            foreach (var op in contrato.Operaciones)
            {
                var clase = "Enrolamiento." + LectorDeContrato.ClaseDeParametros(op);
                lineas.Add(clase);
                lineas.Add($"{clase}.{LectorDeContrato.ClaseDeParametros(op)}() -> void");
                foreach (var propiedad in op.Propiedades)
                {
                    lineas.Add($"{clase}.{propiedad.Nombre}.get -> {propiedad.TipoApi}");
                    lineas.Add($"{clase}.{propiedad.Nombre}.set -> void");
                }
            }
            foreach (var grupo in ArbolDeGrupos(contrato))
            {
                var clase = "Enrolamiento." + LectorDeContrato.ClaseDeGrupo(grupo.Camino);
                lineas.Add(clase);
                var duenno = grupo.Camino.Count == 1 ? "Enrolamiento.ClienteEnrolamiento" : "Enrolamiento." + LectorDeContrato.ClaseDeGrupo(grupo.Camino.Take(grupo.Camino.Count - 1));
                lineas.Add($"{duenno}.{LectorDeContrato.Pascal(grupo.Camino[grupo.Camino.Count - 1])}.get -> {clase}!");
                foreach (var op in grupo.Operaciones)
                {
                    var parametros = "Enrolamiento." + LectorDeContrato.ClaseDeParametros(op) + (op.Requeridos.Count > 0 ? "! parametros" : "? parametros = null");
                    lineas.Add($"{clase}.{LectorDeContrato.Pascal(op.Nombre)}Async({parametros}, Enrolamiento.OpcionesLlamada? opciones = null, " +
                               "System.Threading.CancellationToken cancellationToken = default(System.Threading.CancellationToken)) -> " +
                               $"System.Threading.Tasks.Task<{op.TipoRespuestaApi}>!");
                }
            }
            var texto = new StringBuilder("#nullable enable\n");
            foreach (var linea in lineas.Where(l => !enviadas.Contains(l)).OrderBy(l => l, System.StringComparer.Ordinal)) texto.Append(linea).Append('\n');
            return texto.ToString();
        }

        private static string Encabezado(ContratoLeido contrato) =>
            "// <auto-generated>\n" +
            $"// Generado por tools/Generator desde contract/openapi.json (contrato {contrato.Version}).\n" +
            $"// No editar a mano: para regenerar, correr `{Comando}`.\n" +
            "// </auto-generated>\n" +
            "#nullable enable\n";

        private static string Contrato(ContratoLeido contrato)
        {
            var texto = new StringBuilder(Encabezado(contrato));
            texto.Append('\n');
            texto.Append("namespace Enrolamiento\n{\n");
            texto.Append("    public sealed partial class ClienteEnrolamiento\n    {\n");
            // No es const: un const se copia en el ensamblado de quien lo usa y mostraría la versión contra la que compiló.
            texto.Append("        /// <summary>\n");
            texto.Append("        /// <c>info.version</c> del contrato del que se generó este SDK, el del ensamblado que corre: no es <c>const</c>,\n");
            texto.Append("        /// así que una librería compilada contra otra versión del paquete informa la que está cargada.\n");
            texto.Append("        /// </summary>\n");
            texto.Append($"        public static readonly string VERSION_DEL_CONTRATO = {Cadena(contrato.Version)};\n");
            texto.Append("    }\n}\n");
            return texto.ToString();
        }

        private static string Catalogo(ContratoLeido contrato)
        {
            var texto = new StringBuilder(Encabezado(contrato));
            texto.Append('\n');
            texto.Append("using System;\nusing System.Collections.Generic;\n\n");
            texto.Append("namespace Enrolamiento\n{\n");
            texto.Append("    /// <summary>\n");
            texto.Append("    /// Las operaciones del contrato, por <c>operationId</c>. Los alias (<c>x-alias-de</c>) no están.\n");
            texto.Append("    /// </summary>\n");
            texto.Append("    internal static class Catalogo\n    {\n");
            texto.Append("        private static readonly IReadOnlyDictionary<string, string> Vacio = new Dictionary<string, string>(StringComparer.Ordinal);\n\n");
            texto.Append($"        /// <summary>Las {contrato.Operaciones.Count.ToString(CultureInfo.InvariantCulture)} operaciones del contrato {contrato.Version}.</summary>\n");
            texto.Append("        internal static readonly IReadOnlyDictionary<string, Operacion> Operaciones = new Dictionary<string, Operacion>(StringComparer.Ordinal)\n");
            texto.Append("        {\n");
            foreach (var op in contrato.Operaciones)
            {
                const string s = "                ";
                texto.Append($"            [{Cadena(op.Id)}] = new Operacion(\n");
                texto.Append($"{s}Id: {Cadena(op.Id)},\n");
                texto.Append($"{s}MetodoHttp: {Cadena(op.MetodoHttp)},\n");
                texto.Append($"{s}Ruta: {Cadena(op.Ruta)},\n");
                texto.Append($"{s}ParametrosRuta: {Lista(op.ParametrosRuta)},\n");
                texto.Append($"{s}ParametrosQuery: {Lista(op.ParametrosQuery)},\n");
                texto.Append($"{s}Cabeceras: {Mapa(op.Cabeceras)},\n");
                texto.Append($"{s}CamposCuerpo: {Lista(op.CamposCuerpo)},\n");
                texto.Append($"{s}Requeridos: {Lista(op.Requeridos)},\n");
                texto.Append($"{s}Ambiente: UbicacionAmbiente.{op.Ambiente},\n");
                texto.Append($"{s}Idempotente: {(op.Idempotente ? "true" : "false")},\n");
                texto.Append($"{s}Automatico: {Lista(op.Automatico)},\n");
                texto.Append($"{s}Manual: {Lista(op.Manual)},\n");
                texto.Append($"{s}Nunca: {Lista(op.Nunca)},\n");
                texto.Append($"{s}Grupo: {Lista(op.Grupo)},\n");
                texto.Append($"{s}Nombre: {Cadena(op.Nombre)},\n");
                texto.Append($"{s}QueryFija: {Mapa(op.QueryFija)}),\n");
            }
            texto.Append("        };\n    }\n}\n");
            return texto.ToString();
        }

        private static string Enums(ContratoLeido contrato)
        {
            var texto = new StringBuilder(Encabezado(contrato));
            texto.Append('\n');
            texto.Append("namespace Enrolamiento\n{\n");
            var primero = true;
            foreach (var e in contrato.Esquemas.Enums)
            {
                if (!primero) texto.Append('\n');
                primero = false;
                Documentar(texto, "    ", e.Descripcion ?? $"El enum `{e.Nombre}` del contrato.", null);
                texto.Append($"    public enum {e.Nombre}{(e.TipoBase == "int" ? "" : " : " + e.TipoBase)}\n    {{\n");
                for (var i = 0; i < e.Miembros.Count; i++)
                {
                    var miembro = e.Miembros[i];
                    if (i > 0) texto.Append('\n');
                    Documentar(texto, "        ", miembro.Descripcion ?? $"El valor {miembro.Valor.ToString(CultureInfo.InvariantCulture)} de `{e.Nombre}`; el contrato no lo describe.", null);
                    texto.Append($"        {miembro.Nombre} = {miembro.Valor.ToString(CultureInfo.InvariantCulture)},\n");
                }
                texto.Append("    }\n");
            }
            texto.Append("}\n");
            return texto.ToString();
        }

        private static string Modelos(ContratoLeido contrato)
        {
            var texto = new StringBuilder(Encabezado(contrato));
            texto.Append('\n');
            texto.Append("using System.Collections.Generic;\n\n");
            texto.Append("namespace Enrolamiento\n{\n");
            var primero = true;
            foreach (var modelo in contrato.Esquemas.Modelos)
            {
                if (!primero) texto.Append('\n');
                primero = false;
                Documentar(texto, "    ", modelo.Descripcion ?? $"El esquema `{modelo.Nombre}` del contrato.", null);
                texto.Append($"    public sealed class {modelo.Nombre}\n    {{\n");
                for (var i = 0; i < modelo.Propiedades.Count; i++)
                {
                    var propiedad = modelo.Propiedades[i];
                    if (i > 0) texto.Append('\n');
                    Documentar(texto, "        ", propiedad.Descripcion ?? $"El campo `{propiedad.NombreJson}` del JSON; el contrato no lo describe.", propiedad.Observacion);
                    texto.Append($"        public {propiedad.Tipo} {propiedad.Identificador} {{ get; set; }}{(propiedad.NoNula ? " = null!;" : "")}\n");
                }
                texto.Append("    }\n");
            }
            texto.Append("}\n");
            return texto.ToString();
        }

        /// <summary>Un grupo del cliente: su camino (<c>["certificaciones", "v1"]</c>), sus subgrupos y sus operaciones.</summary>
        private sealed record Grupo(IReadOnlyList<string> Camino, IReadOnlyList<string> Subgrupos, IReadOnlyList<OperacionLeida> Operaciones);

        /// <summary>Todos los grupos, también los que solo tienen subgrupos (<c>certificaciones</c>), ordenados por camino.</summary>
        private static List<Grupo> ArbolDeGrupos(ContratoLeido contrato)
        {
            var caminos = new SortedSet<string>(System.StringComparer.Ordinal);
            foreach (var op in contrato.Operaciones)
            {
                for (var i = 1; i <= op.Grupo.Count; i++) caminos.Add(string.Join(".", op.Grupo.Take(i)));
            }
            return caminos.Select(camino =>
            {
                var partes = camino.Split('.');
                var subgrupos = caminos.Where(c => c.StartsWith(camino + ".", System.StringComparison.Ordinal) && c.Split('.').Length == partes.Length + 1)
                    .Select(c => c.Split('.').Last()).ToList();
                var operaciones = contrato.Operaciones.Where(o => string.Join(".", o.Grupo) == camino)
                    .OrderBy(o => o.Nombre, System.StringComparer.Ordinal).ToList();
                return new Grupo(partes, subgrupos, operaciones);
            }).ToList();
        }

        private static string Parametros(ContratoLeido contrato)
        {
            var texto = new StringBuilder(Encabezado(contrato));
            texto.Append('\n');
            texto.Append("using System.Collections.Generic;\n\n");
            texto.Append("namespace Enrolamiento\n{\n");
            var primero = true;
            foreach (var op in contrato.Operaciones.OrderBy(LectorDeContrato.ClaseDeParametros, System.StringComparer.Ordinal))
            {
                if (!primero) texto.Append('\n');
                primero = false;
                var clase = LectorDeContrato.ClaseDeParametros(op);
                var metodo = "cliente." + string.Concat(op.Grupo.Select(g => LectorDeContrato.Pascal(g) + ".")) + LectorDeContrato.Pascal(op.Nombre) + "Async";
                texto.Append("    /// <summary>\n");
                texto.Append($"    /// Los parámetros de <c>{metodo}</c> (operación <c>{op.Id}</c>).\n");
                texto.Append("    /// Ruta, query, cabeceras y cuerpo van juntos, con los nombres del contrato. Lo que queda en\n");
                texto.Append("    /// <see langword=\"null\"/> no se envía; si falta un requerido, la llamada lanza\n");
                texto.Append("    /// <see cref=\"ErrorDeConfiguracion\"/> sin enviar nada.\n");
                texto.Append("    /// </summary>\n");
                texto.Append($"    public sealed class {clase}\n    {{\n");
                for (var i = 0; i < op.Propiedades.Count; i++)
                {
                    var propiedad = op.Propiedades[i];
                    if (i > 0) texto.Append('\n');
                    Documentar(texto, "        ", propiedad.Descripcion ?? $"El parámetro `{propiedad.Clave}`; el contrato no lo describe.", Lugar(op, propiedad));
                    texto.Append($"        public {propiedad.Tipo} {propiedad.Identificador} {{ get; set; }}\n");
                }
                texto.Append("    }\n");
            }
            texto.Append("}\n");
            return texto.ToString();
        }

        /// <summary>El comentario de dónde va una propiedad de parámetros y si es requerida (en XML).</summary>
        private static string Lugar(OperacionLeida op, PropiedadDeParametros propiedad)
        {
            var lugar = propiedad.Lugar switch
            {
                LugarDelParametro.Ruta => "Va en la ruta.",
                LugarDelParametro.Query => "Va en la query.",
                LugarDelParametro.Cabecera => $"Va en la cabecera <c>{Xml(propiedad.Cabecera!)}</c>.",
                _ => "Va en el cuerpo JSON.",
            };
            // De `ambiente` ya dice el resumen que es requerido, aquí o en el cliente.
            if (propiedad.Clave == "ambiente" && propiedad.Lugar != LugarDelParametro.Cuerpo) return lugar;
            return op.Requeridos.Contains(propiedad.Clave) ? lugar + " Requerido." : lugar;
        }

        private static string Grupos(ContratoLeido contrato)
        {
            var arbol = ArbolDeGrupos(contrato);
            var texto = new StringBuilder(Encabezado(contrato));
            texto.Append('\n');
            texto.Append("using System;\nusing System.Collections.Generic;\nusing System.Threading;\nusing System.Threading.Tasks;\n\n");
            texto.Append("namespace Enrolamiento\n{\n");
            texto.Append("    public sealed partial class ClienteEnrolamiento\n    {\n");
            var raices = arbol.Where(g => g.Camino.Count == 1).ToList();
            foreach (var grupo in raices)
            {
                var clase = LectorDeContrato.ClaseDeGrupo(grupo.Camino);
                texto.Append($"        /// <summary>Las operaciones del grupo <c>{grupo.Camino[0]}</c> del contrato.</summary>\n");
                texto.Append($"        public {clase} {LectorDeContrato.Pascal(grupo.Camino[0])} {{ get; private set; }} = null!;\n\n");
            }
            texto.Append("        /// <summary>Crea los grupos del cliente; lo llama el constructor.</summary>\n");
            texto.Append("        private void CrearGrupos()\n        {\n");
            foreach (var grupo in raices)
            {
                texto.Append($"            {LectorDeContrato.Pascal(grupo.Camino[0])} = new {LectorDeContrato.ClaseDeGrupo(grupo.Camino)}(this);\n");
            }
            texto.Append("        }\n    }\n");
            foreach (var grupo in arbol)
            {
                var clase = LectorDeContrato.ClaseDeGrupo(grupo.Camino);
                var camino = string.Join(".", grupo.Camino);
                var acceso = "cliente." + string.Join(".", grupo.Camino.Select(LectorDeContrato.Pascal));
                texto.Append('\n');
                texto.Append($"    /// <summary>Las operaciones del grupo <c>{camino}</c> del contrato (<c>x-sdk-group</c>): <c>{acceso}</c>.</summary>\n");
                texto.Append($"    public sealed class {clase}\n    {{\n");
                if (grupo.Operaciones.Count > 0) texto.Append("        private readonly ClienteEnrolamiento _cliente;\n\n");
                texto.Append($"        internal {clase}(ClienteEnrolamiento cliente)\n        {{\n");
                if (grupo.Operaciones.Count > 0) texto.Append("            _cliente = cliente;\n");
                foreach (var sub in grupo.Subgrupos)
                {
                    texto.Append($"            {LectorDeContrato.Pascal(sub)} = new {LectorDeContrato.ClaseDeGrupo(grupo.Camino.Concat(new[] { sub }))}(cliente);\n");
                }
                texto.Append("        }\n");
                foreach (var sub in grupo.Subgrupos)
                {
                    texto.Append('\n');
                    texto.Append($"        /// <summary>Las operaciones del grupo <c>{camino}.{sub}</c> del contrato.</summary>\n");
                    texto.Append($"        public {LectorDeContrato.ClaseDeGrupo(grupo.Camino.Concat(new[] { sub }))} {LectorDeContrato.Pascal(sub)} {{ get; }}\n");
                }
                foreach (var op in grupo.Operaciones) Metodo(texto, op);
                texto.Append("    }\n");
            }
            texto.Append("}\n");
            return texto.ToString();
        }

        /// <summary>
        /// Un método <c>…Async</c>: pasa al diccionario del núcleo cada propiedad con valor, con la clave del contrato,
        /// y llama <c>EnviarTipadoAsync</c>, que valida igual que la entrada por diccionario. Sin <c>await</c>.
        /// </summary>
        private static void Metodo(StringBuilder texto, OperacionLeida op)
        {
            const string s = "        ";
            var clase = LectorDeContrato.ClaseDeParametros(op);
            texto.Append('\n');
            Documentar(texto, s, op.Resumen ?? $"La operación `{op.Id}` del contrato.", null);
            texto.Append($"{s}/// <remarks>Operación <c>{op.Id}</c> del contrato: <c>{op.MetodoHttp} {Xml(op.Ruta)}</c>.</remarks>\n");
            texto.Append($"{s}/// <param name=\"parametros\">Ruta, query, cabeceras y cuerpo, con los nombres del contrato." +
                         (op.Requeridos.Count > 0 ? "" : " Opcionales.") + "</param>\n");
            texto.Append($"{s}/// <param name=\"opciones\">Opciones de esta llamada; ganan a las del cliente.</param>\n");
            texto.Append($"{s}/// <param name=\"cancellationToken\">Cancela el pedido y la espera entre intentos; lo cancelado no se reintenta.</param>\n");
            texto.Append($"{s}/// <returns>La respuesta 200 de la operación, o <see langword=\"null\"/> si la API respondió con éxito sin datos (un cuerpo vacío) o con el JSON <c>null</c>.</returns>\n");
            texto.Append($"{s}/// <exception cref=\"ErrorDeConfiguracion\">Un parámetro o una opción no es válido; no se envió nada.</exception>\n");
            texto.Append($"{s}/// <exception cref=\"ErrorDeConexion\">No llegó respuesta de la API, o el cliente ya estaba liberado (no se envió nada).</exception>\n");
            texto.Append($"{s}/// <exception cref=\"ErrorDeApi\">La API respondió con un error, o con un 2xx que no es el JSON de la operación.</exception>\n");
            texto.Append($"{s}/// <seealso href=\"{Referencia}\">Referencia de la API</seealso>\n");
            var parametros = op.Requeridos.Count > 0 ? $"{clase} parametros" : $"{clase}? parametros = null";
            texto.Append($"{s}public Task<{op.TipoRespuesta}> {LectorDeContrato.Pascal(op.Nombre)}Async(\n");
            texto.Append($"{s}    {parametros},\n{s}    OpcionesLlamada? opciones = null,\n{s}    CancellationToken cancellationToken = default)\n");
            texto.Append($"{s}{{\n");
            texto.Append($"{s}    var valores = new Dictionary<string, object?>(StringComparer.Ordinal);\n");
            if (op.Propiedades.Count > 0)
            {
                texto.Append($"{s}    if (parametros != null)\n{s}    {{\n");
                foreach (var propiedad in op.Propiedades)
                {
                    texto.Append($"{s}        ClienteEnrolamiento.Poner(valores, {Cadena(propiedad.Clave)}, parametros.{propiedad.Identificador});\n");
                }
                texto.Append($"{s}    }}\n");
            }
            texto.Append($"{s}    return _cliente.EnviarTipadoAsync<{op.TipoRespuesta}>({Cadena(op.Id)}, valores, opciones, cancellationToken);\n");
            texto.Append($"{s}}}\n");
        }

        /// <summary>
        /// Un comentario XML: <paramref name="resumen"/> (Markdown del contrato, pasado a XML con <see cref="Bloques"/>) en
        /// <c>summary</c> y <paramref name="observacion"/> (ya en XML) en <c>remarks</c>. Un resumen de un solo párrafo
        /// va en una línea; si tiene más, cada uno en su <c>para</c>.
        /// </summary>
        private static void Documentar(StringBuilder texto, string sangria, string resumen, string? observacion)
        {
            var bloques = Bloques(resumen);
            if (bloques.Count == 1 && !bloques[0].StartsWith("<list", System.StringComparison.Ordinal))
            {
                texto.Append($"{sangria}/// <summary>{bloques[0]}</summary>\n");
            }
            else
            {
                texto.Append($"{sangria}/// <summary>\n");
                foreach (var bloque in bloques)
                {
                    var lineas = bloque.StartsWith("<list", System.StringComparison.Ordinal) ? bloque.Split('\n') : new[] { "<para>" + bloque + "</para>" };
                    foreach (var linea in lineas) texto.Append($"{sangria}/// {linea}\n");
                }
                texto.Append($"{sangria}/// </summary>\n");
            }
            if (observacion != null) texto.Append($"{sangria}/// <remarks>{observacion}</remarks>\n");
        }

        /// <summary>
        /// El Markdown del contrato como bloques de XML de documentación, uno por párrafo (separados por una línea en
        /// blanco). Los saltos de línea dentro de un párrafo son de ajuste y quedan como un espacio. Las líneas que
        /// empiezan con <c>- </c> o <c>* </c> abren los ítems de una <c>list type="bullet"</c>, que sigue hasta el final
        /// del párrafo. El texto en línea pasa por <see cref="EnLinea"/>.
        /// </summary>
        internal static IReadOnlyList<string> Bloques(string markdown)
        {
            var bloques = new List<string>();
            foreach (var parrafo in Parrafo.Split(markdown.Replace("\r\n", "\n").Trim()))
            {
                var actual = new List<string>();
                var items = new List<string>();
                void CerrarParrafo()
                {
                    if (actual.Count > 0) bloques.Add(EnLinea(string.Join(" ", actual)));
                    actual.Clear();
                }
                void CerrarLista()
                {
                    if (items.Count > 0)
                    {
                        bloques.Add("<list type=\"bullet\">\n" + string.Concat(items.Select(i => "<item><description>" + EnLinea(i) + "</description></item>\n")) + "</list>");
                    }
                    items.Clear();
                }
                foreach (var linea in parrafo.Split('\n'))
                {
                    if (linea.Trim().Length == 0) continue;
                    if (ItemDeLista.IsMatch(linea))
                    {
                        CerrarParrafo();
                        items.Add(ItemDeLista.Replace(linea, "").Trim());
                    }
                    else if (items.Count > 0)
                    {
                        // Continuación del último ítem, sangrada o no (en Markdown, la lista termina en la línea en blanco).
                        items[items.Count - 1] += " " + linea.Trim();
                    }
                    else
                    {
                        actual.Add(linea.Trim());
                    }
                }
                CerrarParrafo();
                CerrarLista();
            }
            return bloques;
        }

        /// <summary>
        /// Markdown en línea a XML de documentación: <c>`código`</c> pasa a <c>&lt;c&gt;código&lt;/c&gt;</c>; un enlace
        /// <c>[texto](url)</c> queda como «texto (url)», con la URL absoluta (una relativa se resuelve contra la URL del
        /// contrato); las negritas (<c>**</c>) se quitan. Todo lo demás se escapa (<c>&lt;</c>, <c>&gt;</c>, <c>&amp;</c>):
        /// sin HTML crudo.
        /// </summary>
        internal static string EnLinea(string markdown)
        {
            var partes = markdown.Split('`');
            // Un acento grave sin pareja no abre código: queda como texto.
            var tramos = partes.Length % 2 == 1 ? partes.Length : partes.Length - 1;
            var texto = new StringBuilder();
            for (var i = 0; i < partes.Length; i++)
            {
                if (i % 2 == 1 && i < tramos) texto.Append("<c>").Append(Xml(partes[i])).Append("</c>");
                else texto.Append((i % 2 == 1 ? "`" : "") + TextoEnLinea(partes[i]));
            }
            return texto.ToString();
        }

        private static string TextoEnLinea(string markdown)
        {
            var conEnlaces = Enlace.Replace(markdown, m => m.Groups[1].Value + " (" + new System.Uri(UrlDelContrato, m.Groups[2].Value).AbsoluteUri + ")");
            return Xml(conEnlaces.Replace("**", ""));
        }

        /// <summary>Texto para un comentario XML.</summary>
        internal static string Xml(string valor) => valor.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

        private static string Lista(IReadOnlyList<string> valores) =>
            valores.Count == 0 ? "Array.Empty<string>()" : "new[] { " + string.Join(", ", valores.Select(Cadena)) + " }";

        private static string Mapa(IReadOnlyList<KeyValuePair<string, string>> pares) =>
            pares.Count == 0
                ? "Vacio"
                : "new Dictionary<string, string>(StringComparer.Ordinal) { " +
                  string.Join(", ", pares.Select(p => $"[{Cadena(p.Key)}] = {Cadena(p.Value)}")) + " }";

        /// <summary>Un literal de C#; lo que no es ASCII imprimible va como <c>\uXXXX</c>.</summary>
        internal static string Cadena(string valor)
        {
            var texto = new StringBuilder("\"");
            foreach (var c in valor)
            {
                if (c == '"') texto.Append("\\\"");
                else if (c == '\\') texto.Append("\\\\");
                else if (c < 0x20 || c > 0x7e) texto.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                else texto.Append(c);
            }
            return texto.Append('"').ToString();
        }
    }
}
