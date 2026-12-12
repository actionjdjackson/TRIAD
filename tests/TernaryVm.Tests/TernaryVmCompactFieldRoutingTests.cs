using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;

[TestClass]
public sealed class TernaryVmCompactFieldRoutingTests
{
    private static long Number(TritNumber word)
    {
        long result = 0;
        for (int i = word.Width - 1; i >= 0; i--) result = result * 3 + word.GetDigit(i);
        return result;
    }

    // The arithmetic oracle is independent of the routed codec. Use centered
    // values for the ISA inputs; the raw unsigned fields may not fit signed
    // eight/nineteen-trit ranges.
    [TestMethod]
    public void VersionThreeInstructionsMatchCodecAtCenteredBoundaries()
    {
        foreach (int address in new[] { 0, 1, 3280, 3281, 4095 })
        foreach (long generation in new[] { 1L, 581130733L, 581130734L, CompactHeapReference.MaximumGeneration })
        {
            var handle = new HeapHandle(address, generation);
            long a = address > 3280 ? address - 6561 : address;
            long g = generation > 581130733 ? generation - 1162261467 : generation;
            var image = new TernaryVmAssembler().Assemble($"""
                LI r1, {a}
                LI r2, {g}
                LI r0, 0
                TINSERT r0, r1, 0, 8
                TINSERT r0, r2, 8, 19
                TEXTRACT r3, r0, 0, 8
                TEXTRACT r4, r0, 8, 19
                HALT
                """);
            var run = new TernaryVmMachine(image).Run(100);
            Assert.AreEqual(3, image.Version);
            Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
            Assert.AreEqual(CompactHeapReference.PackArithmetic(handle), run.Result);
            Assert.AreEqual(CompactHeapReference.PackFields(handle), run.Result);
            Assert.AreEqual(handle, CompactHeapReference.UnpackFields(run.Result));
            Assert.AreEqual(a, Number(run.Snapshot.Registers[3]));
            Assert.AreEqual(g, Number(run.Snapshot.Registers[4]));
        }
    }

    [TestMethod]
    public void MonitorHandleCanBeReconstructedByGuestAndReleased()
    {
        var image = new TernaryVmAssembler().Assemble("""
            ADJSP -16
            LI r0, 4080
            LI r5, 2202
            SYS 13
            LI r0, 4
            LI r5, 2196
            SYS 13
            MOV r6, r0
            TEXTRACT r2, r0, 0, 8
            TEXTRACT r4, r0, 8, 19
            LI r0, 0
            TINSERT r0, r2, 0, 8
            TINSERT r0, r4, 8, 19
            MOV r8, r0
            LI r5, 2198
            SYS 13
            ADJSP 16
            HALT
            """);
        var vm = new TernaryVmMachine(image);
        var run = vm.Run(100);
        Assert.AreEqual(TernaryVmStopReason.Halted, run.StopReason);
        Assert.AreEqual(run.Snapshot.Registers[6], run.Snapshot.Registers[8]);
        Assert.AreEqual(0, vm.ManagedHeapDiagnostics!.Value.LiveWords);
        Assert.AreEqual(1L, vm.ManagedHeapDiagnostics!.Value.Reclamations);
        Assert.AreEqual(4096, run.Snapshot.StackPointer);
    }

    [TestMethod]
    public void ReconstructedStaleHandleStillFailsMonitorValidation()
    {
        var image = new TernaryVmAssembler().Assemble("""
            ADJSP -16
            LI r0, 4080
            LI r5, 2202
            SYS 13
            LI r0, 4
            LI r5, 2196
            SYS 13
            MOV r6, r0
            LI r5, 2198
            SYS 13
            LI r0, 4
            LI r5, 2196
            SYS 13
            MOV r8, r0
            TEXTRACT r2, r6, 0, 8
            TEXTRACT r4, r6, 8, 19
            LI r0, 0
            TINSERT r0, r2, 0, 8
            TINSERT r0, r4, 8, 19
            LI r5, 2198
            SYS 13
            HALT
            """);
        var vm = new TernaryVmMachine(image);
        var run = vm.Run(100);
        Assert.AreEqual(TernaryVmStopReason.Trapped, run.StopReason);
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, run.Snapshot.Trap);
        var old = CompactHeapReference.UnpackFields(run.Snapshot.Registers[6]);
        var current = CompactHeapReference.UnpackFields(run.Snapshot.Registers[8]);
        Assert.AreEqual(old.Address, current.Address);
        Assert.AreNotEqual(old.Generation, current.Generation);
        Assert.AreEqual(4, vm.ManagedHeapDiagnostics!.Value.LiveWords);
        Assert.AreEqual(1L, vm.ManagedHeapDiagnostics!.Value.Reclamations);
    }

    [TestMethod]
    public void PublicDigitFactoryCopiesAndValidatesInput()
    {
        sbyte[] digits = [-1, 0, 1];
        var word = TritNumber.FromLeastSignificantFirst(digits);
        digits[0] = 1;
        Assert.AreEqual(TritNumber.Parse("+0-"), word);
        Assert.ThrowsExactly<ArgumentException>(() => TritNumber.FromLeastSignificantFirst(new sbyte[] { 2 }));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => TritNumber.FromLeastSignificantFirst(Array.Empty<sbyte>()));
    }
}
