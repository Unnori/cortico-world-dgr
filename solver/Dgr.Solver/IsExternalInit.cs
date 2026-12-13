// Polyfill enabling C# 9+ `init` / `record` on netstandard2.1 with zero external NuGet dependencies.
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit
    {
    }
}
