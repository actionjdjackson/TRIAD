using System.Globalization;
using Triad.Architecture;
using Triad.TernaryVm.M1;

namespace TernaryVm.Tests;
/// <summary>Contains m1 processor replay behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1ProcessorReplayTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    /// <summary>Verifies create behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="pid">The pid the scenario value supplied by this test or contract helper.</param>
    /// <param name="epoch">The epoch the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static M1ContextMemory Create(M1MemoryKernel k,int pid,int epoch)
    {
        var c = M1ProcessorTests.Register(k,pid,(M1ProcessorMode)(pid-2),1,10);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryReserve(W,2,M1DataRights.ReadWrite,false,out _));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryReserve(3*W,1,M1DataRights.ReadOnly,false,out _));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryWrite(W,pid*100+epoch));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryWrite(2*W,-pid*100-epoch));
        return c;
    }
    /// <summary>Verifies state behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="kernel">The kernel the scenario value supplied by this test or contract helper.</param>
    /// <param name="contexts">The contexts the scenario value supplied by this test or contract helper.</param>
    /// <param name="issued">The issued the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static string State(M1MemoryKernel kernel,M1ContextMemory[] contexts,int issued)
    {
        var p = kernel.Processor;
        string mode = p.Mode is { } m ? ((int)m).ToString(CultureInfo.InvariantCulture) : "x";
        var parts = new List<string> {FormattableString.Invariant($"{p.CurrentPid??0},{p.KernelDepth},{mode},{issued}")};
        for (int pid=1;pid<=2;pid++)
        {
            var c = contexts[pid-1];
            var o = M1ProcessorTests.Observe(p,c);
            Assert.AreEqual((M1ProcessorMode)(pid-2),o.Mode);
            Assert.AreEqual(1,o.Account);
            Assert.AreEqual(ExpandedMemoryGeometry.LogicalWords,o.Sp);
            Assert.IsTrue(o.Registers.All(r=>!r.Tagged&&!r.Owned));
            Assert.AreEqual(M1MemoryStatus.Success,c.TryRead(W,out long src));
            Assert.AreEqual(M1MemoryStatus.Success,c.TryRead(2*W,out long dst));
            Assert.AreEqual(M1MemoryStatus.Success,c.TryRead(3*W,out long ro));
            Assert.AreEqual(0L,ro);
            string fault = o.Fault is { } f
                ? FormattableString.Invariant($"{f.Status},{f.Pc},{f.Continuation?.ToString(CultureInfo.InvariantCulture)??"-"}") : "-";
            parts.Add(FormattableString.Invariant($"{o.Pc},{o.Steps},{o.Budget}:{fault}:{string.Join(',',o.Registers.Select(r=>r.Word))}:{src},{dst}"));
        }
        Assert.AreEqual(8,kernel.CommittedPages);
        Assert.AreEqual(6,kernel.ResidentPages);
        return string.Join('|',parts);
    }
    /// <summary>Verifies independent scheduler oracle matches all protected states and return tickets behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void IndependentSchedulerOracleMatchesAllProtectedStatesAndReturnTickets()
    {
        M1MemoryKernel? k = null;
        M1ContextMemory[] contexts = [];
        int[] epochs = [];
        List<M1ServiceTicket?> tickets = [];
        // Executes a local helper step used by the surrounding test scenario.
                void Finish()
        {
            if (k is null) return;
            k.Exit(1,contexts[0]); k.Exit(2,contexts[1]);
            k.ValidateInvariants();
            Assert.AreEqual(0,k.CommittedPages);
            Assert.AreEqual(0,k.ResidentPages);
            Assert.AreEqual(0,k.Processor.KernelDepth);
        }

        int rows = 0;
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory,"m1g-a-vectors.tsv")))
        {
            var f = line.Split('\t');
            // Executes a local helper step used by the surrounding test scenario.
                        int I(int i) => int.Parse(f[i],CultureInfo.InvariantCulture);
            if (I(1)==0)
            {
                Finish();
                k = new(12*W);
                epochs = [1,1];
                contexts = [Create(k,1,1),Create(k,2,1)];
                tickets = [null];
            }
            var p = k!.Processor;
            int a = I(3), b = I(4);
            // Executes a local helper step used by the surrounding test scenario.
                        M1ServiceTicket? Ticket() => a < 0 ? new M1ServiceTicket() : tickets[a];
            M1ExecutionStatus status;
            switch (f[2])
            {
                case "restart":
                    k.Exit(a,contexts[a-1]);
                    contexts[a-1] = Create(k,a,++epochs[a-1]);
                    status = M1ExecutionStatus.Success;
                    break;
                case "schedule": status = p.TrySchedule(contexts[a-1]); break;
                case "retry": status = p.TryRecover(contexts[a-1],M1Recovery.Retry); break;
                case "continue": status = p.TryRecover(contexts[a-1],M1Recovery.Continue); break;
                case "extend": status = p.TryExtendBudget(contexts[a-1],b); break;
                case "advance": status = p.TryAdvance(); break;
                case "write": status = p.TryNumericWrite(a,b); break;
                case "move": status = p.TryRegisterMove(a,b); break;
                case "enter":
                    var request = a switch {
                        0 => new M1HostRequest(M1HostService.Probe),
                        1 => new M1HostRequest(M1HostService.Copy,W,2*W,1),
                        2 => new M1HostRequest(M1HostService.Copy,W,3*W,1),
                        _ => new M1HostRequest((M1HostService)99)
                    };
                    status = p.TryEnterService(request,out var ticket);
                    if (status == M1ExecutionStatus.Success)
                    {
                        Assert.IsNotNull(ticket);
                        tickets.Add(ticket);
                    }
                    else Assert.IsNull(ticket);
                    break;
                case "complete":
                    M1RegisterOutput[] outputs = b switch { 0 => [new(0,77)], 1 => [new(3,77)], _ => [] };
                    status = p.TryCompleteService(Ticket(),outputs);
                    break;
                case "deny": status = p.TryDenyService(Ticket()); break;
                case "edit": status = p.TryProtectedEdit(); break;
                case "badopcode": status = p.TryInvalidOpcode(); break;
                default: throw new InvalidOperationException(f[2]);
            }
            Assert.AreEqual(f[5],status.ToString(),line);
            k.ValidateInvariants();
            Assert.AreEqual(f[6],State(k,contexts,tickets.Count-1),line);
            rows++;
        }
        Finish();
        Assert.AreEqual(1600,rows);
    }
}
