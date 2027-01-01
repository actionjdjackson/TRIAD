using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Float;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;
using Triad.Verification;

namespace Tir.Tests;
/// <summary>Contains complex native aot behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ComplexNativeAotTests
{
    /// <summary>Gets or sets the is mac arm64 value used by the surrounding test scenario.</summary>
        private static bool IsMacArm64 => OperatingSystem.IsMacOS() &&
        RuntimeInformation.ProcessArchitecture == global::System.Runtime.InteropServices.Architecture.Arm64;
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="executable">The executable the scenario value supplied by this test or contract helper.</param>
    /// <param name="directory">The directory the scenario value supplied by this test or contract helper.</param>
    /// <param name="args">The args the scenario values supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static (int Code, string Output) Run(string executable, string directory, params string[] args)
    {
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory, RedirectStandardOutput = true,
            RedirectStandardError = true, UseShellExecute = false
        };
        foreach (string arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(300_000))
        {
            process.Kill(true);
            process.WaitForExit();
            Assert.Fail("Generated complex program build or execution timed out.");
        }
        return (process.ExitCode, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
    }
    /// <summary>Gets or sets the dotnet value used by the surrounding test scenario.</summary>
    
    private static string Dotnet => Path.GetFullPath(Path.Combine(
        RuntimeEnvironment.GetRuntimeDirectory(), "..", "..", "..", "dotnet"));
    /// <summary>Verifies oracle batch behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="rows">The rows the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    // Each oracle row produces eleven independent comparisons. The inputs and
    // expected components come from the checked-in Python rational oracle,
    // not from the complex library or the TIR interpreter.
    private static ValidatedProgram OracleBatch(IEnumerable<string> rows)
    {
        var ops = new List<TirInstruction>();
        // Executes a local helper step used by the surrounding test scenario.
                string Name() => "v" + ops.Count;
        foreach (string row in rows)
        {
            var fields = row.Split('\t');
            var type = fields[0] == "18" ? TirType.Complex : TirType.ComplexP;
            var component = type.Component;
            var mode = Enum.Parse<TieMode>(fields[1]);
            // Executes a local helper step used by the surrounding test scenario.
                        string Constant(string encoded)
            {
                string name = Name();
                if (encoded is "+inf" or "-inf" or "nan")
                    ops.Add(new FloatSpecialOp(name, component, encoded switch
                    {
                        "+inf" => FloatKind.PositiveInfinity, "-inf" => FloatKind.NegativeInfinity,
                        _ => FloatKind.NaN
                    }));
                else
                {
                    string[] pair = encoded.Split(':');
                    var value = TernaryFloat.Finite(component.FloatFormat,
                        BigInteger.Parse(pair[0], CultureInfo.InvariantCulture),
                        int.Parse(pair[1], CultureInfo.InvariantCulture));
                    ops.Add(new FloatConstOp(name, component, value.ToExactRational(), mode));
                }
                return name;
            }
            // Executes a local helper step used by the surrounding test scenario.
                        string Make(int i)
            {
                string real = Constant(fields[i]), imag = Constant(fields[i + 1]), name = Name();
                ops.Add(new ComplexOp(name, type, ComplexKind.Make, real, imag));
                return name;
            }
            string z = Make(2), w = Make(4);
            int index = 6;
            // Executes a local helper step used by the surrounding test scenario.
                        void Check(string actual)
            {
                string expected = fields[index++];
                string check;
                if (expected == "nan")
                {
                    check = Name();
                    ops.Add(new FloatClassOp(check, FloatClass.NaN, actual));
                }
                else
                {
                    string constant = Constant(expected);
                    check = Name();
                    ops.Add(new FloatCompareOp(check, FloatPredicate.Equal, actual, constant));
                }
                ops.Add(new PrintOp(check));
            }
            foreach (var kind in new[] { ComplexKind.Add, ComplexKind.Sub, ComplexKind.Mul,
                ComplexKind.Div, ComplexKind.Abs2, ComplexKind.Conj })
            {
                string r = Name();
                ops.Add(new ComplexOp(r, kind == ComplexKind.Abs2 ? component : type, kind, z,
                    kind is ComplexKind.Abs2 or ComplexKind.Conj ? null : w,
                    kind == ComplexKind.Conj ? TieMode.EvenRank : mode));
                if (kind == ComplexKind.Abs2) Check(r);
                else foreach (var projection in new[] { ComplexKind.Real, ComplexKind.Imag })
                {
                    string part = Name();
                    ops.Add(new ComplexOp(part, component, projection, r));
                    Check(part);
                }
            }
            Assert.AreEqual(fields.Length, index);
        }
        return TirValidator.Validate(new TirProgram("entry", TirType.Void,
            new Dictionary<string, TirBlock> { ["entry"] = new([], ops, new ReturnVoid()) }));
    }
    /// <summary>Verifies mac build routes complex programs and preserves typed entry diagnostics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    [TestCategory("NativeAOT")]
    public void MacBuildRoutesComplexProgramsAndPreservesTypedEntryDiagnostics()
    {
        if (!IsMacArm64)
            Assert.Inconclusive("NativeAOT integration requires an ARM64 macOS .NET 10 SDK.");
        string dir = Path.Combine(Path.GetTempPath(), "triad-complex-entry-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string executable = Path.Combine(dir, "complex");
            var plain = TriadCompiler.Compile("return (3 + 4i) * 1i").Validated;
            MacOSArm64Backend.Build(plain, executable);
            var result = Run(executable, dir);
            Assert.AreEqual(0, result.Code, result.Output);
            Assert.AreEqual("-4 + 3i : complex" + Environment.NewLine, result.Output);

            var typed = TriadCompiler.Compile("func main(x: floatp) -> complexp { return complexp(x, 2) * 1i; }").Validated;
            MacOSArm64Backend.Build(typed, executable, withEntry: true);
            result = Run(executable, dir, "3");
            Assert.AreEqual(0, result.Code, result.Output);
            Assert.AreEqual("-2 + 3i : complexp" + Environment.NewLine, result.Output);
            result = Run(executable, dir, "bad");
            Assert.AreEqual(16, result.Code, result.Output);
            StringAssert.Contains(result.Output, "ArgumentParse:");
        }
        finally { Directory.Delete(dir, true); }
    }
    /// <summary>Verifies exported complex code matches oracle and interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExportedComplexCodeMatchesOracleAndInterpreter()
    {
        // Compile exported sources on every .NET SDK host. On the supported
        // Apple Silicon target, publish and execute the actual NativeAOT image.
        string dir = Path.Combine(Path.GetTempPath(), "triad-complex-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cases = new List<(ValidatedProgram Program, int Steps, string Expected, bool Typed)>();
            var hostLimits = new Dictionary<int, (long Cells, long Allocations)>();
            // Executes a local helper step used by the surrounding test scenario.
                        void AddSource(string source, int steps = 100_000) =>
                AddProgram(TriadCompiler.Compile(source).Validated, steps);
            // Executes a local helper step used by the surrounding test scenario.
                        void AddProgram(ValidatedProgram program, int steps = 100_000)
            {
                using var output = new StringWriter();
                string result;
                try { result = new TirInterpreter().Run(program, steps, output: output).ToString(); }
                catch (ExecutionLimitExceededException) { result = "trap:budget"; }
                catch (MemoryTrapException e) { result = "trap:" + e.Code; }
                cases.Add((program, steps, output + "=>" + result, false));
            }
            string[] rows = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "complex-oracle.tsv"));
            Assert.HasCount(172, rows);
            // Single-row batch uses inline TirValue locals; the larger batches
            // exercise RuntimeValue fallback and complex projections.
            foreach (var batch in rows.Take(1).Chunk(1).Concat(rows.Skip(1).Chunk(8)))
                cases.Add((OracleBatch(batch), 100_000,
                    string.Concat(Enumerable.Repeat("true" + Environment.NewLine, batch.Length * 11)) + "=>void", false));

            foreach (string type in new[] { "complex", "complexp" })
            {
                string f = type == "complex" ? "float" : "floatp";
                AddSource($$"""
                    func tap(x: {{f}}) -> {{f}} { print(x); return x }
                    func main() -> {{type}} {
                        var z: {{type}} = {{type}}(tap(3), tap(4))
                        let w: {{type}} = 1 - 2i
                        print(z == w)
                        print(z != w)
                        print(z.conjugate())
                        print(z.absSquared())
                        for i in 1...3 { z = z * w + 1i }
                        return -z / w
                    }
                    """);
                AddSource($$"""
                    @rounding(nearestTiesTowardZero)
                    func main() -> {{type}} {
                        let z: {{type}} = {{type}}({{f}}.infinity, 2)
                        let bad = z / 0
                        print(IsNaN(bad.imag))
                        print(bad != bad)
                        print(z / {{type}}({{f}}.nan, 0))
                        return (1 + 2i) / z
                    }
                    """);
            }
            foreach (var (_, compilation) in ComplexArrayTests.SourceCases())
                AddProgram(compilation.Validated);
            foreach (string type in new[] { "complex", "complexp" })
            {
                AddProgram(ComplexArrayTests.Operations(type));
                AddProgram(TirParser.ParseAndValidate($"func @f() -> void {{ entry: %n: ti<12> = const 1 %a: buf<{type}> = mem.alloc %n %v: {type} = mem.load %a, %n ret }}"));
                AddProgram(TirParser.ParseAndValidate($"func @f() -> {type} {{ entry: %n: ti<12> = const 1 %z: ti<12> = const 0 %a: buf<{type}> = mem.alloc %n %v: {type} = mem.load %a, %z ret %v }}"), 4);
            }
            foreach (var fixture in ComplexArrayAcceptanceCases.All())
                cases.Add((fixture.Compile().Validated, 100_000, "=>" + fixture.ExpectedText, false));
            foreach (var limits in ComplexArrayAcceptanceCases.HostLimits())
            {
                hostLimits.Add(cases.Count, (limits.Cells, limits.Allocations));
                cases.Add((limits.Program, limits.Steps, "=>" + limits.Expected, false));
            }
            var select = TirParser.ParseAndValidate("""
                func @f() -> complexp {
                entry: %a: tf<21,6> = fconst 1, 1, evenrank
                %b: tf<21,6> = fconst 2, 1, evenrank
                %x: complexp = cx.make %a, %b
                %y: complexp = cx.make %b, %a
                %s: trit = const -1
                %r: complexp = tselect3 %s, %x, %y, %y
                ret %r
                }
                """);
            cases.Add((select, 100_000, "=>1 + 2i : complexp", false));

            var exact = TirParser.ParseAndValidate("""
                func @f() -> complex {
                entry: %x: tf<18,9> = fconst 1, 1, evenrank
                %z: complex = cx.make %x, %x
                %a: complex = cx.mul %z, %z, evenrank
                ret %a
                }
                """);
            cases.Add((exact, 4, "=>0 + 2i : complex", false));
            cases.Add((exact, 3, "=>trap:budget", false));

            var typed = TriadCompiler.Compile("func main(x: float) -> complex { return complex(x, 2) * 1i; }").Validated;
            cases.Add((typed, 100_000, "=>-2 + 3i : complex", true));
            Assert.ThrowsExactly<NotSupportedException>(() => NativeAotBackend.EmitCSharp(typed));
            Assert.ThrowsExactly<TirValidationException>(() => TirParser.ParseAndValidate(
                "func @f(%z: complex) -> complex { entry: ret %z }"));

            NativeAotBackend.WriteProject(cases[0].Program, dir, withEntry: true);
            Assert.IsTrue(File.Exists(Path.Combine(dir, "ComplexExecution.cs")));
            Assert.IsTrue(File.Exists(Path.Combine(dir, "TernaryComplex.cs")));
            var source = new StringBuilder();
            var calls = new StringBuilder();
            for (int i = 0; i < cases.Count; i++)
            {
                var c = cases[i];
                var limits = hostLimits.GetValueOrDefault(i, (1_000_000L, 10_000L));
                source.AppendLine($"namespace Case{i} {{ {NativeAotBackend.EmitCSharp(c.Program, c.Steps, limits.Item1, limits.Item2, withEntry: c.Typed)} }}");
                string call = c.Typed
                    ? $"() => Case{i}.NativeProgram.Run(new[] {{ EntryArgument.FromValue(TirValue.FromFloat(TirType.Tf(18,9), FloatRounder.Round(new Rational(3,1), TirType.Tf(18,9).FloatFormat, TieMode.EvenRank))) }})"
                    : $"Case{i}.NativeProgram.Run";
                calls.AppendLine($"Check({i}, {call}, {JsonSerializer.Serialize(c.Expected)});");
            }
            File.WriteAllText(Path.Combine(dir, "Program.cs"), source.ToString());
            File.WriteAllText(Path.Combine(dir, "Checks.cs"), """
                using System; using Triad.Tir; using Triad.Float;
                internal static class Checks {
                    private static void Check(int n, Func<TirValue> run, string expected) {
                        for (int repeat=0; repeat<2; repeat++) {
                            using var printed = new System.IO.StringWriter();
                            var original = Console.Out; Console.SetOut(printed);
                            string actual;
                            try {
                                try { actual = run().ToString(); }
                                catch (ExecutionLimitExceededException) { actual = "trap:budget"; }
                                catch (MemoryTrapException e) { actual = "trap:" + e.Code; }
                            }
                            finally { Console.SetOut(original); }
                            actual = printed.ToString() + "=>" + actual;
                            if (actual != expected) throw new Exception($"Case {n}: expected {expected}, got {actual}");
                        }
                    }
                    public static int Main() {
                """ + calls + $"Console.WriteLine(\"Passed {cases.Count} complex cases twice\"); return 0; }} }}");
            string projectPath = Path.Combine(dir, "Native.csproj");
            var project = XDocument.Load(projectPath);
            project.Root!.Elements("PropertyGroup").Last().Add(new XElement("StartupObject", "Checks"));
            project.Save(projectPath);

            (int Code, string Output) build, result;
            if (IsMacArm64)
            {
                build = Run(Dotnet, dir, "publish", "Native.csproj", "-c", "Release", "-m:1",
                    "--disable-build-servers", "-o", "publish");
                Assert.AreEqual(0, build.Code, build.Output);
                result = Run(Path.Combine(dir, "publish", "triad-native"), dir);
            }
            else
            {
                build = Run(Dotnet, dir, "build", "Native.csproj", "-c", "Release", "-m:1",
                    "--disable-build-servers", "-p:PublishAot=false", "-p:RuntimeIdentifier=" + RuntimeInformation.RuntimeIdentifier,
                    "-p:SelfContained=false", "-p:UseAppHost=false", "-o", "managed");
                Assert.AreEqual(0, build.Code, build.Output);
                result = Run(Dotnet, dir, Path.Combine(dir, "managed", "triad-native.dll"));
            }
            Assert.AreEqual(0, result.Code, result.Output);
            StringAssert.Contains(result.Output, $"Passed {cases.Count} complex cases twice");
            Console.WriteLine((IsMacArm64 ? "NativeAOT: " : "Managed exported C# (not NativeAOT): ") + result.Output);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
