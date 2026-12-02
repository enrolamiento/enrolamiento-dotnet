using System;
using System.Collections.Generic;
using System.Globalization;

namespace Enrolamiento
{
    /// <summary>
    /// La política de reintentos de la decisión 4 de la guía de los SDK: sigue <c>x-idempotente</c> y
    /// <c>x-reintentable</c> del contrato; la primera regla que calza decide.
    /// </summary>
    internal static class Reintentos
    {
        /// <summary>Lo que se suma, al azar, a la espera de un <see cref="ErrorDeLimite"/>.</summary>
        private const double AzarDelLimiteMs = 10000;
        private const double RetrocesoBaseMs = 500;
        private const double RetrocesoTopeMs = 8000;

        /// <summary>
        /// Cuántos milisegundos esperar antes de repetir la operación <paramref name="op"/> tras <paramref name="error"/>,
        /// o <see langword="null"/> si no se repite. <paramref name="intento"/> es el número del intento que falló (1 = el
        /// primero). Nunca reintenta si <paramref name="intento"/> supera <paramref name="maxReintentos"/> ni si la espera
        /// supera <paramref name="esperaMaximaMs"/>. <paramref name="azar"/> devuelve un número en [0, 1).
        /// </summary>
        internal static int? Decidir(
            Operacion op, EnrolamientoError error, int intento, int maxReintentos, int esperaMaximaMs, Func<double> azar)
        {
            var esperaMs = EsperaSegunLaRegla(op, error, intento, azar);
            if (esperaMs is null || intento > maxReintentos || esperaMs.Value > esperaMaximaMs) return null;
            // Hacia arriba: nunca se espera menos de lo pedido, y no pasa de esperaMaximaMs, que es entero.
            return (int)Math.Ceiling(esperaMs.Value);
        }

        /// <summary>La espera que pide la primera regla que calza, o <see langword="null"/> si esa regla dice que no.</summary>
        private static double? EsperaSegunLaRegla(Operacion op, EnrolamientoError error, int intento, Func<double> azar)
        {
            // Regla 1. Sin respuesta, o la capa de entrada cortó: el pedido pudo ejecutarse. Solo se repite lo idempotente.
            if (error is ErrorDeConexion || error is ErrorDeTiempoAgotado)
            {
                return op.Idempotente ? Retroceso(intento, azar) : (double?)null;
            }
            // Regla 2. El límite de pedidos rechaza antes de ejecutar: repetir es seguro en cualquier operación.
            if (error is ErrorDeLimite limite) return limite.ReintentarEnMs + AzarDelLimiteMs * azar();
            if (!(error is ErrorDeApi api)) return null;

            var codigo = api.Codigo;
            // Regla 3.
            if (codigo != null && (Contiene(op.Nunca, codigo) || Contiene(op.Manual, codigo))) return null;
            // Regla 4. El "409" de automatico es el límite de pedidos, que no trae código: un 409 con código lo decide su
            // código.
            var porStatus = !(api.Status == 409 && codigo != null)
                && Contiene(op.Automatico, api.Status.ToString(CultureInfo.InvariantCulture));
            if ((codigo != null && Contiene(op.Automatico, codigo)) || porStatus)
            {
                return RetryAfter(api) ?? Retroceso(intento, azar);
            }
            // Regla 5. Un código que la operación no lista: decide X-Reintentable, y solo si repetir es seguro.
            if (codigo != null && api.Reintentable == "si" && op.Idempotente)
            {
                return RetryAfter(api) ?? Retroceso(intento, azar);
            }
            // Regla 6.
            return null;
        }

        /// <summary><c>500 · 2^(intento − 1)</c> ms con tope de 8000, por un factor al azar entre 0,75 y 1,25.</summary>
        private static double Retroceso(int intento, Func<double> azar)
        {
            var baseMs = Math.Min(RetrocesoBaseMs * Math.Pow(2, intento - 1), RetrocesoTopeMs);
            return baseMs * (0.75 + 0.5 * azar());
        }

        /// <summary>
        /// <c>Retry-After</c> en milisegundos si trae segundos enteros no negativos (solo dígitos ASCII); si no,
        /// <see langword="null"/>. La fecha HTTP no se usa.
        /// </summary>
        private static double? RetryAfter(ErrorDeApi error)
        {
            if (!error.Cabeceras.TryGetValue("Retry-After", out var valor)) return null;
            valor = valor.Trim();
            if (valor.Length == 0) return null;
            foreach (var caracter in valor)
            {
                if (caracter < '0' || caracter > '9') return null;
            }
            return double.Parse(valor, NumberStyles.None, CultureInfo.InvariantCulture) * 1000;
        }

        private static bool Contiene(IReadOnlyList<string> lista, string valor)
        {
            foreach (var elemento in lista)
            {
                if (string.Equals(elemento, valor, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }
}
