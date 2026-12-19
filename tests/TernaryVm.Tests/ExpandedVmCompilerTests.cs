using System.Numerics;
using Triad.Language;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;

[TestClass]
public sealed class ExpandedVmCompilerTests
{
    private static void Compare(ValidatedProgram program, long budget = 1000, bool legacy = true)
    {
        TirValue? expected = null;
        TernaryVmTrap? trap = null;
        try { expected = new TirInterpreter().Run(program, budget); }
        catch (OverflowException) { trap = TernaryVmTrap.ArithmeticOverflow; }
        catch (DivideByZeroException) { trap = TernaryVmTrap.DivideByZero; }
        catch (ExecutionLimitExceededException) { trap = TernaryVmTrap.TirInstructionLimit; }
        var artifact = TernaryVmBackend.Compile(program, budget, expandedV5: true);
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image));
        Assert.AreEqual(5, image.Version);
        var machine = new ExpandedVmMachine(image);
        var stop = machine.Run(200_000);
        var snapshot = machine.Snapshot();
        Assert.AreEqual(trap, snapshot.Trap);
        Assert.AreEqual(trap is null ? TernaryVmStopReason.Halted : TernaryVmStopReason.Trapped, stop);
        Assert.IsNull(snapshot.UnsupportedOpcode);
        Assert.IsNull(snapshot.AccessFault);
        if (trap is null)
        {
            Assert.AreEqual(expected!.Value.Type == TirType.Void ? BigInteger.Zero : expected.Value.Number,
                new BigInteger(TernaryVmInteger.ToInt64(snapshot.Registers[0])));
            Assert.AreEqual(snapshot.Layout.StackBase, snapshot.StackPointer);
            Assert.AreEqual(0, snapshot.StackFrames);
        }
        if (legacy)
        {
            var old = TernaryVmBackend.Compile(program, budget);
            Assert.AreEqual(old.Assembly, artifact.Assembly);
            var result = new TernaryVmMachine(old.Image).Run(200_000);
            Assert.AreEqual(stop, result.StopReason);
            Assert.AreEqual(trap, result.Snapshot.Trap);
            if (trap is null) Assert.AreEqual(TernaryVmInteger.ToInt64(result.Result), TernaryVmInteger.ToInt64(snapshot.Registers[0]));
        }
    }

    [TestMethod]
    public void SourceAndScalarTrapsMatchBothReferences()
    {
        foreach (string source in new[] {
            "func main() -> ti<12> { var s: ti<12> = 0; for (var i: ti<12> = 1; i <= 10; i++) { s += i; } return s; }",
            "func main() -> bool { return false && (1 / 0 == 0); }",
            "func main() -> void { return; }" })
            Compare(TriadCompiler.Compile(source).Validated);
        foreach (int condition in new[] { -1, 0, 1 })
            Compare(TriadCompiler.Compile($"func main() -> ti<12> {{ let c: trit = {condition}; var r: ti<12> = 0; if c {{ -=> r = -7; 0=> r = 11; +=> r = 23; }} return r; }}").Validated);
        Compare(TirParser.ParseAndValidate("func @f() -> ti<27> { entry: %a: ti<27> = const -3812798742493 ret %a }"));
        var overflow = TirParser.ParseAndValidate("func @f() -> ti<2> { entry: %a: ti<2> = const 4 %b: ti<2> = const 1 %r: ti<2> = tadd.checked %a,%b ret %r }");
        foreach (int budget in new[] { 1, 2, 3, 4 }) Compare(overflow, budget);
    }

    [TestMethod]
    public void ExpandedImageAndFrameExceedLegacyLimit()
    {
        string defs = string.Join(" ", Enumerable.Range(0, 4100).Select(i => $"%a{i}: ti<2> = const 0"));
        var p = TirParser.ParseAndValidate($"func @f() -> ti<2> {{ entry: {defs} ret %a0 }}");
        var artifact = TernaryVmBackend.Compile(p, expandedV5: true);
        Assert.IsGreaterThan(4096, artifact.StackWords);
        Assert.IsGreaterThan(4096, artifact.Image.Words.Count);
        Compare(p, 5000, legacy: false);
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p));
    }

    [TestMethod]
    public void UnsupportedTypesOperationsAndProfilesAreRejected()
    {
        foreach (string body in new[] {
            "func @f() -> ti<28> { entry: %a: ti<28> = const 0 ret %a }",
            "func @f() -> ti<2> { entry: %a: ti<2> = const 1 %b: buf<ti<28>> = mem.alloc %a ret %a }",
            "func @f() -> trit { entry: %a: ti<2> = const 1 %r: trit = tcmp.band %a,%a,%a ret %r }" })
            Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(TirParser.ParseAndValidate(body), expandedV5: true));
        var scalar = TirParser.ParseAndValidate("func @f() -> ti<2> { entry: %a: ti<2> = const 2 ret %a }");
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(scalar, managedMemory: true, expandedV5: true));
        Assert.AreEqual(1, TernaryVmBackend.Compile(scalar).Image.Version);
    }
}
