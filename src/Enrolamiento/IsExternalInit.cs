#if !NET5_0_OR_GREATER
namespace System.Runtime.CompilerServices
{
    /// <summary>
    /// Lo que el compilador exige para los <c>init</c> y los <c>record</c> en destinos anteriores a .NET 5
    /// (<c>netstandard2.0</c>). Interno: no choca con el de otro ensamblado.
    /// </summary>
    internal static class IsExternalInit
    {
    }
}
#endif
