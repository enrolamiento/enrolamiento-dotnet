using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Enrolamiento.Generator
{
    /// <summary>Un miembro de un enum: su nombre (<c>x-enum-varnames</c>), su valor y su descripción (<c>x-enum-descriptions</c>).</summary>
    internal sealed record MiembroLeido(string Nombre, long Valor, string? Descripcion);

    /// <summary>Un esquema con <c>x-enum-varnames</c>: un <c>enum</c> de C# con base <c>int</c> o <c>long</c>.</summary>
    internal sealed record EnumLeido(string Nombre, string? Descripcion, string TipoBase, IReadOnlyList<MiembroLeido> Miembros);

    /// <summary>
    /// Una propiedad de un modelo. <paramref name="Tipo"/> ya lleva el <c>?</c> si es anulable;
    /// <paramref name="NoNula"/> marca una referencia no anulable (se inicializa con <c>null!</c>).
    /// <paramref name="TipoApi"/> es el tipo como lo escribe <c>PublicAPI.Unshipped.txt</c> (con <c>?</c> o <c>!</c>).
    /// </summary>
    internal sealed record PropiedadLeida(
        string NombreJson, string Identificador, string Tipo, string TipoApi, bool NoNula, string? Descripcion, string? Observacion);

    /// <summary>Un esquema objeto: una <c>public sealed class</c>.</summary>
    internal sealed record ModeloLeido(string Nombre, string? Descripcion, IReadOnlyList<PropiedadLeida> Propiedades);

    /// <summary>Los enums y los modelos de <c>components/schemas</c>, ordenados por nombre.</summary>
    internal sealed record EsquemasLeidos(IReadOnlyList<EnumLeido> Enums, IReadOnlyList<ModeloLeido> Modelos);

    /// <summary>
    /// Lee <c>components/schemas</c>. Traduce solo las formas que el contrato usa y que tienen una sola traducción
    /// razonable; cualquier otra (un <c>anyOf</c> que no sea <c>[ $ref, null ]</c>, <c>oneOf</c>, <c>allOf</c>, un
    /// entero sin <c>format</c>, un <c>number</c>, un nombre que no sirve como identificador…) es un error que el
    /// generador informa en vez de adivinar.
    /// <list type="bullet">
    /// <item>Esquema con <c>x-enum-varnames</c> (entero) → <c>public enum</c> con esos miembros y valores.</item>
    /// <item>Esquema <c>type: object</c> con <c>properties</c> → <c>public sealed class</c>, propiedades con el nombre
    /// del contrato (decisión 1). Un objeto en línea con <c>properties</c> es otra clase, <c>&lt;Modelo&gt;&lt;Propiedad&gt;</c>.</item>
    /// <item>Esquema primitivo (<c>ErrorTextoPlano</c>) → sin tipo; un <c>$ref</c> a él es su tipo primitivo.</item>
    /// <item><c>string</c> (con cualquier <c>format</c>, también <c>byte</c>, <c>date</c> y <c>uri</c>: el valor del
    /// contrato tal cual) → <c>string</c>; <c>integer</c> <c>int32</c>/<c>int64</c> → <c>int</c>/<c>long</c>;
    /// <c>boolean</c> → <c>bool</c>; <c>array</c> → <c>IReadOnlyList&lt;T&gt;</c>; objeto con solo
    /// <c>additionalProperties</c> → <c>IReadOnlyDictionary&lt;string, T&gt;</c>.</item>
    /// <item><c>null</c> en <c>type</c>, o <c>anyOf [ $ref, {type: null} ]</c> → el tipo, anulable. Una propiedad que no
    /// está en <c>required</c> también es anulable, sea referencia o tipo valor: puede faltar.</item>
    /// </list>
    /// </summary>
    internal static class LectorDeEsquemas
    {
        private static readonly Regex Identificador = new Regex("^[A-Za-z_][A-Za-z0-9_]*$");

        /// <summary>Palabras clave que no cambian el tipo: se ignoran.</summary>
        private static readonly HashSet<string> Anotaciones = new HashSet<string>(StringComparer.Ordinal)
        {
            "description", "title", "example", "examples", "deprecated", "readOnly", "writeOnly", "default", "externalDocs",
            "pattern", "minLength", "maxLength", "minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf",
            "minItems", "maxItems", "uniqueItems", "minProperties", "maxProperties",
        };

        /// <summary>Palabras clave que el lector traduce.</summary>
        private static readonly HashSet<string> Estructurales = new HashSet<string>(StringComparer.Ordinal)
        {
            "type", "format", "enum", "$ref", "anyOf", "items", "properties", "required", "additionalProperties", "propertyNames",
        };

        internal static readonly HashSet<string> PalabrasReservadas = new HashSet<string>(StringComparer.Ordinal)
        {
            "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue",
            "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally",
            "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
            "long", "namespace", "new", "null", "object", "operator", "out", "override", "params", "private", "protected",
            "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc", "static", "string",
            "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort",
            "using", "virtual", "void", "volatile", "while",
        };

        /// <summary>
        /// Un tipo traducido: su texto en C# y en <c>PublicAPI.Unshipped.txt</c> (los dos sin <c>?</c> ni <c>!</c>), si es
        /// tipo valor y si el contrato lo admite <c>null</c>.
        /// </summary>
        internal sealed record Tipo(string Texto, string Api, bool EsValor, bool Anulable)
        {
            internal string ConNulo => Anulable ? Texto + "?" : Texto;

            internal string ApiConNulo => Anulable ? Api + "?" : EsValor ? Api : Api + "!";
        }

        private enum Clase { Enum, Objeto, Primitivo }

        internal static EsquemasLeidos Leer(JsonElement contrato, List<string> errores)
        {
            var enums = new List<EnumLeido>();
            var modelos = new List<ModeloLeido>();
            if (!contrato.TryGetProperty("components", out var componentes) || !componentes.TryGetProperty("schemas", out var esquemas) ||
                esquemas.ValueKind != JsonValueKind.Object)
            {
                errores.Add("components.schemas no es un objeto");
                return new EsquemasLeidos(enums, modelos);
            }

            // Primero qué es cada esquema, para traducir los $ref.
            var clases = Clases(esquemas, errores);
            var lector = new Lector(esquemas, clases, errores, modelos);
            foreach (var nombre in clases.Keys.OrderBy(n => n, StringComparer.Ordinal))
            {
                var esquema = esquemas.GetProperty(nombre);
                switch (clases[nombre])
                {
                    case Clase.Enum:
                        if (LeerEnum(nombre, esquema, errores) is EnumLeido leido) enums.Add(leido);
                        break;
                    case Clase.Objeto:
                        lector.LeerModelo(nombre, esquema, "esquema " + nombre);
                        break;
                    case Clase.Primitivo:
                        // Sin tipo propio (ErrorTextoPlano): un $ref a él se traduce a su tipo primitivo.
                        lector.Traducir(esquema, "esquema " + nombre, nombre);
                        break;
                }
            }

            var tipos = new HashSet<string>(StringComparer.Ordinal);
            foreach (var nombre in enums.Select(e => e.Nombre).Concat(modelos.Select(m => m.Nombre)))
            {
                if (!tipos.Add(nombre)) errores.Add($"{nombre}: dos tipos generados se llaman igual (un objeto en línea choca con un esquema)");
            }
            modelos.Sort((a, b) => string.CompareOrdinal(a.Nombre, b.Nombre));
            foreach (var clave in DescripcionesDelSdk.PorPropiedad.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                var partes = clave.Split('.');
                if (partes.Length != 2 || !modelos.Any(m => m.Nombre == partes[0] && m.Propiedades.Any(p => p.NombreJson == partes[1])))
                {
                    errores.Add($"DescripcionesDelSdk: {clave} no es una propiedad de un modelo del contrato");
                }
            }
            return new EsquemasLeidos(enums, modelos);
        }

        /// <summary>
        /// El tipo de C# de un esquema fuera de <c>components/schemas</c>: un parámetro, una propiedad del cuerpo o una
        /// respuesta. Se traduce como una propiedad de un modelo; un objeto en línea con <c>properties</c> es un error
        /// (no tendría un nombre de clase razonable). Los errores de los esquemas mismos los informa <see cref="Leer"/>.
        /// </summary>
        internal static Tipo? TraducirFuera(JsonElement contrato, JsonElement esquema, string contexto, List<string> errores)
        {
            if (!contrato.TryGetProperty("components", out var componentes) || !componentes.TryGetProperty("schemas", out var esquemas) ||
                esquemas.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            var enLinea = new List<ModeloLeido>();
            var tipo = new Lector(esquemas, Clases(esquemas, new List<string>()), errores, enLinea).Traducir(esquema, contexto, "EnLinea");
            if (enLinea.Count > 0)
            {
                errores.Add($"{contexto}: un objeto en línea con properties solo se traduce dentro de components/schemas");
                return null;
            }
            return tipo;
        }

        /// <summary>Qué es cada esquema de <c>components/schemas</c>: enum, objeto o primitivo.</summary>
        private static Dictionary<string, Clase> Clases(JsonElement esquemas, List<string> errores)
        {
            var clases = new Dictionary<string, Clase>(StringComparer.Ordinal);
            foreach (var esquema in esquemas.EnumerateObject())
            {
                var nombre = esquema.Name;
                if (!Identificador.IsMatch(nombre) || PalabrasReservadas.Contains(nombre))
                {
                    errores.Add($"esquema {nombre}: el nombre no sirve como nombre de tipo de C#");
                    continue;
                }
                if (esquema.Value.ValueKind != JsonValueKind.Object)
                {
                    errores.Add($"esquema {nombre}: no es un objeto");
                    continue;
                }
                if (esquema.Value.TryGetProperty("x-enum-varnames", out _)) clases[nombre] = Clase.Enum;
                else if (Texto(esquema.Value, "type") == "object") clases[nombre] = Clase.Objeto;
                else if ((Texto(esquema.Value, "type") is "string" or "integer" or "boolean") && !esquema.Value.TryGetProperty("enum", out _)) clases[nombre] = Clase.Primitivo;
                else errores.Add($"esquema {nombre}: no es un objeto, ni un enum con x-enum-varnames, ni un string/integer/boolean sin enum");
            }
            return clases;
        }

        private static EnumLeido? LeerEnum(string nombre, JsonElement esquema, List<string> errores)
        {
            var antes = errores.Count;
            var contexto = "esquema " + nombre;
            RevisarPalabrasClave(esquema, contexto, errores, "x-enum-varnames", "x-enum-descriptions");
            if (Texto(esquema, "type") != "integer") errores.Add($"{contexto}: un enum con x-enum-varnames tiene que ser integer (los enums de texto no se traducen)");
            var tipoBase = Texto(esquema, "format") switch
            {
                "int32" => "int",
                "int64" => "long",
                _ => null,
            };
            if (tipoBase is null) errores.Add($"{contexto}: format {Texto(esquema, "format") ?? "(falta)"} no soportado en un enum (int32 o int64)");

            var nombres = Lista(esquema, "x-enum-varnames");
            var valores = esquema.TryGetProperty("enum", out var e) && e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().ToList() : null;
            var descripciones = esquema.TryGetProperty("x-enum-descriptions", out _) ? Lista(esquema, "x-enum-descriptions") : null;
            if (nombres is null) errores.Add($"{contexto}: x-enum-varnames no es una lista de textos");
            if (valores is null) errores.Add($"{contexto}: enum no es una lista");
            if (esquema.TryGetProperty("x-enum-descriptions", out _) && descripciones is null) errores.Add($"{contexto}: x-enum-descriptions no es una lista de textos");
            if (nombres is null || valores is null) return null;
            if (nombres.Count != valores.Count || (descripciones != null && descripciones.Count != valores.Count))
            {
                errores.Add($"{contexto}: enum, x-enum-varnames y x-enum-descriptions no tienen el mismo largo");
                return null;
            }
            var miembros = new List<MiembroLeido>();
            for (var i = 0; i < nombres.Count; i++)
            {
                if (valores[i].ValueKind != JsonValueKind.Number || !valores[i].TryGetInt64(out var valor) ||
                    (tipoBase == "int" && (valor < int.MinValue || valor > int.MaxValue)))
                {
                    errores.Add($"{contexto}: el valor {valores[i].GetRawText()} no es un entero" + (tipoBase is null ? "" : " " + Texto(esquema, "format")));
                    continue;
                }
                if (!Identificador.IsMatch(nombres[i]) || PalabrasReservadas.Contains(nombres[i]) || nombres[i] == nombre)
                {
                    errores.Add($"{contexto}: x-enum-varnames `{nombres[i]}` no sirve como miembro del enum");
                    continue;
                }
                miembros.Add(new MiembroLeido(nombres[i], valor, descripciones?[i]));
            }
            if (miembros.Select(m => m.Nombre).Distinct(StringComparer.Ordinal).Count() != miembros.Count) errores.Add($"{contexto}: x-enum-varnames repetidos");
            if (miembros.Select(m => m.Valor).Distinct().Count() != miembros.Count) errores.Add($"{contexto}: valores de enum repetidos");
            return errores.Count > antes ? null : new EnumLeido(nombre, Texto(esquema, "description"), tipoBase!, miembros);
        }

        /// <summary>El recorrido de los esquemas objeto; junta en <c>modelos</c> también las clases de los objetos en línea.</summary>
        private sealed class Lector
        {
            private readonly JsonElement esquemas;
            private readonly IReadOnlyDictionary<string, Clase> clases;
            private readonly List<string> errores;
            private readonly List<ModeloLeido> modelos;

            internal Lector(JsonElement esquemas, IReadOnlyDictionary<string, Clase> clases, List<string> errores, List<ModeloLeido> modelos)
            {
                this.esquemas = esquemas;
                this.clases = clases;
                this.errores = errores;
                this.modelos = modelos;
            }

            internal void LeerModelo(string nombre, JsonElement esquema, string contexto)
            {
                RevisarPalabrasClave(esquema, contexto, errores);
                if (esquema.TryGetProperty("additionalProperties", out var adicionales) && adicionales.ValueKind != JsonValueKind.False)
                {
                    errores.Add($"{contexto}: un objeto con properties y additionalProperties no se traduce");
                }
                if (!esquema.TryGetProperty("properties", out var propiedades) || propiedades.ValueKind != JsonValueKind.Object ||
                    !propiedades.EnumerateObject().Any())
                {
                    errores.Add($"{contexto}: un objeto sin properties no se traduce");
                    return;
                }
                var requeridas = Lista(esquema, "required");
                if (esquema.TryGetProperty("required", out _) && requeridas is null) errores.Add($"{contexto}: required no es una lista de textos");
                requeridas ??= new List<string>();
                foreach (var requerida in requeridas)
                {
                    if (!propiedades.TryGetProperty(requerida, out _)) errores.Add($"{contexto}: required nombra `{requerida}`, que no es una propiedad");
                }

                var leidas = new List<PropiedadLeida>();
                foreach (var propiedad in propiedades.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    var donde = $"{contexto}, propiedad {propiedad.Name}";
                    // Decisión 1: el nombre del contrato tal cual. Uno que no sirve como identificador, o que se llama
                    // como su clase (CS0542), pediría inventar otro: se informa.
                    if (!Identificador.IsMatch(propiedad.Name))
                    {
                        errores.Add($"{donde}: el nombre no sirve como identificador de C#");
                        continue;
                    }
                    if (propiedad.Name == nombre)
                    {
                        errores.Add($"{donde}: se llama como su clase, y C# no lo permite");
                        continue;
                    }
                    var tipo = Traducir(propiedad.Value, donde, nombre + Pascal(propiedad.Name));
                    if (tipo is null) continue;
                    var requerida = requeridas.Contains(propiedad.Name);
                    // Lo que no está en required puede faltar: anulable, también un tipo valor (0 es un valor real de los enums,
                    // Homologacion o Creada, y no debe confundirse con «no vino»).
                    var final = tipo with { Anulable = tipo.Anulable || !requerida };
                    leidas.Add(new PropiedadLeida(
                        propiedad.Name,
                        PalabrasReservadas.Contains(propiedad.Name) ? "@" + propiedad.Name : propiedad.Name,
                        final.ConNulo,
                        final.ApiConNulo,
                        !final.Anulable && !final.EsValor,
                        Descripcion(nombre, propiedad.Name, propiedad.Value, esquemas, errores, contexto),
                        Observacion(propiedad.Value)));
                }
                modelos.Add(new ModeloLeido(nombre, Texto(esquema, "description"), leidas));
            }

            /// <summary>
            /// El tipo de C# de un esquema. <paramref name="nombreEnLinea"/> es el nombre de la clase si el esquema es un
            /// objeto en línea con <c>properties</c>.
            /// </summary>
            internal Tipo? Traducir(JsonElement esquema, string contexto, string nombreEnLinea)
            {
                if (esquema.ValueKind != JsonValueKind.Object)
                {
                    errores.Add($"{contexto}: el esquema no es un objeto");
                    return null;
                }
                RevisarPalabrasClave(esquema, contexto, errores);

                if (esquema.TryGetProperty("$ref", out var referencia))
                {
                    if (esquema.EnumerateObject().Any(p => Estructurales.Contains(p.Name) && p.Name != "$ref"))
                    {
                        errores.Add($"{contexto}: un $ref con otras palabras clave de tipo no se traduce");
                        return null;
                    }
                    return Referido(referencia, contexto);
                }

                if (esquema.TryGetProperty("anyOf", out var anyOf))
                {
                    // Solo [ {$ref}, {type: null} ], en cualquier orden: el tipo referido, anulable.
                    var opciones = anyOf.ValueKind == JsonValueKind.Array ? anyOf.EnumerateArray().ToList() : new List<JsonElement>();
                    var conRef = opciones.Where(o => o.ValueKind == JsonValueKind.Object && o.TryGetProperty("$ref", out _) &&
                                                     o.EnumerateObject().All(p => p.Name == "$ref" || Anotaciones.Contains(p.Name))).ToList();
                    var nulas = opciones.Where(o => o.ValueKind == JsonValueKind.Object && Texto(o, "type") == "null" &&
                                                    o.EnumerateObject().All(p => p.Name == "type" || Anotaciones.Contains(p.Name))).ToList();
                    if (opciones.Count != 2 || conRef.Count != 1 || nulas.Count != 1 ||
                        esquema.EnumerateObject().Any(p => Estructurales.Contains(p.Name) && p.Name != "anyOf"))
                    {
                        errores.Add($"{contexto}: solo se traduce anyOf [ {{$ref}}, {{type: null}} ], sin otras palabras clave de tipo");
                        return null;
                    }
                    var referido = Referido(conRef[0].GetProperty("$ref"), contexto);
                    return referido is null ? null : referido with { Anulable = true };
                }

                var (tipo, anulable) = LeerType(esquema, contexto);
                if (tipo is null) return null;
                if (esquema.TryGetProperty("enum", out var valores))
                {
                    if (tipo != "string" || valores.ValueKind != JsonValueKind.Array ||
                        valores.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.String && !(anulable && v.ValueKind == JsonValueKind.Null)))
                    {
                        errores.Add($"{contexto}: solo se traduce un enum en línea de textos (los enteros van como esquema con x-enum-varnames)");
                        return null;
                    }
                }
                switch (tipo)
                {
                    case "string":
                        return new Tipo("string", "string", false, anulable);
                    case "boolean":
                        return new Tipo("bool", "bool", true, anulable);
                    case "integer":
                        switch (Texto(esquema, "format"))
                        {
                            case "int32": return new Tipo("int", "int", true, anulable);
                            case "int64": return new Tipo("long", "long", true, anulable);
                            default:
                                errores.Add($"{contexto}: integer con format {Texto(esquema, "format") ?? "(falta)"}: solo int32 o int64");
                                return null;
                        }
                    case "array":
                        if (!esquema.TryGetProperty("items", out var items))
                        {
                            errores.Add($"{contexto}: array sin items");
                            return null;
                        }
                        var elemento = Traducir(items, contexto + " (items)", nombreEnLinea + "Elemento");
                        return elemento is null ? null : new Tipo(
                            $"IReadOnlyList<{elemento.ConNulo}>", $"System.Collections.Generic.IReadOnlyList<{elemento.ApiConNulo}>", false, anulable);
                    case "object":
                        if (esquema.TryGetProperty("properties", out _))
                        {
                            LeerModelo(nombreEnLinea, esquema, contexto);
                            return new Tipo(nombreEnLinea, "Enrolamiento." + nombreEnLinea, false, anulable);
                        }
                        if (esquema.TryGetProperty("additionalProperties", out var adicionales) && adicionales.ValueKind == JsonValueKind.Object)
                        {
                            if (esquema.TryGetProperty("propertyNames", out var claves) &&
                                !(claves.ValueKind == JsonValueKind.Object && claves.EnumerateObject().All(p =>
                                    p.Name == "type" && p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() == "string" ||
                                    p.Name == "enum" && p.Value.ValueKind == JsonValueKind.Array && p.Value.EnumerateArray().All(v => v.ValueKind == JsonValueKind.String) ||
                                    p.Name == "pattern" || Anotaciones.Contains(p.Name))))
                            {
                                errores.Add($"{contexto}: propertyNames solo se traduce como textos (type string, enum de textos)");
                                return null;
                            }
                            var valor = Traducir(adicionales, contexto + " (additionalProperties)", nombreEnLinea + "Valor");
                            return valor is null ? null : new Tipo(
                                $"IReadOnlyDictionary<string, {valor.ConNulo}>", $"System.Collections.Generic.IReadOnlyDictionary<string!, {valor.ApiConNulo}>", false, anulable);
                        }
                        errores.Add($"{contexto}: un objeto sin properties ni additionalProperties con esquema no se traduce");
                        return null;
                    default:
                        errores.Add($"{contexto}: type {tipo} no soportado");
                        return null;
                }
            }

            private Tipo? Referido(JsonElement referencia, string contexto)
            {
                const string prefijo = "#/components/schemas/";
                var texto = referencia.ValueKind == JsonValueKind.String ? referencia.GetString()! : "";
                var nombre = texto.StartsWith(prefijo, StringComparison.Ordinal) ? texto.Substring(prefijo.Length) : null;
                if (nombre is null || !clases.TryGetValue(nombre, out var clase))
                {
                    errores.Add($"{contexto}: $ref {texto} no es un esquema traducible de components/schemas");
                    return null;
                }
                switch (clase)
                {
                    case Clase.Enum: return new Tipo(nombre, "Enrolamiento." + nombre, true, false);
                    case Clase.Objeto: return new Tipo(nombre, "Enrolamiento." + nombre, false, false);
                    default:
                        // Un primitivo no tiene tipo propio: el suyo. Sus errores ya se informan al leer el esquema.
                        return new Lector(esquemas, clases, new List<string>(), new List<ModeloLeido>())
                            .Traducir(esquemas.GetProperty(nombre), "esquema " + nombre, nombre);
                }
            }

            /// <summary><c>type</c>: un texto, o una lista con un tipo y <c>"null"</c>.</summary>
            private (string? Tipo, bool Anulable) LeerType(JsonElement esquema, string contexto)
            {
                if (!esquema.TryGetProperty("type", out var type))
                {
                    errores.Add($"{contexto}: falta type (o $ref, o anyOf)");
                    return (null, false);
                }
                if (type.ValueKind == JsonValueKind.String) return (type.GetString(), false);
                var tipos = type.ValueKind == JsonValueKind.Array && type.EnumerateArray().All(t => t.ValueKind == JsonValueKind.String)
                    ? type.EnumerateArray().Select(t => t.GetString()!).ToList()
                    : new List<string>();
                var noNulos = tipos.Where(t => t != "null").Distinct().ToList();
                if (noNulos.Count != 1 || tipos.Count != noNulos.Count + 1 || tipos.Count(t => t == "null") != 1)
                {
                    errores.Add($"{contexto}: type {type.GetRawText()} no se traduce (un tipo, o un tipo y \"null\")");
                    return (null, false);
                }
                return (noNulos[0], true);
            }
        }

        /// <summary>
        /// La descripción de una propiedad de un modelo: la suya; si no tiene, la del esquema al que apunta con
        /// <c>$ref</c>; si tampoco, la de <see cref="DescripcionesDelSdk"/>. Una entrada de esa tabla para una propiedad
        /// que ya tiene descripción es un error: manda el contrato.
        /// </summary>
        private static string? Descripcion(string modelo, string propiedad, JsonElement esquema, JsonElement esquemas, List<string> errores, string contexto)
        {
            var propia = Texto(esquema, "description") ?? DescripcionReferida(esquema, esquemas);
            if (!DescripcionesDelSdk.PorPropiedad.TryGetValue(modelo + "." + propiedad, out var delSdk)) return propia;
            if (propia != null) errores.Add($"{contexto}, propiedad {propiedad}: DescripcionesDelSdk la describe, pero el contrato ya lo hace");
            return delSdk;
        }

        /// <summary>
        /// La <c>description</c> del esquema de <c>components/schemas</c> al que apunta <paramref name="esquema"/>, con
        /// <c>$ref</c> o con <c>anyOf [ $ref, null ]</c>; <see langword="null"/> si no apunta a uno o si ese no tiene.
        /// </summary>
        internal static string? DescripcionReferida(JsonElement esquema, JsonElement esquemas)
        {
            const string prefijo = "#/components/schemas/";
            if (esquema.ValueKind != JsonValueKind.Object) return null;
            var referencia = Texto(esquema, "$ref");
            if (referencia is null && esquema.TryGetProperty("anyOf", out var anyOf) && anyOf.ValueKind == JsonValueKind.Array)
            {
                referencia = anyOf.EnumerateArray().Select(o => Texto(o, "$ref")).FirstOrDefault(r => r != null);
            }
            if (referencia is null || !referencia.StartsWith(prefijo, StringComparison.Ordinal)) return null;
            return esquemas.ValueKind == JsonValueKind.Object && esquemas.TryGetProperty(referencia.Substring(prefijo.Length), out var referido)
                ? Texto(referido, "description")
                : null;
        }

        /// <summary>Lo que el comentario de una propiedad agrega a su descripción: los valores de un enum de textos o las claves de un diccionario.</summary>
        private static string? Observacion(JsonElement esquema)
        {
            if (esquema.TryGetProperty("enum", out var valores) && valores.ValueKind == JsonValueKind.Array)
            {
                return "Valores del contrato: " + string.Join(", ", valores.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Null ? "null" : "<c>" + EscritorCSharp.Xml(v.GetString()!) + "</c>")) + ".";
            }
            if (esquema.TryGetProperty("propertyNames", out var claves) && claves.ValueKind == JsonValueKind.Object &&
                claves.TryGetProperty("enum", out var nombres) && nombres.ValueKind == JsonValueKind.Array)
            {
                return "Claves del contrato: " + string.Join(", ", nombres.EnumerateArray().Select(v => "<c>" + EscritorCSharp.Xml(v.GetString()!) + "</c>")) + ".";
            }
            return null;
        }

        private static void RevisarPalabrasClave(JsonElement esquema, string contexto, List<string> errores, params string[] otras)
        {
            foreach (var propiedad in esquema.EnumerateObject())
            {
                if (!Anotaciones.Contains(propiedad.Name) && !Estructurales.Contains(propiedad.Name) && !otras.Contains(propiedad.Name))
                {
                    errores.Add($"{contexto}: la palabra clave {propiedad.Name} no se traduce");
                }
            }
        }

        private static string Pascal(string nombre) =>
            string.Concat(nombre.Split('_').Where(p => p.Length > 0).Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1)));

        private static List<string>? Lista(JsonElement objeto, string propiedad) =>
            objeto.TryGetProperty(propiedad, out var lista) && lista.ValueKind == JsonValueKind.Array && lista.EnumerateArray().All(v => v.ValueKind == JsonValueKind.String)
                ? lista.EnumerateArray().Select(v => v.GetString()!).ToList()
                : null;

        private static string? Texto(JsonElement objeto, string propiedad) =>
            objeto.ValueKind == JsonValueKind.Object && objeto.TryGetProperty(propiedad, out var valor) && valor.ValueKind == JsonValueKind.String
                ? valor.GetString()
                : null;
    }
}
