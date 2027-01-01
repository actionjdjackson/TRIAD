using System.Numerics;
using System.Text;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm managed string array differential behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmManagedStringArrayDifferentialTests
{
    private static readonly int[] Seeds = [71202, 71203, 71204, 71205, 71206, 71207, 71208, 71209];
    private static readonly string[] Names = ["a", "b", "c", "saved"];
    private static readonly string[] Items = ["", "A", "B", "😀", "e\u0301", "\0", "AB"];
    private const int MaxLength = 12;
    private const string LengthCodes = "0123456789ABC";
    private const int OperationCount = 21;
    /// <summary>Verifies trace behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="seed">The seed the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    // Independent eager oracle: two mutable names alias exactly when they
    // point at the same List. There is no capacity, sharing of backing
    // storage, reference count, allocator, TIR or VM in this model.
    private static (string Source, int Checks) Trace(int seed)
    {
        var random = new Random(seed);
        var a = new List<string> { "A", "", "A" };
        List<string>[] state = [a, a, new() { "😀", "B" }, new(a)];
        var source = new StringBuilder("""
            func main() -> ti<12> {
                var a: [string] = ["A", "", "A"];
                var b: [string] = a;
                var c: [string] = ["😀", "B"];
                let saved: [string] = a;
                let lengths: string = "0123456789ABC";
                var failure: ti<12> = 0;
            """);
        source.AppendLine();
        int checks = 0;
        // Executes a local helper step used by the surrounding test scenario.
                string Item() => Items[random.Next(Items.Length)];
        // Executes a local helper step used by the surrounding test scenario.
                void Line(string statement) => source.AppendLine("    " + statement);
        // Executes a local helper step used by the surrounding test scenario.
                string Quote(string value) => TextLiterals.Quote(value);
        // Executes a local helper step used by the surrounding test scenario.
                void Expect(string condition)
        {
            // Use one common return to avoid duplicating conservative exit
            // cleanup at every check. Nonzero identifies the last mismatch.
            Line($"if {condition} {{ failure = {++checks}; }}");
        }
        // Executes a local helper step used by the surrounding test scenario.
                void Observe()
        {
            for (int i = 0; i < state.Length; i++)
            {
                string name = Names[i];
                var expected = state[i];
                Assert.IsLessThanOrEqualTo(MaxLength, expected.Count, $"Generator exceeded length bound: {seed}");
                // .count is ti<40> at source level. Indexing this lookup
                // string uses an admitted word-bounded count, and compares
                // exact lengths without adding general wide comparisons.
                Expect($"lengths[{name}.count] != '{LengthCodes[expected.Count]}'");
                for (int index = 0; index < expected.Count; index++)
                    Expect($"{name}[{index}] != {Quote(expected[index])}");
            }
        }
        // Executes a local helper step used by the surrounding test scenario.
                void Push(int i, string item)
        {
            Line($"{Names[i]}.push({Quote(item)});");
            state[i].Add(item);
        }
        // Executes a local helper step used by the surrounding test scenario.
                void EnsureNonempty(int i)
        {
            if (state[i].Count == 0) Push(i, Item());
        }
        // Executes a local helper step used by the surrounding test scenario.
                void Reset(int i)
        {
            Line($"{Names[i]} = [];");
            state[i] = [];
        }
        // Executes a local helper step used by the surrounding test scenario.
                void FitAppend(int i, int j)
        {
            if (state[i].Count + state[j].Count > MaxLength) Reset(i);
        }
        // Executes a local helper step used by the surrounding test scenario.
                void Slice(int i, int j, int start, int count, string expression)
        {
            var result = state[j].GetRange(start, count);
            Line($"{Names[i]} = {expression};");
            state[i] = result;
        }

        Observe();
        int[] operations = Enumerable.Range(0, OperationCount).ToArray();
        // A permutation exercises every operation once in each trace.
        for (int i = operations.Length - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            (operations[i], operations[j]) = (operations[j], operations[i]);
        }
        foreach (int op in operations)
        {
            int i = random.Next(3), j = random.Next(3);
            string dst = Names[i], src = Names[j];
            Line($"// operation {op}, {dst}, {src}");
            switch (op)
            {
                case 0: // Shared mutable rebinding.
                    Line($"{dst} = {src};");
                    state[i] = state[j];
                    break;
                case 1:
                case 2:
                case 3:
                    string assignment = op == 1 ? "~=" : op == 2 ? ":=" : "::=";
                    Line($"{dst} {assignment} {src};");
                    state[i] = new(state[j]);
                    break;
                case 4:
                    string value = Item();
                    Line($"{dst} = [{Quote(value)}];");
                    state[i] = [value];
                    break;
                case 5:
                    EnsureNonempty(i);
                    int slot = random.Next(state[i].Count);
                    string replacement = Item();
                    Line($"{dst}[{slot}] = {Quote(replacement)};");
                    state[i][slot] = replacement;
                    break;
                case 6:
                    if (state[i].Count == MaxLength) Reset(i);
                    Push(i, Item());
                    break;
                case 7:
                case 8:
                    FitAppend(i, j);
                    // Capture the appended contents before mutating, also
                    // for self-append and append through another alias.
                    var appended = state[j].ToArray();
                    Line(op == 7 ? $"{dst} += {src};" : $"{dst}.push({src});");
                    state[i].AddRange(appended);
                    break;
                case 9:
                    EnsureNonempty(i);
                    string popped = state[i][^1];
                    state[i].RemoveAt(state[i].Count - 1);
                    Expect($"{dst}.pop() != {Quote(popped)}");
                    break;
                case 10:
                    int n = random.Next(state[j].Count + 1);
                    int first = state[j].Count - n;
                    var tail = state[j].GetRange(first, n);
                    state[j].RemoveRange(first, n);
                    Line($"{dst} = {src}.pop({n});");
                    state[i] = tail;
                    break;
                case 11:
                case 13:
                    int start = random.Next(state[j].Count + 1);
                    int end = random.Next(start, state[j].Count + 1);
                    Slice(i, j, start, end - start, op == 11
                        ? $"{src}.slice({start}, {end - start})" : $"{src}[{start}..<{end}]");
                    break;
                case 12:
                    EnsureNonempty(j);
                    int lower = random.Next(state[j].Count);
                    int upper = random.Next(lower, state[j].Count);
                    Slice(i, j, lower, upper - lower + 1, $"{src}[{lower}...{upper}]");
                    break;
                case 14:
                    int suffix = random.Next(state[j].Count + 1);
                    Slice(i, j, suffix, state[j].Count - suffix, $"{src}[{suffix}...]");
                    break;
                case 15:
                    EnsureNonempty(j);
                    int closed = random.Next(state[j].Count);
                    Slice(i, j, 0, closed + 1, $"{src}[...{closed}]");
                    break;
                case 16:
                    int exclusive = random.Next(state[j].Count + 1);
                    Slice(i, j, 0, exclusive, $"{src}[..<{exclusive}]");
                    break;
                case 17:
                    FitAppend(i, j);
                    var joined = new List<string>(state[i]);
                    joined.AddRange(state[j]);
                    Line($"{dst} = {dst} + {src};");
                    state[i] = joined;
                    break;
                case 18:
                case 19:
                    Line($"{dst} = {src}.{(op == 18 ? "copy" : "deepCopy")}();");
                    state[i] = new(state[j]);
                    break;
                case 20:
                    // A join forwards either a shared or independent binding.
                    bool alias = random.Next(2) == 0;
                    Line($"if {(alias ? "true" : "false")} {{ {dst} = {src}; }} else {{ {dst} ~= {src}; }}");
                    state[i] = alias ? state[j] : new(state[j]);
                    break;
                default:
                    throw new InvalidOperationException($"Unknown generated operation {op}.");
            }
            Observe();
        }
        Line("return failure;");
        source.AppendLine("}");
        return (source.ToString(), checks);
    }
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="identity">The identity the scenario value supplied by this test or contract helper.</param>
    /// <param name="lastUse">The last use the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Machine(ValidatedProgram p, bool identity, bool lastUse, bool profile)
    {
        var artifact = TernaryVmBackend.Compile(p, expandedV5: true, enableStringServices: true,
            enableStringOwnership: true, enableStringArrays: true, enableStringArrayIdentities: identity,
            enableAdaptivePush: true, enableStringArrayBulkMutation: true, expandedStringLastUse: lastUse);
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image));
        return new ExpandedVmMachine(image, profileGrowth: profile, enableStringServices: true,
            enableStringOwnership: true, enableStringArrays: true, enableStringArrayIdentities: identity,
            enableAdaptivePush: true, enableStringArrayBulkMutation: true);
    }
    /// <summary>Verifies differential generated traces match independent oracle behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DifferentialGeneratedTracesMatchIndependentOracle()
    {
        foreach (int seed in Seeds)
        {
            var (source, checks) = Trace(seed);
            var p = TirParser.ParseAndValidate(TriadCompiler.CompileWithStringArrayIdentities(source).TirText);
            var result = new TirInterpreter().Run(p);
            Assert.AreEqual(BigInteger.Zero, result.Number, $"Interpreter seed {seed}, observation {result.Number}/{checks}\n{source}");
            foreach (bool identity in new[] { false, true })
            foreach (bool lastUse in new[] { false, true })
            {
                // Exercise both instrumentation states across seeds without
                // doubling the matrix. D7E-4D is a separate measurement.
                bool profile = seed % 2 == 0;
                string context = $"Seed {seed}, identity={identity}, lastUse={lastUse}, profile={profile}";
                var vm = Machine(p, identity, lastUse, profile);
                Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1_000_000), $"{context}, trap={vm.Trap}\n{source}");
                long observed = ToInt64(vm.Snapshot().Registers[0]);
                Assert.AreEqual(0L, observed, $"{context}, observation {observed}/{checks}\n{source}");
                Assert.IsNull(vm.Trap, context);
                Assert.AreEqual(0, vm.Heap.LiveCount, context);
                Assert.AreEqual(0, vm.Heap.LiveWords, context);
                Assert.AreEqual(0, vm.Heap.MappedPages, context);
                Assert.AreEqual(0, vm.Heap.ResidentPages, context);
                Assert.AreEqual(vm.Layout.StackBase, vm.StackPointer, context);
                Assert.AreEqual(0, vm.Snapshot().StackFrames, context);
                vm.Heap.ValidateAllocationInvariants();
            }
        }
    }
    /// <summary>Verifies differential invalid bounds agree across profiles behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="operation">The operation the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow("let bad: string = a[-1];")]
    [DataRow("let bad: string = a[2];")]
    [DataRow("let bad: [string] = a.slice(1, 2);")]
    [DataRow("let bad: [string] = a.slice(0, -1);")]
    [DataRow("let bad: [string] = a[2...1];")]
    [DataRow("let bad: [string] = a[2..<1];")]
    [DataRow("let bad: [string] = a[...2];")]
    [DataRow("let bad: [string] = a[..<3];")]
    [DataRow("let bad: [string] = a[3...];")]
    [DataRow("a.pop(-1);")]
    [DataRow("b.pop(3);")]
    [DataRow("b.pop(); a[1] = \"X\";")]
    public void DifferentialInvalidBoundsAgreeAcrossProfiles(string operation)
    {
        string source = $$"""
            func main() -> ti<12> {
                var a: [string] = ["A", "B"];
                var b: [string] = a;
                let saved: [string] = a;
                {{operation}}
                return 0;
            }
            """;
        var p = TirParser.ParseAndValidate(TriadCompiler.CompileWithStringArrayIdentities(source).TirText);
        Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
            () => new TirInterpreter().Run(p)).Code, operation);
        foreach (bool identity in new[] { false, true })
        foreach (bool lastUse in new[] { false, true })
        {
            var vm = Machine(p, identity, lastUse, profile: true);
            string context = $"{operation}, identity={identity}, lastUse={lastUse}";
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(1_000_000), context);
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap, context);
            // A terminal trap retains state at failure. Do not require exit
            // reclamation here or conflate the two profiles' live storage.
            vm.Heap.ValidateAllocationInvariants();
        }
    }
}
