using Triad.TernaryVm.M1;
using static Triad.TernaryVm.M1.M1HandleStatus;

namespace TernaryVm.Tests;
/// <summary>Contains m1 modeled handle behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1ModeledHandleTests
{
    /// <summary>Verifies ok behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="status">The status the scenario value supplied by this test or contract helper.</param>
        private static void Ok(M1HandleStatus status) => Assert.AreEqual(Success, status);
    /// <summary>Verifies overlap and pinned orphan preserve duplicate edges across slot reuse behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void OverlapAndPinnedOrphanPreserveDuplicateEdgesAcrossSlotReuse()
    {
        var k = new M1MemoryKernel(729*4, M1PageMode.Modeled, true);
        var c = k.Create(1);
        var t = c.Handles;
        var map = c.HandleMap!;
        Ok(t.TryInstall(new(int.MaxValue,727,3,3), [0,1], out var parent));
        Ok(t.TryInstall(new(1,50,1,1), [0], out var child));
        Ok(t.TryStoreOwning(parent, [new(0,child), new(1,child)]));
        Assert.AreEqual(3L, map.Owners(2));
        var before = map.Store.Usage;
        Assert.AreEqual(OwnershipViolation, t.TryStoreOwning(child,0,parent));
        Assert.AreEqual(MemoryLimitExceeded, t.TryInstall(new(1,50,1,0),out _));
        Assert.AreEqual(before.Writes, map.Store.Usage.Writes);
        Ok(t.TryRelocate(parent,728));
        Assert.AreEqual(new M1ObjectDescriptor(int.MaxValue,728,3,3), map.Descriptor(1));
        Assert.IsFalse(map.TryField(727,out _));
        foreach (int i in new[]{728,729})
        {
            Assert.IsTrue(map.TryField(i,out long word));
            Assert.AreEqual(child.Word,word);
        }
        Ok(t.TryPin(parent,out var pin));
        Ok(t.TryPin(parent,out var second));
        Ok(t.TryRelease(ref child,out _));
        var stale = parent;
        Ok(t.TryRelease(ref parent,out _));
        Ok(t.TryInstall(new(2,60,1,1),out var replacement));
        Assert.AreEqual(2, map.Generation(1));
        Assert.AreEqual(InvalidHandle,t.TryBorrow(stale,out _));
        Assert.AreEqual(2L,map.Pins(1));
        Ok(t.TryLoadOwningPin(pin,1,out var borrowed));
        Ok(t.TryInspect(borrowed,out _,out long count));
        Assert.AreEqual(2L,count);
        Ok(t.TryUnpin(second));
        Assert.AreEqual(1L,map.Pins(1));
        k.ValidateInvariants();
        Ok(t.TryUnpin(pin));
        Assert.AreEqual(InvalidHandle,t.TryBorrow(borrowed,out _));
        Ok(t.TryRelease(ref replacement,out _));
        Assert.AreEqual(2L,map.Store.Usage.ActiveWords);
        Assert.AreEqual(0,k.CommittedPages);
        k.Exit(1,c);
        Assert.AreEqual(0L,map.Store.Usage.AllocatedBlockWords);
    }
    /// <summary>Verifies protected words control lookup and malformed records fail closed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ProtectedWordsControlLookupAndMalformedRecordsFailClosed()
    {
        var k = new M1MemoryKernel(729, M1PageMode.Modeled,true);
        var c = k.Create(1);
        var t = c.Handles;
        var store = c.HandleMap!.Store;
        Ok(t.TryInstall(new(27,0,2,2), [0], out var a));
        Assert.AreEqual(9L,store.Usage.ActiveWords);
        long at = M1ModeledHandles.Object(1);
        Assert.IsTrue(store.TryWriteObject(at,new(81,0,2,1)));
        Ok(t.TryInspect(a,out var d,out _));
        Assert.AreEqual(new M1ObjectDescriptor(81,0,2,1),d);
        foreach (long address in new[]{0L,1L,2L,at+2,M1ModeledHandles.Field(0)})
        {
            long[] saved = new long[1];
            Assert.IsTrue(store.TryRead(address,saved));
            Assert.IsTrue(store.TryWrite(address,[0]));
            Assert.ThrowsExactly<InvalidOperationException>(() => t.TryReadWord(a,0,out _));
            Assert.IsTrue(store.TryWrite(address,saved));
        }
        Assert.AreEqual(OwnershipViolation,t.TryWriteWord(a,0,1));
        k.ValidateInvariants();
        k.Exit(1,c);
        Assert.AreEqual(0L,store.Usage.ActiveWords);
    }
    /// <summary>Verifies allocation traffic and nonwrapping generation behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AllocationTrafficAndNonwrappingGeneration()
    {
        var k = new M1MemoryKernel(729, M1PageMode.Modeled,true);
        var c = k.Create(1);
        var map = c.HandleMap!;
        var t = c.Handles;
        Assert.IsTrue(map.Store.TryWrite(0,[M1LocalHandle.MaximumGeneration-1]));
        Ok(t.TryInstall(new(1,0,1,1),out var a));
        Assert.AreEqual(7L,map.Store.Usage.ActiveWords);
        Assert.AreEqual(7L,map.Store.Usage.Reads);
        Assert.AreEqual(8L,map.Store.Usage.Writes);
        Ok(t.TryInspect(a,out _,out _));
        Assert.AreEqual(1L,map.Checks);
        Assert.AreEqual(14L,map.Store.Usage.Reads);
        Ok(t.TryRelease(ref a,out _));
        Assert.AreEqual(1,t.RetiredCount);
        Ok(t.TryInstall(new(2,0,1,1),out var b));
        Assert.AreEqual(new M1LocalHandle(2,1).Pack(),b.Word);
        k.ValidateInvariants();
        k.Exit(1,c);
        Assert.AreEqual(0L,map.Store.Usage.ActiveWords);
    }
}
