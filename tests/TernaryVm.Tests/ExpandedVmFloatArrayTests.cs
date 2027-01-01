using System.Numerics;
using Triad.Language;
using Triad.Float;
using Triad.TernaryVm;
using Triad.Tir;
using Triad.Tir.Text;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm float array behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmFloatArrayTests
{
    private const int Page = ExpandedVmMemoryProfile.PageWords;
    private static readonly (string Type, int Tag, FloatFormat Format)[] Formats =
        [("tf<18,9>", 30, new(18, 9)), ("tf<21,6>", 31, new(21, 6))];
    /// <summary>Verifies parse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="type">The type the scenario value supplied by this test or contract helper.</param>
    /// <param name="body">The body the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ValidatedProgram Parse(string type, string body) =>
        TirParser.ParseAndValidate($"func @f() -> {type} {{ entry: {body} }}");
    /// <summary>Verifies word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="vm">The vm the scenario value supplied by this test or contract helper.</param>
    /// <param name="offset">The offset the scenario value supplied by this test or contract helper.</param>
    /// <param name="id">The id the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long Word(ExpandedVmMachine vm, int offset, int id = 0) =>
        TernaryVmInteger.ToInt64(vm.Heap.Read(new ExpandedVmHandle(id, 1), offset));
    /// <summary>Verifies packed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long Packed(TernaryFloat value) =>
        (long)(value.Exponent * BigInteger.Pow(3, value.Format.P) + value.Significand);
    /// <summary>Verifies run behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="p">The p the scenario value supplied by this test or contract helper.</param>
    /// <param name="reclaim">The reclaim the scenario value supplied by this test or contract helper.</param>
    /// <param name="frames">The frames the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static ExpandedVmMachine Run(ValidatedProgram p, bool reclaim = false, int? frames = null)
    {
        var expected = new TirInterpreter().Run(p);
        var image = TernaryVmBackend.Compile(p, expandedV5: true,
            expandedStaticReclamation: reclaim).Image;
        if (frames is int available)
        {
            int padding = (ExpandedVmMemoryProfile.FrameCount - available) * Page - image.Words.Count;
            var halt = new TernaryVmAssembler().Assemble("HALT", 5).Words[0];
            image = new TernaryVmImage(image.Words.Concat(Enumerable.Repeat(halt, padding)),
                image.EntryPoint, 5, image.ResultFormat);
        }
        var vm = new ExpandedVmMachine(image);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(200_000));
        Assert.AreEqual(expected.Float is { } f ? Packed(f) : (long)expected.Number,
            TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
        Assert.IsNull(vm.Trap);
        Assert.AreEqual(expected.Type.IsFloat
            ? expected.Type.Width == 18 ? TernaryVmResultFormat.F27Range : TernaryVmResultFormat.F27
            : TernaryVmResultFormat.Raw, image.ResultFormat);
        vm.Heap.ValidateAllocationInvariants();
        return vm;
    }
    /// <summary>Verifies fresh float zeros are canonical on read and sparse on heap behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FreshFloatZerosAreCanonicalOnReadAndSparseOnHeap()
    {
        foreach (var (type, tag, format) in Formats)
        foreach (int index in new[] { 0, Page - 4, Page - 3, 2 * Page })
        {
            var p = Parse(type, $"%n: ti<27> = const {2 * Page + 1} %i: ti<27> = const {index} " +
                $"%a: buf<{type}> = mem.alloc %n %r: {type} = mem.load %a,%i ret %r");
            var vm = Run(p);
            Assert.AreEqual((long)tag, Word(vm, 2));
            Assert.AreEqual(0L, Word(vm, index + 3));
            Assert.AreEqual(1, vm.Heap.ResidentPages);
            Assert.AreEqual(Packed(TernaryFloat.Finite(format, 0, format.Emin)),
                TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
            Assert.AreNotEqual(0L, TernaryVmInteger.ToInt64(vm.Snapshot().Registers[0]));
            Assert.AreEqual(0, Run(p, true).Heap.LiveCount);
        }
    }
    /// <summary>Verifies float stores and copies preserve exact words including specials behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FloatStoresAndCopiesPreserveExactWordsIncludingSpecials()
    {
        foreach (var (type, _, format) in Formats)
        foreach (string constant in new[] { "0,1,evenrank", "-7,2,evenrank", "1,3,evenrank",
            "nan", "pinf", "ninf", $"1,{BigInteger.Pow(3, format.P - 1 - format.Emin)},evenrank" })
        {
            var p = Parse(type, $"%n: ti<27> = const {Page} %i: ti<27> = const {Page - 3} " +
                $"%a: buf<{type}> = mem.alloc %n %f: {type} = fconst {constant} " +
                $"mem.store %a,%i,%f %b: buf<{type}> = mem.copy %a " +
                $"%z: {type} = fconst 0,1,evenrank mem.store %a,%i,%z " +
                $"%r: {type} = mem.load %b,%i ret %r");
            var expected = new TirInterpreter().Run(p).Float!;
            var vm = Run(p);
            Assert.AreEqual(0L, Word(vm, Page));
            Assert.AreEqual(expected.IsZero ? 0L : Packed(expected), Word(vm, Page, 1));
            Assert.AreEqual(2, vm.Heap.LiveCount);
            Assert.AreEqual(0, Run(p, true).Heap.LiveCount);
        }
    }
    /// <summary>Verifies capacity policy and sparse copies preserve headers and live length behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CapacityPolicyAndSparseCopiesPreserveHeadersAndLiveLength()
    {
        foreach (var (type, tag, _) in Formats)
        foreach (var (length, capacity) in new[] { (0, 0), (0, 15), (2 * Page - 3, 2 * Page - 3) })
        foreach (string policy in new[] { "fixed", "capacity" })
        {
            var p = Parse("ti<27>", $"%n: ti<27> = const {length} %c: ti<27> = const {capacity} " +
                $"%a: buf<{type}> = mem.alloc.{policy} %n,%c %b: buf<{type}> = mem.copy %a " +
                "%l: ti<27> = mem.len %b %k: ti<27> = mem.capacity %b " +
                "%r: ti<27> = tadd.checked %l,%k ret %r");
            var vm = Run(p);
            Assert.AreEqual(2 * (capacity + 3), vm.Heap.LiveWords);
            for (int id = 0; id <= 1; id++)
            {
                Assert.AreEqual((long)length, Word(vm, 0, id));
                Assert.AreEqual((long)capacity, Word(vm, 1, id));
                Assert.AreEqual((long)(policy == "fixed" ? -tag : tag), Word(vm, 2, id));
            }
            Assert.AreEqual(capacity >= Page ? 2 : 1, vm.Heap.ResidentPages);
            Assert.AreEqual(0, Run(p, true).Heap.LiveCount);
        }
    }
    /// <summary>Verifies only one heap frame is needed to read untouched float payload behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OnlyOneHeapFrameIsNeededToReadUntouchedFloatPayload()
    {
        foreach (var (type, _, _) in Formats)
        {
            var p = Parse(type, $"%n: ti<27> = const {4 * Page} %i: ti<27> = const {3 * Page} " +
                $"%a: buf<{type}> = mem.alloc %n %r: {type} = mem.load %a,%i ret %r");
            // One frame for compiler spills, one for the header; no payload frame.
            var vm = Run(p, frames: 2);
            Assert.AreEqual(1, vm.Heap.ResidentPages);
            Assert.AreEqual(1, vm.Heap.FreeFrames); // HALT releases the stack frame.
        }
    }
    /// <summary>Verifies source float arrays and tir block aliases preserve value semantics behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SourceFloatArraysAndTirBlockAliasesPreserveValueSemantics()
    {
        foreach (var (type, _, _) in Formats)
        {
            string sourceAlias = type == "tf<18,9>" ? "float" : "floatp";
            var source = TriadCompiler.Compile($$"""
                func main() -> {{sourceAlias}} {
                    var a: [{{sourceAlias}}] = [1.5, 0.0, -3.0];
                    var b: [{{type}}] = a;
                    a[0] = {{sourceAlias}}(7.0);
                    return b[0] + a[0] + b[1];
                }
                """).Validated;
            Run(source);
            Run(source, true);
            var alias = Parse(type, $"%n: ti<27> = const 1 %i: ti<27> = const 0 " +
                $"%a: buf<{type}> = mem.alloc %n %b: buf<{type}> = mem.copy %a " +
                $"%f: {type} = fconst 7,2,evenrank br aliases(%a,%a,%b) " +
                $"aliases(%x: buf<{type}>,%y: buf<{type}>,%z: buf<{type}>): " +
                $"mem.store %x,%i,%f %v: {type} = mem.load %y,%i %w: {type} = mem.load %z,%i " +
                $"%r: {type} = fadd %v,%w,evenrank ret %r");
            foreach (bool reclaim in new[] { false, true })
            {
                var vm = Run(alias, reclaim);
                Assert.AreEqual(2, vm.Heap.LiveCount);
                Assert.AreNotEqual(0L, Word(vm, 3));
                Assert.AreEqual(0L, Word(vm, 3, 1));
            }
        }
    }
    /// <summary>Verifies bounds and spare capacity trap before payload writes behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BoundsAndSpareCapacityTrapBeforePayloadWrites()
    {
        foreach (var (type, tag, _) in Formats)
        foreach (int index in new[] { -1, 2, 50 })
        foreach (bool write in new[] { false, true })
        {
            var p = Parse(type, $"%n: ti<27> = const 2 %c: ti<27> = const 50 %i: ti<27> = const {index} " +
                $"%a: buf<{type}> = mem.alloc.fixed %n,%c %f: {type} = fconst 1,1,evenrank " +
                (write ? "mem.store %a,%i,%f ret %f" : $"%v: {type} = mem.load %a,%i ret %v"));
            Assert.AreEqual("IndexOutOfBounds", Assert.ThrowsExactly<MemoryTrapException>(
                () => new TirInterpreter().Run(p)).Code);
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true).Image);
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
            Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Trap);
            Assert.AreEqual(2L, Word(vm, 0));
            Assert.AreEqual(50L, Word(vm, 1));
            Assert.AreEqual((long)-tag, Word(vm, 2));
            Assert.AreEqual(0L, Word(vm, 3));
            Assert.AreEqual(0L, Word(vm, 5));
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies explicit zero stores still respect physical frame exhaustion behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ExplicitZeroStoresStillRespectPhysicalFrameExhaustion()
    {
        foreach (var (type, tag, _) in Formats)
        {
            var p = Parse(type, $"%n: ti<27> = const {2 * Page} %i: ti<27> = const {Page} " +
                $"%a: buf<{type}> = mem.alloc %n %v: {type} = fconst 0,1,evenrank " +
                "mem.store %a,%i,%v ret %v");
            var image = TernaryVmBackend.Compile(p, expandedV5: true).Image;
            int padding = (ExpandedVmMemoryProfile.FrameCount - 2) * Page - image.Words.Count;
            var halt = new TernaryVmAssembler().Assemble("HALT", 5).Words[0];
            var vm = new ExpandedVmMachine(new TernaryVmImage(image.Words.Concat(
                Enumerable.Repeat(halt, padding)), image.EntryPoint, 5, image.ResultFormat));
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10000));
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, vm.Trap);
            Assert.AreEqual(2L * Page, Word(vm, 0));
            Assert.AreEqual(2L * Page, Word(vm, 1));
            Assert.AreEqual((long)tag, Word(vm, 2));
            Assert.AreEqual(0L, Word(vm, Page + 3));
            Assert.AreEqual(1, vm.Heap.ResidentPages);
            vm.Heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies raw malformed nonzero cells and mismatched tags trap at typed load behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void RawMalformedNonzeroCellsAndMismatchedTagsTrapAtTypedLoad()
    {
        foreach (var (type, tag, _) in Formats)
        foreach (bool badTag in new[] { false, true })
        {
            var p = Parse(type, "%n: ti<27> = const 1 %i: ti<27> = const 0 " +
                $"%a: buf<{type}> = mem.alloc %n %r: {type} = mem.load %a,%i ret %r");
            var vm = new ExpandedVmMachine(TernaryVmBackend.Compile(p, expandedV5: true).Image);
            // Host fault injection after the complete protected header is written.
            for (int step = 0; step < 1000 && (vm.Heap.LiveCount == 0 || Word(vm, 2) != tag); step++)
                vm.Step();
            Assert.AreEqual((long)tag, Word(vm, 2));
            // Packed 1 is not a canonical F27 word in either format.
            vm.Heap.Write(new ExpandedVmHandle(0, 1), badTag ? 2 : 3,
                TernaryVmInteger.FromInt64(badTag ? 29 : 1));
            Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(1000));
            Assert.AreEqual(badTag ? TernaryVmTrap.BufferTypeMismatch : TernaryVmTrap.InvalidFloatEncoding, vm.Trap);
            vm.Heap.ValidateAllocationInvariants();
        }
    }

}
