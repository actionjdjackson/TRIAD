using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Triad.Language;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using Triad.Tir;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains m1 d above heap source differential behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1DAboveHeapSourceDifferentialTests
{
    /// <summary>Verifies generated source oracle matches interpreter and expanded v5 for both array profiles behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void GeneratedSourceOracleMatchesInterpreterAndExpandedV5ForBothArrayProfiles()
    {
        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "m1d-v1-source_workloads.json")));
        var scenarios = fixture.RootElement.GetProperty("scenarios").EnumerateArray().ToArray();
        Assert.HasCount(66, scenarios);
        int operations = 0;
        int expandedV5Unsupported = 0;
        foreach (var scenario in scenarios)
        {
            string sourceTemplate = scenario.GetProperty("source_template").GetString()!;
            string profile = scenario.GetProperty("profile").GetString()!;
            bool identityProfile = profile == "identity";
            foreach (var output in scenario.GetProperty("outputs").EnumerateArray())
            {
                string source = sourceTemplate
                    .Replace("__RESULT_TYPE__", output.GetProperty("return_type").GetString()!,
                        StringComparison.Ordinal)
                    .Replace("__OUTPUT__", output.GetProperty("expression").GetString()!,
                        StringComparison.Ordinal);
                var compilation = identityProfile
                    ? TriadCompiler.CompileWithArrayIdentities(source)
                    : TriadCompiler.Compile(source);
                var program = compilation.Validated;
                var expected = output.GetProperty("expected");
                string context = $"{scenario.GetProperty("name").GetString()} " +
                    $"{output.GetProperty("expression").GetString()}";
                var interpreted = new TirInterpreter().Run(program);
                AssertExpected(interpreted, expected, $"{context} interpreter");

                TernaryVmArtifact artifact;
                try
                {
                    artifact = TernaryVmBackend.Compile(program, expandedV5: true,
                        enableAdaptivePush: true,
                        enableStringServices: true,
                        enableStringOwnership: true,
                        enableStringArrays: true,
                        enableStringArrayBulkMutation: true,
                        enableStringArrayIdentities: true,
                        expandedStringLastUse: true);
                }
                catch (NotSupportedException exception) when (
                    exception.Message == "Expanded v5 wide subtraction requires a managed string-array length.")
                {
                    Assert.AreEqual("default", profile, context);
                    expandedV5Unsupported++;
                    continue;
                }
                var vm = new ExpandedVmMachine(
                    TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image)),
                    enableAdaptivePush: true,
                    enableStringServices: true,
                    enableStringOwnership: true,
                    enableStringArrays: true,
                    enableStringArrayBulkMutation: true,
                    enableStringArrayIdentities: true);
                Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1_000_000),
                    $"{context}: {vm.Trap}");
                AssertVmExpected(vm.Snapshot().Registers[0],
                    output.GetProperty("return_type").GetString()!, expected,
                    $"{context} expanded-v5");
                Assert.AreEqual(0, vm.Heap.LiveCount, $"{context} live allocations");
                Assert.AreEqual(0, vm.Heap.LiveWords, $"{context} live words");
                vm.Heap.ValidateAllocationInvariants();
            }
            operations += scenario.GetProperty("operations").GetArrayLength();
        }
        Assert.AreEqual(660, operations);
        Assert.AreEqual(320, expandedV5Unsupported,
            "Default-profile primitive-array bulk pop emits a wide length subtraction that expanded v5 rejects.");
    }
    /// <summary>Verifies generated source oracle matches native aot for both array profiles behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    [TestCategory("NativeAOT")]
    public void GeneratedSourceOracleMatchesNativeAotForBothArrayProfiles()
    {
        if (!OperatingSystem.IsMacOS() ||
            RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.Arm64)
            Assert.Inconclusive("NativeAOT integration requires an ARM64 macOS .NET 10 SDK.");

        using var fixture = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "m1d-v1-source_workloads.json")));
        var scenarios = fixture.RootElement.GetProperty("scenarios").EnumerateArray().ToArray();
        foreach (string profile in new[] { "default", "identity" })
        {
            var profileScenarios = scenarios.Where(item =>
                item.GetProperty("profile").GetString() == profile).ToArray();
            Assert.HasCount(33, profileScenarios, $"{profile} scenario count");
            var source = new System.Text.StringBuilder("func main() -> bool {\n");
            var checks = new List<string>();
            var scenarioChecks = new List<string>();
            int scenarioIndex = 0;
            foreach (var scenario in profileScenarios)
            {
                string template = scenario.GetProperty("source_template").GetString()!;
                int bodyStart = template.IndexOf('\n') + 1;
                int bodyEnd = template.IndexOf("    return __OUTPUT__;", bodyStart,
                    StringComparison.Ordinal);
                Assert.IsTrue(bodyStart > 0 && bodyEnd > bodyStart,
                    scenario.GetProperty("name").GetString());
                string body = template[bodyStart..bodyEnd];
                string prefix = $"case{scenarioIndex}_";
                foreach (string name in SourceLocals)
                    body = Regex.Replace(body, $@"\b{Regex.Escape(name)}\b", prefix + name);
                source.Append(body);

                var localChecks = new List<string>();
                foreach (var output in scenario.GetProperty("outputs").EnumerateArray())
                {
                    string expression = output.GetProperty("expression").GetString()!;
                    foreach (string name in SourceLocals)
                        expression = Regex.Replace(expression,
                            $@"\b{Regex.Escape(name)}\b", prefix + name);
                    string check = $"({expression} == {output.GetProperty("expected_literal").GetString()})";
                    checks.Add(check);
                    localChecks.Add(check);
                }
                string scenarioCheck = $"scenario_check_{scenarioIndex}";
                source.Append("    let ").Append(scenarioCheck).Append(": bool = ")
                    .Append(string.Join(" && ", localChecks)).Append(";\n");
                scenarioChecks.Add(scenarioCheck);
                scenarioIndex++;
            }
            Assert.HasCount(330, checks, $"{profile} scalar observation count");
            source.Append("    return ");
            source.Append(string.Join(" && ", scenarioChecks));
            source.Append(";\n}\n");

            var program = profile == "identity"
                ? TriadCompiler.CompileWithArrayIdentities(source.ToString()).Validated
                : TriadCompiler.Compile(source.ToString()).Validated;
            Assert.AreEqual(BigInteger.One, new TirInterpreter().Run(program).Number,
                $"{profile} NativeAOT combined oracle in interpreter");

            string directory = Path.Combine(Path.GetTempPath(),
                $"triad-m1d-v1-aot-{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            try
            {
                string executable = Path.Combine(directory, "native-oracle");
                NativeAotBackend.Build(program, executable);
                var start = new ProcessStartInfo(executable)
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                };
                using var process = Process.Start(start) ??
                    throw new IOException("Could not start generated NativeAOT oracle.");
                Task<string> stdout = process.StandardOutput.ReadToEndAsync();
                Task<string> stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(300_000))
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit();
                    Assert.Fail($"{profile} NativeAOT oracle exceeded five minutes.");
                }
                Assert.AreEqual(0, process.ExitCode, $"{profile} NativeAOT stderr: {stderr.Result}");
                Assert.AreEqual("true : bool", stdout.Result.Trim(), $"{profile} NativeAOT output");
            }
            finally
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static readonly string[] SourceLocals =
        ["a", "alias", "saved", "incoming", "suffix", "sliced", "joined",
            "copied", "deep", "method_copy", "method_deep"];
    /// <summary>Verifies assert expected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="actual">The actual the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="message">The message the scenario value supplied by this test or contract helper.</param>
    
    private static void AssertExpected(TirValue actual, JsonElement expected, string message)
    {
        if (expected.ValueKind == JsonValueKind.Object &&
            expected.TryGetProperty("field_trits", out var fields))
        {
            Assert.AreEqual(TritNumber.Parse(fields.GetString()!),
                TernaryVmFloatCodec.EncodeReference(actual.Float!), message);
        }
        else if (expected.ValueKind == JsonValueKind.Object)
        {
            Assert.AreEqual(expected.GetProperty("text").GetString(), actual.Text, message);
        }
        else if (expected.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            Assert.AreEqual(expected.GetBoolean() ? BigInteger.One : BigInteger.Zero,
                actual.Number, message);
        }
        else
        {
            Assert.AreEqual(new BigInteger(expected.GetInt64()), actual.Number, message);
        }
    }
    /// <summary>Verifies assert vm expected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="actual">The actual the scenario value supplied by this test or contract helper.</param>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="message">The message the scenario value supplied by this test or contract helper.</param>
    
    private static void AssertVmExpected(TritNumber actual, string type,
        JsonElement expected, string message)
    {
        if (expected.ValueKind == JsonValueKind.Object &&
            expected.TryGetProperty("field_trits", out var fields))
        {
            Assert.AreEqual(TritNumber.Parse(fields.GetString()!), actual, message);
        }
        else if (expected.ValueKind == JsonValueKind.Object)
        {
            string text = expected.GetProperty("text").GetString()!;
            Assert.AreEqual(text, char.ConvertFromUtf32((int)ToInt64(actual)), message);
        }
        else if (type == "bool")
        {
            Assert.AreEqual(expected.GetBoolean() ? 1L : 0L, ToInt64(actual), message);
        }
        else
        {
            Assert.AreEqual(expected.GetInt64(), ToInt64(actual), message);
        }
    }
}
