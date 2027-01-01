using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm frame pool behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmFramePoolTests
{
    private static readonly TritNumber Zero = TritNumber.Parse(new string('0', 27));
    private static readonly TritNumber One = TritNumber.Parse(new string('0', 26) + "+");
    /// <summary>Verifies frames are independent and initially zero behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FramesAreIndependentAndInitiallyZero()
    {
        var pool = new ExpandedVmFramePool();
        Assert.IsTrue(pool.TryAllocate(out int a));
        Assert.IsTrue(pool.TryAllocate(out int b));
        Assert.AreNotEqual(a, b);
        Assert.AreEqual(1458, pool.ResidentWords);
        pool.Write(a, 728, One);
        Assert.AreEqual(One, pool.Read(a, 728));
        Assert.AreEqual(Zero, pool.Read(b, 728));
        Assert.AreEqual(Zero, pool.Read(a, 0));
    }
    /// <summary>Verifies exhaustion and reuse preserve accounting behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExhaustionAndReusePreserveAccounting()
    {
        var pool = new ExpandedVmFramePool();
        for (int i = 0; i < 729; i++)
        {
            Assert.IsTrue(pool.TryAllocate(out int frame));
            Assert.AreEqual(i, frame);
            pool.Write(frame, 728, One);
        }
        Assert.IsFalse(pool.TryAllocate(out int failed));
        Assert.AreEqual(-1, failed);
        Assert.AreEqual(729, pool.AllocatedFrames);
        Assert.AreEqual(0, pool.FreeFrames);
        Assert.AreEqual(531441, pool.ResidentWords);
        pool.Release(364);
        Assert.IsTrue(pool.TryAllocate(out int reused));
        Assert.AreEqual(364, reused);
        for (int offset = 0; offset < 729; offset++)
            Assert.AreEqual(Zero, pool.Read(reused, offset));
        Assert.AreEqual(One, pool.Read(365, 728));
        for (int i = 0; i < 729; i++) pool.Release(i);
        Assert.AreEqual(0, pool.AllocatedFrames);
        Assert.AreEqual(729, pool.FreeFrames);
        Assert.AreEqual(0, pool.ResidentWords);
    }
    /// <summary>Verifies invalid operations do not change payload or accounting behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InvalidOperationsDoNotChangePayloadOrAccounting()
    {
        var pool = new ExpandedVmFramePool();
        Assert.IsTrue(pool.TryAllocate(out int frame));
        pool.Write(frame, 0, One);
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => pool.Read(-1, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => pool.Read(729, 0));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => pool.Write(frame, 729, Zero));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => pool.Read(frame, -1));
        Assert.ThrowsExactly<ArgumentException>(() => pool.Write(frame, 0, TritNumber.Parse("+")));
        Assert.ThrowsExactly<InvalidOperationException>(() => pool.Read(1, 0));
        Assert.ThrowsExactly<InvalidOperationException>(() => pool.Write(1, 0, One));
        Assert.ThrowsExactly<InvalidOperationException>(() => pool.Release(1));
        Assert.AreEqual(One, pool.Read(frame, 0));
        Assert.AreEqual(1, pool.AllocatedFrames);
        pool.Release(frame);
        Assert.ThrowsExactly<InvalidOperationException>(() => pool.Release(frame));
        Assert.ThrowsExactly<InvalidOperationException>(() => pool.Read(frame, 0));
        Assert.AreEqual(0, pool.AllocatedFrames);
    }
}
