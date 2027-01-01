using System.Numerics;
using Triad.Float;
using Triad.Language;
using Triad.TernaryAlu;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm scalar float behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmScalarFloatTests
{
    private static readonly FloatFormat[] Formats = [new(21, 6), new(18, 9)];
    /// <summary>Verifies suffix behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="f">The f the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Suffix(FloatFormat f) => f.P == 18 ? ".R" : "";
    /// <summary>Verifies f behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="f">The f the scenario value supplied by this test or contract helper.</param>
    /// <param name="n">The n the scenario value supplied by this test or contract helper.</param>
    /// <param name="d">The d the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryFloat F(FloatFormat f, long n, long d = 1) =>
        FloatRounder.Round(new(n, d), f, TieMode.EvenRank);
    /// <summary>Verifies packed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="f">The f the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static BigInteger Packed(TernaryFloat f) =>
        f.Exponent * BigInteger.Pow(3, f.Format.P) + f.Significand;
    /// <summary>Verifies values behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="f">The f the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryFloat[] Values(FloatFormat f) =>
        [F(f, 0), F(f, 1, 3), F(f, -7, 2), TernaryFloat.Finite(f, 1, f.Emin),
         TernaryFloat.Finite(f, f.H, f.Emax), TernaryFloat.NaN(f),
         TernaryFloat.PositiveInfinity(f), TernaryFloat.NegativeInfinity(f)];
    /// <summary>Verifies image behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="version">The version the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TernaryVmImage Image(string source, int version) =>
        TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(new TernaryVmAssembler().Assemble(source, version)));
    /// <summary>Verifies match behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="trap">The trap the scenario value supplied by this test or contract helper.</param>
    
    private static void Match(string source, BigInteger expected, TernaryVmTrap? trap = null)
    {
        var image = Image(source, 5);
        var expanded = new ExpandedVmMachine(image);
        var legacy = new TernaryVmMachine(Image(source, 4)).Run(1000);
        var stop = expanded.Run(1000);
        var snapshot = expanded.Snapshot();
        Assert.AreEqual(trap is null ? TernaryVmStopReason.Halted : TernaryVmStopReason.Trapped, stop);
        Assert.AreEqual(trap, snapshot.Trap);
        Assert.AreEqual(legacy.StopReason, stop);
        Assert.AreEqual(legacy.Snapshot.Trap, snapshot.Trap);
        Assert.AreEqual(legacy.Snapshot.ProgramCounter, snapshot.ProgramCounter);
        Assert.AreEqual(legacy.Snapshot.MachineSteps, snapshot.MachineSteps);
        CollectionAssert.AreEqual(legacy.Snapshot.Registers.ToArray(), snapshot.Registers.ToArray());
        Assert.AreEqual(expected, new BigInteger(TernaryVmInteger.ToInt64(snapshot.Registers[0])));
        Assert.AreEqual(legacy.FloatMetrics, expanded.FloatMetrics);
        Assert.IsNull(snapshot.UnsupportedOpcode);
        Assert.IsNull(snapshot.AccessFault);
        Assert.AreEqual(snapshot.Layout.StackBase, snapshot.StackPointer);
        Assert.AreEqual(0, snapshot.StackFrames + snapshot.HeapFrames);
    }
    /// <summary>Verifies arithmetic uses existing canonical words and both tie policies behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ArithmeticUsesExistingCanonicalWordsAndBothTiePolicies()
    {
        int count = 0;
        foreach (var f in Formats)
        foreach (var a in Values(f))
        foreach (var b in Values(f))
        foreach (var mode in Enum.GetValues<TieMode>())
        foreach (string operation in new[] { "FADD", "FSUB", "FMUL", "FDIV" })
        {
            var expected = operation switch
            {
                "FADD" => FloatArithmetic.Add(a, b, mode),
                "FSUB" => FloatArithmetic.Subtract(a, b, mode),
                "FMUL" => FloatArithmetic.Multiply(a, b, mode),
                _ => FloatArithmetic.Divide(a, b, mode)
            };
            // Alternate destination aliasing; MOV copies the final canonical word.
            int dest = count++ % 2 + 1;
            Match($"LI r1, {Packed(a)}\nLI r2, {Packed(b)}\n{operation}{Suffix(f)} r{dest}, r1, r2, {mode}\nMOV r0, r{dest}\nHALT",
                Packed(expected));
        }
        Assert.AreEqual(1024, count);
    }
    /// <summary>Verifies classification comparison and negation preserve special semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ClassificationComparisonAndNegationPreserveSpecialSemantics()
    {
        foreach (var f in Formats)
        foreach (var a in Values(f))
        {
            var s = Suffix(f);
            var prefix = $"LI r1, {Packed(a)}\n";
            var negated = a.Kind switch
            {
                FloatKind.NaN => TernaryFloat.NaN(f),
                FloatKind.PositiveInfinity => TernaryFloat.NegativeInfinity(f),
                FloatKind.NegativeInfinity => TernaryFloat.PositiveInfinity(f),
                _ => TernaryFloat.Finite(f, -a.Significand, a.Exponent)
            };
            Match(prefix + $"FNEG{s} r0, r1\nHALT", Packed(negated));
            Match(prefix + $"FCHK{s} r1\nMOV r0, r1\nHALT", Packed(a));
            foreach (var (kind, yes) in new[] {
                ("nan", a.Kind == FloatKind.NaN), ("infinity", a.Kind is FloatKind.PositiveInfinity or FloatKind.NegativeInfinity),
                ("finite", a.Kind == FloatKind.Finite), ("zero", a.IsZero), ("normal", a.IsNormal), ("subnormal", a.IsSubnormal) })
                Match(prefix + $"FCLASS{s} r0, r1, {kind}\nHALT", yes ? 1 : 0);
            Match(prefix + $"FCMP{s} r0, r1, r1, equal\nHALT", a.Kind == FloatKind.NaN ? 0 : 1);
            Match(prefix + $"FCMP{s} r0, r1, r1, unordered\nHALT", a.Kind == FloatKind.NaN ? 1 : 0);
            Match(prefix + $"FCMP{s} r0, r1, r1, less\nHALT", 0);
        }
    }
    /// <summary>Verifies integer and cross format conversions match exact reference behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IntegerAndCrossFormatConversionsMatchExactReference()
    {
        foreach (var f in Formats)
        foreach (var mode in Enum.GetValues<TieMode>())
        {
            foreach (long n in new[] { -3_812_798_742_493L, -7L, 0L, 7L, 3_812_798_742_493L })
                Match($"LI r0, {n}\nITOF{Suffix(f)} r0, r0, {mode}\nHALT",
                    Packed(FloatRounder.Round(Rational.FromInteger(n), f, mode)));
            var other = Formats.Single(format => format != f);
            foreach (var a in Values(other))
            {
                var expected = a.Kind switch
                {
                    FloatKind.NaN => TernaryFloat.NaN(f),
                    FloatKind.PositiveInfinity => TernaryFloat.PositiveInfinity(f),
                    FloatKind.NegativeInfinity => TernaryFloat.NegativeInfinity(f),
                    _ => FloatRounder.Round(a.ToExactRational(), f, mode)
                };
                Match($"LI r0, {Packed(a)}\nFCVT{Suffix(f)} r0, r0, {mode}\nHALT", Packed(expected));
            }
            foreach (var a in new[] { F(f, 0), F(f, -7, 2), F(f, 7, 2), TernaryFloat.Finite(f, 1, f.Emin) })
            {
                var q = a.ToExactRational();
                Match($"LI r0, {Packed(a)}\nFTOI{Suffix(f)} r0, r0\nHALT", q.Numerator / q.Denominator);
            }
        }
    }
    /// <summary>Verifies float faults are atomic and terminal steps are inert behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FloatFaultsAreAtomicAndTerminalStepsAreInert()
    {
        foreach (var f in Formats)
        {
            var s = Suffix(f);
            var zero = Packed(F(f, 0));
            var nan = Packed(TernaryFloat.NaN(f));
            var max = Packed(TernaryFloat.Finite(f, f.H, f.Emax));
            foreach (var (a, b, instruction, expected) in new[] {
                (BigInteger.Zero, zero, $"FADD{s} r0, r0, r1, EvenRank", TernaryVmTrap.InvalidFloatEncoding),
                (nan, BigInteger.Zero, $"FADD{s} r1, r0, r1, EvenRank", TernaryVmTrap.InvalidFloatEncoding),
                (BigInteger.Zero, zero, $"FCHK{s} r0", TernaryVmTrap.InvalidFloatEncoding),
                (nan, zero, $"FTOI{s} r0, r0", TernaryVmTrap.InvalidFloatConversion),
                (max, zero, $"FTOI{s} r0, r0", TernaryVmTrap.ArithmeticOverflow) })
            {
                string source = $"ADJSP -1\nLI r2, 123\nSTSP r2, 0\nLI r0, {a}\nLI r1, {b}\n{instruction}\nHALT";
                var image = Image(source, 5);
                int pc = image.Words.Count - 2;
                var vm = new ExpandedVmMachine(image);
                Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(pc));
                var before = vm.Snapshot();
                Assert.AreEqual(pc, before.ProgramCounter);
                Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(1));
                var after = vm.Snapshot();
                Assert.AreEqual(expected, after.Trap);
                Assert.AreEqual(before.ProgramCounter, after.ProgramCounter);
                Assert.AreEqual(before.StackPointer, after.StackPointer);
                Assert.AreEqual(before.StackFrames, after.StackFrames);
                Assert.AreEqual(before.StackPages, after.StackPages);
                Assert.AreEqual(before.HeapFrames, after.HeapFrames);
                Assert.AreEqual(before.FreeFrames, after.FreeFrames);
                Assert.AreEqual(before.ReservedTableEntries, after.ReservedTableEntries);
                Assert.AreEqual(before.MachineSteps + 1, after.MachineSteps);
                CollectionAssert.AreEqual(before.Registers.ToArray(), after.Registers.ToArray());
                Assert.IsNull(after.UnsupportedOpcode);
                Assert.IsNull(after.AccessFault);
                var metrics = vm.FloatMetrics;
                vm.Step();
                Assert.AreEqual(after.MachineSteps, vm.MachineSteps);
                Assert.AreEqual(metrics, vm.FloatMetrics);
            }
        }
    }
    /// <summary>Verifies compare behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    
    private static void Compare(ValidatedProgram program, long budget = 1000)
    {
        TirValue? expected = null;
        TernaryVmTrap? trap = null;
        try { expected = new TirInterpreter().Run(program, budget); }
        catch (InvalidFloatConversionException) { trap = TernaryVmTrap.InvalidFloatConversion; }
        catch (OverflowException) { trap = TernaryVmTrap.ArithmeticOverflow; }
        catch (ExecutionLimitExceededException) { trap = TernaryVmTrap.TirInstructionLimit; }
        var artifact = TernaryVmBackend.Compile(program, budget, expandedV5: true);
        var old = TernaryVmBackend.Compile(program, budget);
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image));
        Assert.AreEqual(5, image.Version);
        Assert.AreEqual(old.Assembly, artifact.Assembly);
        CollectionAssert.AreEqual(old.Image.Words.ToArray(), image.Words.ToArray());
        Assert.AreEqual(old.Image.ResultFormat, image.ResultFormat);
        var legacy = new TernaryVmMachine(old.Image).Run(200_000);
        foreach (bool reclaim in new[] { false, true })
        {
            var compiled = reclaim ? TernaryVmBackend.Compile(program, budget, expandedV5: true,
                expandedStaticReclamation: true).Image : image;
            var vm = new ExpandedVmMachine(compiled);
            Assert.AreEqual(legacy.StopReason, vm.Run(200_000));
            var state = vm.Snapshot();
            Assert.AreEqual(trap, state.Trap);
            Assert.AreEqual(legacy.Snapshot.Trap, state.Trap);
            Assert.AreEqual(legacy.FloatMetrics, vm.FloatMetrics);
            Assert.IsNull(state.UnsupportedOpcode);
            Assert.IsNull(state.AccessFault);
            if (trap is null)
            {
                Assert.AreEqual(TernaryVmState.Halted, state.State);
                var value = expected!.Value;
                BigInteger wanted = value.Float is { } f ? Packed(f) : value.Number;
                Assert.AreEqual(wanted, new BigInteger(TernaryVmInteger.ToInt64(state.Registers[0])));
                Assert.AreEqual(value.Type.IsFloat
                    ? value.Type.Width == 18 ? TernaryVmResultFormat.F27Range : TernaryVmResultFormat.F27
                    : TernaryVmResultFormat.Raw, compiled.ResultFormat);
                Assert.AreEqual(state.Layout.StackBase, state.StackPointer);
                Assert.AreEqual(0, state.StackFrames + state.HeapFrames);
            }
        }
    }
    /// <summary>Verifies compiler float loops merges and budget match interpreter behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompilerFloatLoopsMergesAndBudgetMatchInterpreter()
    {
        foreach (string type in new[] { "float", "tf<21,6>" })
        {
            var program = TriadCompiler.Compile($$"""
                func main() -> {{type}} {
                    var a: {{type}} = 1.0 / 3.0;
                    var b: {{type}} = 2.0 / 3.0;
                    for (var i: ti<12> = 0; i < 12; i++) {
                        let old: {{type}} = a;
                        a = b;
                        b = old + 1.0;
                    }
                    if a > b { return a; }
                    return b;
                }
                """).Validated;
            Compare(program);
            Compare(program, 15);
        }
        foreach (string body in new[] {
            "func @f() -> tf<18,9> {entry: %a: tf<21,6> = fconst 1,3,evenrank %b: tf<18,9> = fconvert %a,towardzero ret %b}",
            "func @f() -> bool {entry: %a: tf<18,9> = fconst nan %b: bool = fis.nan %a ret %b}",
            "func @f() -> ti<12> {entry: %a: tf<18,9> = fconst -7,2,evenrank %n: ti<12> = ftoi.checked %a ret %n}",
            "func @f() -> ti<12> {entry: %a: tf<18,9> = fconst pinf %n: ti<12> = ftoi.checked %a ret %n}",
            "func @f() -> ti<1> {entry: %a: tf<18,9> = fconst 2,1,evenrank %n: ti<1> = ftoi.checked %a ret %n}",
            "func @f() -> tf<18,9> {entry: %a: ti<12> = const -7 %b: tf<18,9> = itof %a,evenrank ret %b}" })
            Compare(TirParser.ParseAndValidate(body));
    }
    /// <summary>Verifies budget resumption preserves float and spill state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BudgetResumptionPreservesFloatAndSpillState()
    {
        var p = TriadCompiler.Compile("func main() -> float { var a: float = 1.0 / 3.0; return a + a + a; }").Validated;
        var image = TernaryVmBackend.Compile(p, expandedV5: true).Image;
        var baseline = new ExpandedVmMachine(image);
        Assert.AreEqual(TernaryVmStopReason.Halted, baseline.Run(100_000));
        var resumed = new ExpandedVmMachine(image);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, resumed.Run(baseline.MachineSteps - 1));
        Assert.AreEqual(TernaryVmStopReason.Halted, resumed.Run(1));
        CollectionAssert.AreEqual(baseline.Snapshot().Registers.ToArray(), resumed.Snapshot().Registers.ToArray());
        Assert.AreEqual(baseline.MachineSteps, resumed.MachineSteps);
        Assert.AreEqual(baseline.FloatMetrics, resumed.FloatMetrics);
        Assert.AreEqual(baseline.Snapshot().FreeFrames, resumed.Snapshot().FreeFrames);
    }
    /// <summary>Verifies integer adaptive arrays can feed scalar floats without changing heap semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IntegerAdaptiveArraysCanFeedScalarFloatsWithoutChangingHeapSemantics()
    {
        var p = TriadCompiler.CompileWithAdaptivePush("""
            func main() -> float {
                var values: [ti<12>] = [2, 3];
                values.push(4);
                return tf<18,9>(values[0] + values[2]) / 2.0;
            }
            """).Validated;
        var expected = new TirInterpreter().Run(p).Float!;
        Assert.AreEqual(Packed(F(new FloatFormat(18, 9), 3)), Packed(expected));
        foreach (bool reclaim in new[] { false, true })
        {
            var artifact = TernaryVmBackend.Compile(p, expandedV5: true,
                expandedStaticReclamation: reclaim, enableAdaptivePush: true);
            foreach (bool profile in new[] { false, true })
            {
                var vm = new ExpandedVmMachine(artifact.Image, profileGrowth: profile, enableAdaptivePush: true);
                Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100_000));
                Assert.AreEqual(Packed(expected), new BigInteger(TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0])));
                Assert.AreEqual(TernaryVmResultFormat.F27Range, artifact.Image.ResultFormat);
                vm.Heap.ValidateAllocationInvariants();
            }
        }
    }
    /// <summary>Verifies unsupported float formats io and typed entry remain rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void UnsupportedFloatFormatsIoAndTypedEntryRemainRejected()
    {
        foreach (string body in new[] {
            "func @f() -> tf<15,9> {entry: %f: tf<15,9> = fconst 1,1,evenrank ret %f}",
            "func @f() -> ti<12> {entry: %n: ti<12> = const 1 %a: buf<tf<15,9>> = mem.alloc %n ret %n}",
            "func @f() -> ti<12> {entry: %n: ti<12> = const 1 %a: buf<tf<12,6>> = mem.alloc %n ret %n}",
            "func @f() -> tf<18,9> {entry: %f: tf<18,9> = fconst 1,1,evenrank print %f ret %f}" })
            Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(TirParser.ParseAndValidate(body), expandedV5: true));
        var input = TirParser.ParseAndValidate("func @f(%a: tf<18,9>) -> tf<18,9> {entry: ret %a}");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(input, expandedV5: true, typedEntry: true));
    }
}
