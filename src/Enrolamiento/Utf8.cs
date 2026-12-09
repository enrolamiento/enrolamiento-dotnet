namespace Enrolamiento
{
    /// <summary>
    /// El decodificador UTF-8 del SDK, la regla U1 de sdk-conformance (GUIDELINES §5, «Unicode mal formado»): cada
    /// subparte maximal inválida se lee como un U+FFFD (Unicode, capítulo 3, «U+FFFD Substitution of Maximal
    /// Subparts», tabla 3-7). Es propio y se usa en todos los destinos porque el <c>UTF8Encoding</c> de .NET Framework,
    /// que carga el destino <c>netstandard2.0</c>, no lo garantiza. Un BOM se conserva: quitarlo es de quien lee.
    /// </summary>
    internal static class Utf8
    {
        private const char Reemplazo = '\uFFFD';

        /// <summary>
        /// <paramref name="bytes"/> como texto UTF-8, sin lanzar nunca. Lineal: cada byte se mira una vez, o dos si
        /// corta una secuencia (entonces empieza la siguiente), sin expresiones regulares. El texto que devuelve está
        /// bien formado (sin surrogates sueltos) y nunca es más largo que <paramref name="bytes"/>.
        /// </summary>
        internal static string Decodificar(byte[] bytes)
        {
            var n = bytes.Length;
            var salida = new char[n];
            var j = 0;
            var i = 0;
            while (i < n)
            {
                int primero = bytes[i];
                if (primero < 0x80)
                {
                    salida[j++] = (char)primero;
                    i++;
                    continue;
                }
                // Tabla 3-7: el largo de la secuencia y el rango del segundo byte; los demás van de 80 a BF.
                // Con valor inicial: cada rama los asigna, pero así una mutación de una rama sigue compilando.
                int largo = 0, minimo = 0, maximo = 0;
                if (primero >= 0xC2 && primero <= 0xDF)
                {
                    largo = 2; minimo = 0x80; maximo = 0xBF;
                }
                else if (primero == 0xE0)
                {
                    largo = 3; minimo = 0xA0; maximo = 0xBF;
                }
                else if (primero == 0xED)
                {
                    largo = 3; minimo = 0x80; maximo = 0x9F;
                }
                else if (primero >= 0xE1 && primero <= 0xEF)
                {
                    largo = 3; minimo = 0x80; maximo = 0xBF;
                }
                else if (primero == 0xF0)
                {
                    largo = 4; minimo = 0x90; maximo = 0xBF;
                }
                else if (primero == 0xF4)
                {
                    largo = 4; minimo = 0x80; maximo = 0x8F;
                }
                else if (primero >= 0xF1 && primero <= 0xF3)
                {
                    largo = 4; minimo = 0x80; maximo = 0xBF;
                }
                else
                {
                    // 80 a C1 y F5 a FF nunca empiezan una secuencia: un U+FFFD cada uno.
                    salida[j++] = Reemplazo;
                    i++;
                    continue;
                }
                var punto = primero & (0xFF >> (largo + 1));
                var leidos = 1;
                while (leidos < largo && i + leidos < n)
                {
                    int siguiente = bytes[i + leidos];
                    if (siguiente < minimo || siguiente > maximo) break;
                    punto = (punto << 6) | (siguiente & 0x3F);
                    minimo = 0x80;
                    maximo = 0xBF;
                    leidos++;
                }
                i += leidos;
                if (leidos < largo)
                {
                    // Una subparte maximal: el comienzo válido de una secuencia que no termina. Un solo U+FFFD, y el
                    // byte que la cortó (si lo hay) empieza la siguiente.
                    salida[j++] = Reemplazo;
                }
                else if (punto < 0x10000)
                {
                    salida[j++] = (char)punto;
                }
                else
                {
                    punto -= 0x10000;
                    salida[j++] = (char)(0xD800 + (punto >> 10));
                    salida[j++] = (char)(0xDC00 + (punto & 0x3FF));
                }
            }
            return new string(salida, 0, j);
        }
    }
}
