// Grant the reference tests and VM backend access to internal TIR implementation
// details without exposing those details as public APIs.
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("TIR.Tests")]

[assembly: InternalsVisibleTo("TernaryVm.Backend")]
