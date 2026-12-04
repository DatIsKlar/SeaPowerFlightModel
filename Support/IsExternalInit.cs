// `init` accessors only need System.Runtime.CompilerServices.IsExternalInit to exist. netstandard2.1 (targeted so
// one DLL serves both game branches) does not ship it. Declaring it here is the documented workaround and costs
// nothing at runtime. It lets FlightTime.SolveInput use an object initializer.
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}
