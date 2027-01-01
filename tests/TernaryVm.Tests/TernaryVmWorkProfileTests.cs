using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm work profile behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmWorkProfileTests
{
    private const string Init = "ADJSP -16\nLI r0, 4080\nLI r5, 2202\nSYS 13\n";
    /// <summary>Verifies call behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="selector">The selector the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static string Call(int selector) => $"LI r5, {selector}\nSYS 13\n";
    /// <summary>Verifies machine behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="source">The source the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    /// <param name="output">The output the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static TernaryVmMachine Machine(string source, bool profile = true, TextWriter? output = null) =>
        new(new TernaryVmAssembler().Assemble(source), output: output, enableProfiling: profile);
    /// <summary>Verifies fetch guest and stack transfers are disjoint and cumulative behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FetchGuestAndStackTransfersAreDisjointAndCumulative()
    {
        const string source = "ADJSP -2\nLI r1, 4094\nLI r0, 7\nST r0, r1, 0\nLD r2, r1, 0\nSTSP r2, 1\nLDSP r0, 1\nADJSP 2\nHALT";
        var vm = Machine(source);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, vm.Run(4).StopReason);
        var first = vm.Profile!.Work;
        Assert.AreEqual(4L, first.FetchWords);
        Assert.AreEqual(1L, first.GuestWriteWords);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100).StopReason);
        var w = vm.Profile!.Work;
        Assert.AreEqual(9L, w.FetchWords);
        Assert.AreEqual(1L, w.GuestReadWords);
        Assert.AreEqual(1L, w.GuestWriteWords);
        Assert.AreEqual(1L, w.StackReadWords);
        Assert.AreEqual(1L, w.StackWriteWords);
        Assert.AreEqual(11L, w.TotalReadWords);
        Assert.AreEqual(2L, w.TotalWriteWords);
        Assert.AreEqual(0L, w.MonitorReadWords);
        Assert.AreEqual(0L, w.MonitorWriteWords);
        Assert.AreEqual(4L, first.FetchWords);
        var plain = Machine(source, profile: false);
        plain.Run(100);
        Assert.IsNull(plain.Profile);
        CollectionAssert.AreEqual(plain.Snapshot(true).Memory.ToArray(), vm.Snapshot(true).Memory.ToArray());
    }
    /// <summary>Verifies compact copy counts payload once per direction and reclamation separately behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void CompactCopyCountsPayloadOncePerDirectionAndReclamationSeparately()
    {
        string source = Init + "LI r0, 3\nLI r2, 112\n" + Call(1459) +
            "MOV r6, r0\nLI r2, 112\n" + Call(1460) + Call(2198) +
            "MOV r0, r6\n" + Call(2198) + "ADJSP 16\nHALT";
        var vm = Machine(source);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100).StopReason);
        var w = vm.Profile!.Work;
        Assert.AreEqual(10L, w.InitializationWords);
        Assert.AreEqual(3L, w.CopyPayloadWords);
        Assert.AreEqual(10L, w.ReclamationWords);
        Assert.AreEqual(5L, w.MonitorReadWords); // two descriptor + three payload
        Assert.AreEqual(27L, w.MonitorWriteWords); // ten init + four descriptor + three copy + ten clear
        Assert.AreEqual(2L, w.AllocatorAllocateCalls);
        Assert.AreEqual(3L, w.AllocatorSizeCalls);
        Assert.AreEqual(2L, w.AllocatorReleaseCalls);
        Assert.AreEqual(4L, w.AllocatorDiagnosticsCalls);
        Assert.AreEqual(1L, w.AllocatorInitCalls);
        Assert.AreEqual(54L, w.HandlePackTrits);
        Assert.AreEqual(81L, w.HandleUnpackTrits);
        Assert.AreEqual(0, vm.ManagedHeapDiagnostics!.Value.LiveWords);
        _ = vm.ManagedHeapBlocks;
        _ = vm.Snapshot(true);
        Assert.AreEqual(w, vm.Profile!.Work); // host inspection is not guest work
    }
    /// <summary>Verifies text counts repeated traversal and output reads behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TextCountsRepeatedTraversalAndOutputReads()
    {
        string source = Init + "LI r0, 7\nLI r2, 112\n" + Call(739) +
            "MOV r6, r0\nMOV r2, r0\n" + Call(737) + "MOV r7, r0\n" + Call(733) +
            "MOV r0, r7\n" + Call(2198) + "MOV r0, r6\n" + Call(2198) + "ADJSP 16\nHALT";
        using var output = new StringWriter();
        var vm = Machine(source, output: output);
        Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(100).StopReason);
        Assert.AreEqual("77" + Environment.NewLine, output.ToString());
        var w = vm.Profile!.Work;
        // Concat: six descriptor reads, four validation reads, two lane reads.
        // Print: three descriptor reads, one payload read.
        Assert.AreEqual(16L, w.MonitorReadWords);
        Assert.AreEqual(24L, w.MonitorWriteWords);
        Assert.AreEqual(8L, w.InitializationWords);
        Assert.AreEqual(8L, w.ReclamationWords);
        Assert.AreEqual(0L, w.CopyPayloadWords); // only compact buffer payload copies
        Assert.AreEqual(0, vm.ManagedHeapDiagnostics!.Value.LiveWords);
    }
    /// <summary>Verifies invalid index does not count unperformed payload store behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidIndexDoesNotCountUnperformedPayloadStore()
    {
        string source = Init + "LI r0, 1\nLI r2, 112\n" + Call(1459) +
            "LI r4, 1\nLI r1, 7\n" + Call(1463) + "HALT";
        var vm = Machine(source);
        Assert.AreEqual(TernaryVmTrap.IndexOutOfBounds, vm.Run(100).Snapshot.Trap);
        var w = vm.Profile!.Work;
        Assert.AreEqual(2L, w.MonitorReadWords); // descriptor was actually checked
        Assert.AreEqual(5L, w.MonitorWriteWords); // only initialization + descriptor
        Assert.AreEqual(3L, w.InitializationWords);
        Assert.AreEqual(0L, w.ReclamationWords);
        Assert.AreEqual(1L, w.AllocatorSizeCalls);
    }
    /// <summary>Verifies failed fetch and failed insertion do not invent transfers behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FailedFetchAndFailedInsertionDoNotInventTransfers()
    {
        var vm = Machine("LI r0, 1");
        Assert.AreEqual(TernaryVmStopReason.Trapped, vm.Run(10).StopReason);
        Assert.AreEqual(1L, vm.Profile!.Work.FetchWords);
        Assert.AreEqual(1L, vm.Profile!.FetchFaults);
        vm = Machine("LI r0, 0\nLI r1, 4\nTEXTRACT r2, r1, 0, 2\nTINSERT r0, r2, 0, 2\nTINSERT r0, r1, 0, 1\nHALT");
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, vm.Run(10).Snapshot.Trap);
        var w = vm.Profile!.Work;
        Assert.AreEqual(5L, w.FetchWords);
        Assert.AreEqual(2L, w.GuestExtractTrits);
        Assert.AreEqual(2L, w.GuestInsertTrits);
        Assert.AreEqual(0L, w.MonitorReadWords);
        Assert.AreEqual(0L, w.TotalWriteWords);
    }
}
