using System.Collections.Generic;

namespace Enrolamiento
{
    /// <summary>Opciones de una llamada. Ganan a las del cliente.</summary>
    public sealed class OpcionesLlamada
    {
        /// <summary>Tiempo de espera de cada intento, en milisegundos (de 1 a 2147483647).</summary>
        public int? TimeoutMs { get; set; }

        /// <summary>Reintentos automáticos como máximo para esta llamada: de 0 a 10.</summary>
        public int? MaxReintentos { get; set; }

        /// <summary>
        /// Cabeceras que se suman a las del cliente en esta llamada, y ganan a las del cliente. Un valor <c>null</c> no se
        /// envía y deja la del cliente. Un <c>User-Agent</c> no reemplaza el del SDK: va detrás, separado por un espacio.
        /// </summary>
        public IDictionary<string, string>? Cabeceras { get; set; }
    }
}
