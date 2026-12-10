namespace Enrolamiento
{
    /// <summary>
    /// La regla U3 de sdk-conformance (GUIDELINES §5, «Unicode mal formado»), antes del parser: en un texto o una clave
    /// del JSON, cada escape <c>\uD800</c>–<c>\uDFFF</c> sin pareja pasa a ser <c>\uFFFD</c>. Un par alto y bajo queda
    /// como está.
    /// </summary>
    internal static class EscanerJson
    {
        private const int Fuera = 0;
        private const int EnCadena = 1;
        private const int TrasBarra = 2;

        /// <summary>
        /// <paramref name="json"/> con cada surrogate escapado sin pareja cambiado por <c>\uFFFD</c>. Recorre el texto
        /// una vez, con tres estados (fuera de una cadena, en una cadena y tras una <c>\</c> en una cadena), sin
        /// expresiones regulares; sin nada que cambiar devuelve el mismo texto.
        /// <list type="bullet">
        /// <item><c>"\\ud800"</c>, la barra escapada, es el texto literal <c>\ud800</c> y no cambia.</item>
        /// <item>Un escape cortado (<c>\u12</c>, o <c>\u</c> al final) no cambia: lo rechaza el parser.</item>
        /// <item>
        /// Cada cambio es un escape <c>\uXXXX</c> por otro de la misma forma y el mismo largo, así que el parser ve la
        /// misma estructura: un texto que era JSON lo sigue siendo, y uno que no lo era tampoco. U3 nunca vuelve error
        /// un éxito ni cambia la familia de un error.
        /// </item>
        /// </list>
        /// </summary>
        internal static string SinSurrogatesSueltos(string json)
        {
            char[]? copia = null;
            var estado = Fuera;
            for (var i = 0; i < json.Length; i++)
            {
                var caracter = json[i];
                if (estado == Fuera)
                {
                    if (caracter == '"') estado = EnCadena;
                }
                else if (estado == EnCadena)
                {
                    if (caracter == '"') estado = Fuera;
                    else if (caracter == '\\') estado = TrasBarra;
                }
                else
                {
                    estado = EnCadena;
                    if (caracter != 'u') continue;
                    // json[i] es la «u» de un escape; sus cuatro dígitos van de i + 1 a i + 4.
                    var unidad = Hexadecimal(json, i + 1);
                    if (unidad < 0) continue;
                    if (unidad >= 0xD800 && unidad <= 0xDBFF
                        && i + 6 < json.Length && json[i + 5] == '\\' && json[i + 6] == 'u')
                    {
                        var otra = Hexadecimal(json, i + 7);
                        if (otra >= 0xDC00 && otra <= 0xDFFF)
                        {
                            // Un par alto y bajo: su carácter. Se saltan los dos escapes.
                            i += 10;
                            continue;
                        }
                    }
                    if (unidad >= 0xD800 && unidad <= 0xDFFF)
                    {
                        copia ??= json.ToCharArray();
                        copia[i + 1] = 'F';
                        copia[i + 2] = 'F';
                        copia[i + 3] = 'F';
                        copia[i + 4] = 'D';
                    }
                    i += 4;
                }
            }
            return copia is null ? json : new string(copia);
        }

        /// <summary>
        /// <see langword="true"/> si <paramref name="json"/> trae, en un texto o una clave, un escape
        /// <c>\uD800</c>–<c>\uDFFF</c> sin pareja: lo que <see cref="SinSurrogatesSueltos"/> cambiaría. Lo usan los
        /// webhooks, que lo rechazan en vez de repararlo (sdk-conformance, GUIDELINES §7).
        /// </summary>
        internal static bool TieneSurrogatesSueltos(string json) => !ReferenceEquals(SinSurrogatesSueltos(json), json);

        /// <summary>Los cuatro dígitos hexadecimales desde <paramref name="inicio"/>, o -1 si no están.</summary>
        private static int Hexadecimal(string texto, int inicio)
        {
            if (inicio + 4 > texto.Length) return -1;
            var valor = 0;
            for (var k = inicio; k < inicio + 4; k++)
            {
                var digito = Digito(texto[k]);
                if (digito < 0) return -1;
                valor = (valor << 4) | digito;
            }
            return valor;
        }

        private static int Digito(char caracter)
        {
            if (caracter >= '0' && caracter <= '9') return caracter - '0';
            if (caracter >= 'a' && caracter <= 'f') return caracter - 'a' + 10;
            if (caracter >= 'A' && caracter <= 'F') return caracter - 'A' + 10;
            return -1;
        }
    }
}
