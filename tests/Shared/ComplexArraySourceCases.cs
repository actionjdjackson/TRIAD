using Triad.Language;

namespace Triad.Verification;
/// <summary>Contains complex array source cases behavior and validates the documented test or verification contract.</summary>

// Source corpus shared by the host and guest compiler tests.
internal static class ComplexArraySourceCases
{
    /// <summary>Verifies all behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static IEnumerable<(string Name, Compilation Compilation)> All()
    {
        foreach (string type in new[] { "complex", "complexp" })
        {
            yield return ($"{type} default copies", TriadCompiler.Compile($$"""
                var a: [{{type}}] = [1 + 2i, 3 - 4i]
                var b: [{{type}}] = a
                b[0] = 9i
                var c: [{{type}}] := a
                var d: [{{type}}] ::= a
                var e: [{{type}}] = a.deepCopy()
                c[1] = 7i
                d[0] = 8i
                e[0] = 6i
                var joined: [{{type}}] = a.slice(0, 1) + b[1...]
                joined.push(5 - 6i)
                joined.push(a)
                let suffix: [{{type}}] = joined.pop(2)
                let last: {{type}} = joined.pop()
                return a[0] == 1 + 2i && a[1] == 3 - 4i && b[0] == 9i && c[1] == 7i && d[0] == 8i && e[0] == 6i && suffix[0] == a[0] && suffix[1] == a[1] && last == 5 - 6i && joined.count == 2
                """));

            yield return ($"{type} identity profile", TriadCompiler.CompileWithArrayIdentities($$"""
                var a: [{{type}}] = [1 + 2i, 3 - 4i]
                var alias: [{{type}}] = a
                let immutable: [{{type}}] = a
                var snapshot: [{{type}}] ~= a
                var copy: [{{type}}] = a.copy()
                alias[0] = 8i
                alias.push(5 + 6i)
                alias.push(alias)
                let suffix: [{{type}}] = a.pop(3)
                let last: {{type}} = alias.pop()
                return a.count == 2 && alias.count == 2 && a[0] == 8i && last == 5 + 6i && suffix[0] == 8i && suffix[2] == last && immutable[0] == 1 + 2i && snapshot[0] == 1 + 2i && copy[0] == 1 + 2i
                """));

            const string functionTemplate = """
                func change(a: [TYPE]) -> [TYPE] {
                    var b: [TYPE] = a
                    b[0] = 9 + 8i
                    b.push(7i)
                    return b
                }
                func main() -> bool {
                    var a: [TYPE] = [1i, 2i]
                    var b: [TYPE] = change(a)
                    var seen: TYPE = 0
                    for cell in a {
                        a[1] = 4i
                        seen = seen + cell
                    }
                    if b.count == 3 { b[1] = a[0].conjugate() }
                    return seen == 3i && a[0] == 1i && a[1] == 4i && b[0] == 9 + 8i && b[1] == -1i && b[2] == 7i
                }
                """;
            foreach (bool identity in new[] { false, true })
            {
                string source = functionTemplate.Replace("TYPE", type, StringComparison.Ordinal);
                yield return ($"{type} boundaries identity={identity}",
                    identity ? TriadCompiler.CompileWithArrayIdentities(source) : TriadCompiler.Compile(source));
            }

            string component = type == "complex" ? "float" : "floatp";
            yield return ($"{type} exceptional elements", TriadCompiler.Compile($$"""
                var a: [{{type}}] = [{{type}}({{component}}.nan, {{component}}.infinity), {{type}}(-{{component}}.infinity, 0)]
                var b: [{{type}}] = a.copy()
                a[0] = 0
                b.push(b)
                let tail: [{{type}}] = b.pop(2)
                return a[0] == 0 && IsNaN(tail[0].real) && tail[0].imag == {{component}}.infinity && tail[1].real == -{{component}}.infinity && tail[1].imag == 0 && b.count == 2
                """));

            string growth = $$"""
                var a: [{{type}}] = []
                a.push(2i)
                a.push(3 + 4i)
                let z: {{type}} = a.pop()
                return a.count == 1 && a[0] == 2i && z == 3 + 4i
                """;
            yield return ($"{type} adaptive", TriadCompiler.CompileWithAdaptivePush(growth));
            foreach (var policy in Enum.GetValues<ArrayGrowthPolicy>())
                yield return ($"{type} growing {policy}", TriadCompiler.CompileWithGrowingPush(growth, policy));
        }
    }

}
