using Triad.Architecture;
using Triad.TernaryVm.M1;
using static Triad.TernaryVm.M1.M1MemoryStatus;
using static Triad.TernaryVm.M1.M1DataRights;

namespace TernaryVm.Tests;
/// <summary>Contains m1 acceptance audit behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1AcceptanceAuditTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    /// <summary>Verifies extra page denial preserves full stack behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="pages">The pages the scenario value supplied by this test or contract helper.</param>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(729, false)]
    [DataRow(729, true)]
    [DataRow(1458, false)]
    [DataRow(1458, true)]
    public void ExtraPageDenialPreservesFullStack(int pages, bool modeled)
    {
        var k = new M1MemoryKernel(pages * W, modeled ? M1PageMode.Modeled : M1PageMode.Host, modeled);
        const string image = "TRIADVM 5\nprofile M1\nentry 0\nwords 1\n--0000000000000000000000000\n";
        Assert.AreEqual(Success, k.TryLoad(1, image, out var c));
        Assert.IsNotNull(c);
        int sp = ExpandedMemoryGeometry.LogicalWords - (pages - 1) * W;
        Assert.AreEqual(Success, c.TryResizeStack(sp));
        Assert.AreEqual(Success, c.TryWriteStack(0, 37));
        Assert.AreEqual((pages, pages, 2), (c.MappedPages, k.CommittedPages, k.ResidentPages));
        Assert.AreEqual(MemoryLimitExceeded, c.TryResizeStack(sp - W));
        Assert.AreEqual(sp, c.StackPointer);
        Assert.AreEqual(sp - W, c.GuardBase);
        Assert.AreEqual(Success, c.TryReadStack(0, out long word));
        Assert.AreEqual(37L, word);
        Assert.AreEqual((pages, pages, 2), (c.MappedPages, k.CommittedPages, k.ResidentPages));
        k.ValidateInvariants();
        k.Exit(1, c);
        Assert.AreEqual((0, 0), (k.CommittedPages, k.ResidentPages));
    }
    /// <summary>Verifies two page revocation and exit preserve unrelated root behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="sourceFirst">The source first the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void TwoPageRevocationAndExitPreserveUnrelatedRoot(bool modeled, bool sourceFirst)
    {
        var k = new M1MemoryKernel(3 * W, modeled ? M1PageMode.Modeled : M1PageMode.Host, modeled);
        var a = k.Create(1);
        var b = k.Create(2);
        var other = k.Create(3);
        Assert.AreEqual(Success, other.TryReserve(0, 1, ReadWrite, false, out _));
        Assert.AreEqual(Success, other.TryWrite(0, 99));
        // Executes a local helper step used by the surrounding test scenario.
                void Check(int global, int source, int reader, int resident)
        {
            k.ValidateInvariants();
            Assert.AreEqual((global, source, reader, resident),
                (k.CommittedPages, a.MappedPages, b.MappedPages, k.ResidentPages));
            Assert.AreEqual(Success, other.TryRead(0, out long sentinel));
            Assert.AreEqual(99L, sentinel);
        }
        Assert.AreEqual(Success, a.TryCreateShared(0, 2, ReadWrite, out var owner));
        Check(3, 2, 0, 1);
        Assert.AreEqual(Success, a.TryWrite(0, -7));
        Assert.AreEqual(Success, a.TryGrantShared(owner, b, 0, ReadOnly, out var first, out var token));
        Assert.AreEqual(Success, b.TryRead(W, out long zero));
        Assert.AreEqual(0L, zero);
        Check(3, 2, 2, 2);
        Assert.AreEqual(AccessDenied, b.TryRevokeShared(token, other));
        Assert.AreEqual(Success, b.TryRevokeShared(token, a));
        Assert.AreEqual(UnmappedAddress, b.TryRead(0, out _));
        Check(3, 2, 0, 2);
        Assert.AreEqual(Success, a.TryGrantShared(owner, b, 0, ReadOnly, out var second, out _));
        Assert.AreNotEqual(first.Word, second.Word);
        Assert.AreEqual(InvalidHandle, b.TryRevokeShared(token, a));
        Check(3, 2, 2, 2);
        if (sourceFirst) k.Exit(1, a);
        else k.Exit(2, b);
        Check(3, sourceFirst ? 0 : 2, sourceFirst ? 2 : 0, 2);
        var survivor = sourceFirst ? b : a;
        Assert.AreEqual(Success, survivor.TryRead(0, out long word));
        Assert.AreEqual(-7L, word);
        k.Exit(sourceFirst ? 2 : 1, survivor);
        Check(1, 0, 0, 1);
        k.Exit(3, other);
        k.ValidateInvariants();
        Assert.AreEqual((0, 0), (k.CommittedPages, k.ResidentPages));
    }
}
