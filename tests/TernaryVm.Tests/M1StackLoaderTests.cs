using Triad.Architecture;
using Triad.TernaryVm.M1;

namespace TernaryVm.Tests;
/// <summary>Contains m1 stack loader behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class M1StackLoaderTests
{
    private const int W = ExpandedMemoryGeometry.PageWords;
    private const int Top = ExpandedMemoryGeometry.LogicalWords;
    /// <summary>Gets or sets the zero value used by the surrounding test scenario.</summary>
        private static string Zero => new('0',27);
    /// <summary>Verifies image behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
    /// <param name="entry">The entry the scenario value supplied by this test or contract helper.</param>
    /// <param name="result">The result the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static string Image(int count = 1, int entry = 0, string? result = null) =>
        $"TRIADVM 5\nprofile M1\nentry {entry}\n" +
        (result is null ? "" : $"result {result}\n") + $"words {count}\n" +
        string.Concat(Enumerable.Repeat(new string('0',26)+"+\n",count));
    /// <summary>Verifies load behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="kernel">The kernel the scenario value supplied by this test or contract helper.</param>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
    /// <param name="pid">The pid the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    internal static M1ContextMemory Load(M1MemoryKernel kernel,int count = 1,int pid = 1)
    {
        Assert.AreEqual(M1MemoryStatus.Success,kernel.TryLoad(pid,Image(count),out var ctx));
        Assert.IsNotNull(ctx);
        return ctx;
    }
    /// <summary>Verifies ledger behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="k">The k the scenario value supplied by this test or contract helper.</param>
    /// <param name="mapped">The mapped the scenario value supplied by this test or contract helper.</param>
    /// <param name="resident">The resident the scenario value supplied by this test or contract helper.</param>
    
    private static void Ledger(M1MemoryKernel k,int mapped,int resident)
    {
        k.ValidateInvariants();
        Assert.AreEqual(mapped,k.CommittedPages);
        Assert.AreEqual(resident,k.ResidentPages);
    }
    /// <summary>Verifies read behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="address">The address the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
    
    private static void Read(M1ContextMemory c,long address,long value)
    {
        Assert.AreEqual(M1MemoryStatus.Success,c.TryRead(address,out long actual));
        Assert.AreEqual(value,actual);
    }
    /// <summary>Verifies write behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="c">The c the scenario value supplied by this test or contract helper.</param>
    /// <param name="address">The address the scenario value supplied by this test or contract helper.</param>
    /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
        private static void Write(M1ContextMemory c,long address,long value) =>
        Assert.AreEqual(M1MemoryStatus.Success,c.TryWrite(address,value));
    /// <summary>Verifies loader rejects malformed headers counts entries payload and incompatible formats behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void LoaderRejectsMalformedHeadersCountsEntriesPayloadAndIncompatibleFormats(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(8*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        string valid = Image();
        foreach (string bad in new[] {
            "",valid.Replace("TRIADVM 5","TRIADVM 4"),valid.Replace("TRIADVM 5","TRIADVM 6"),
            valid.Replace("profile M1\n",""),valid.Replace("profile M1","profile expanded"),
            valid.Replace("entry 0","entry -1"),valid.Replace("entry 0","entry +0"),
            valid.Replace("entry 0","entry 1"),valid.Replace("entry 0","entry  0"),
            valid.Replace("entry 0","entry 0\0"),valid.Replace("words 1","words 1\0"),
            valid.Replace("words 1","words 0"),valid.Replace("words 1","words 2"),
            valid.Replace("words 1",$"words {Top}"),valid.Replace("words 1","words 999999999999"),
            valid.Replace(Zero[..26]+"+","x"+Zero[..26]),
            valid.Replace(Zero[..26]+"+",Zero[..26]),valid+"\n",valid+Zero+"\n",
            Image(result:"complex"),Image(result:"complexp"),Image(result:"tf<15,12>"),
            valid.Replace("words 1","result tf<21,6>\nresult tf<18,9>\nwords 1")
        })
        {
            Assert.AreEqual(M1MemoryStatus.InvalidImage,k.TryLoad(7,bad,out var ctx),bad);
            Assert.IsNull(ctx);
            Assert.AreEqual(0,k.ContextCount);
            Ledger(k,0,0);
        }
        Assert.AreEqual(M1MemoryStatus.Success,k.TryLoad(7,valid.Replace(Zero[..26]+"+",Zero),out var zero));
        Assert.AreEqual(M1MemoryStatus.Success,zero!.TryFetch(0,out long word));
        Assert.AreEqual(0L,word);
        k.Exit(7,zero);
        foreach (var (format,expected) in new[] {("tf<21,6>",M1ResultFormat.F27),("tf<18,9>",M1ResultFormat.F27Range)})
        {
            Assert.AreEqual(M1MemoryStatus.Success,k.TryLoad(7,Image(2,1,format).Replace("\n","\r\n"),out var c));
            Assert.AreEqual(new M1ActivatedImage(1,2,expected),c!.Image);
            k.Exit(7,c);
        }
        Ledger(k,0,0);
    }
    /// <summary>Verifies image words use full balanced encoding and no legacy decoder dependency behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void ImageWordsUseFullBalancedEncodingAndNoLegacyDecoderDependency(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(2*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        string text = "TRIADVM 5\nprofile M1\nentry 2\nwords 3\n" +
            new string('+',27)+"\n"+new string('-',27)+"\n"+new string('0',26)+"-";
        Assert.AreEqual(M1MemoryStatus.Success,k.TryLoad(1,text,out var c));
        Assert.IsNotNull(c);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryFetch(0,out long word));
        Assert.AreEqual(M1LocalHandle.MaximumWord,word);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryFetch(1,out word));
        Assert.AreEqual(-M1LocalHandle.MaximumWord,word);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryFetch(2,out word));
        Assert.AreEqual(-1L,word);
        Assert.AreEqual(M1MemoryStatus.InvalidProgramCounter,c.TryFetch(3,out _));
        Read(c,3,0);
        Ledger(k,1,1);
        // This reference assembly does not import either existing VM executor.
        Assert.IsFalse(typeof(M1MemoryKernel).Assembly.GetReferencedAssemblies()
            .Any(a => a.Name is "TernaryVm.Core" or "TernaryVm" or "TernaryAlu"));
    }
    /// <summary>Verifies activation rollback after last frame rental and global fit then retry behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void ActivationRollbackAfterLastFrameRentalAndGlobalFitThenRetry(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(3*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var other = k.Create(9);
        Assert.AreEqual(M1MemoryStatus.Success,other.TryReserve(0,1,M1DataRights.ReadWrite,false,out var receipt));
        Write(other,0,81);
        Assert.AreEqual(M1MemoryStatus.MemoryLimitExceeded,k.TryLoad(1,Image(2*W+1),out var denied));
        Assert.IsNull(denied);
        k.Frames.FailAfter(1);
        Assert.AreEqual(M1MemoryStatus.MemoryLimitExceeded,k.TryLoad(1,Image(W+1,W),out denied));
        Assert.IsNull(denied);
        Assert.AreEqual(1,k.ContextCount);
        Ledger(k,1,1); Read(other,0,81);
        Assert.AreEqual(M1MemoryStatus.Success,k.TryLoad(1,Image(W+1,W),out var c));
        Assert.AreEqual(new M1ActivatedImage(W,W+1,M1ResultFormat.Raw),c!.Image);
        Assert.AreEqual(Top,c.StackPointer);
        Assert.AreEqual(Top-W,c.GuardBase);
        Assert.AreEqual(M1MemoryStatus.UnmappedAddress,c.TryObserve(Top-W,out _));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryFetch(W,out long word));
        Assert.AreEqual(1L,word);
        Assert.AreEqual(M1MemoryStatus.InvalidProgramCounter,c.TryFetch(W+1,out _));
        Read(c,W+1,0);
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryWrite(0,4));
        Assert.AreEqual(M1MemoryStatus.ObjectBusy,k.TryLoad(1,Image(),out denied));
        Assert.AreEqual(M1MemoryStatus.MemoryLimitExceeded,c.TryResizeStack(Top-1));
        Assert.AreEqual(Top,c.StackPointer);
        Ledger(k,3,3);
        Assert.AreEqual(M1MemoryStatus.Success,other.TryRelease(receipt));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryResizeStack(Top-1));
        Ledger(k,3,2);
        k.Exit(1,c); k.Exit(9,other);
        Ledger(k,0,0);
    }
    /// <summary>Verifies guard blocks all placement paths and growth rejects new guard collision behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void GuardBlocksAllPlacementPathsAndGrowthRejectsNewGuardCollision(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(8*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var c = Load(k);
        Assert.AreEqual(M1MemoryStatus.StackBounds,c.TryRead(Top-1,out _));
        Assert.AreEqual(M1MemoryStatus.StackBounds,c.TryReserve(Top-W,1,M1DataRights.ReadWrite,false,out _));
        Assert.AreEqual(M1MemoryStatus.StackBounds,c.TryReserve(Top-W,1,M1DataRights.ReadWrite,true,out _));
        Assert.AreEqual(M1HandleStatus.MemoryLimitExceeded,c.Handles.TryInstall(new(25,Top-W,1,1),out _));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryReserve(Top-2*W,1,M1DataRights.ReadWrite,false,out var blocker));
        Write(c,Top-2*W,12);
        Assert.AreEqual(M1MemoryStatus.StackBounds,c.TryResizeStack(Top-1));
        Assert.AreEqual(Top,c.StackPointer);
        Ledger(k,2,2); Read(c,Top-2*W,12);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryRelease(blocker));
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryInstall(new(25,Top-2*W,1,1),out var owner));
        Assert.AreEqual(M1MemoryStatus.StackBounds,c.TryResizeStack(Top-1));
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryPin(owner,out var pin));
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryRelease(ref owner,out _));
        Assert.AreEqual(M1MemoryStatus.StackBounds,c.TryResizeStack(Top-1));
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryUnpin(pin));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryResizeStack(Top-1));
        Assert.AreEqual(M1MemoryStatus.StackBounds,c.TryRead(Top-2,out _)); // stack page slack
        Assert.AreEqual(M1MemoryStatus.StackBounds,c.TryCopy(0,Top-2,2));
        Assert.AreEqual(M1MemoryStatus.StackBounds,c.TryWriteStack(-1,1));
        Assert.AreEqual(M1MemoryStatus.StackBounds,c.TryResizeStack(0));
        Assert.AreEqual(M1MemoryStatus.StackBounds,c.TryResizeStack(long.MaxValue));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryCopyStack(1,1,0));
        Assert.AreEqual(M1MemoryStatus.StackBounds,c.TryCopyStack(2,1,0));
        Assert.AreEqual(M1MemoryStatus.InvalidProgramCounter,c.TryFetch(Top-1,out _));
        Read(c,Top-1,0); Ledger(k,2,1);
    }
    /// <summary>Verifies stack shrink clears partial and full pages and late write failure is atomic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void StackShrinkClearsPartialAndFullPagesAndLateWriteFailureIsAtomic(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(6*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var c = Load(k);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryResizeStack(Top-3*W+2));
        int sp = c.StackPointer;
        Write(c,Top-1,45);
        k.Frames.FailAfter(1);
        Assert.AreEqual(M1MemoryStatus.MemoryLimitExceeded,c.TryCopyStack(W-2,0,W));
        Read(c,sp,0); Read(c,sp+W-2,0); Read(c,Top-1,45);
        Ledger(k,4,2);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryCopyStack(W-2,0,W));
        Ledger(k,4,4);
        Write(c,sp+W,71);
        Write(c,sp+W+1,72);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryResizeStack(sp+W+1));
        Read(c,sp+W+1,72);
        Assert.AreEqual(M1MemoryStatus.StackBounds,c.TryRead(sp+W,out _));
        Ledger(k,3,3);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryResizeStack(sp));
        Read(c,sp,0); Read(c,sp+W,0); Read(c,sp+W+1,72);
        Ledger(k,4,3);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryResizeStack(Top));
        Ledger(k,1,1);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryResizeStack(Top-1));
        Read(c,Top-1,0); Ledger(k,2,1);
    }
    /// <summary>Verifies stack tag spills are protected and owners cannot be dropped or copied behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void StackTagSpillsAreProtectedAndOwnersCannotBeDroppedOrCopied(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(8*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var c = Load(k);
        var foreign = k.Create(2);
        Assert.AreEqual(M1HandleStatus.Success,foreign.Handles.TryInstall(new(25,W,1,1),out var alien));
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryInstall(new(25,W,1,1),out var owner));
        var old = owner;
        Assert.AreEqual(M1MemoryStatus.Success,c.TryResizeStack(Top-W-2));
        Assert.AreEqual(M1MemoryStatus.InvalidHandle,c.TrySpillBorrow(0,alien));
        k.Frames.FailAfter(0);
        Assert.AreEqual(M1MemoryStatus.MemoryLimitExceeded,c.TryMoveToStack(0,ref owner));
        Assert.AreEqual(old,owner);
        Assert.AreEqual(0,c.StackTagCount);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryMoveToStack(0,ref owner));
        Assert.AreEqual(default,owner);
        Assert.AreEqual(M1HandleStatus.InvalidHandle,c.Handles.TryInspect(old,out _,out _));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryLoadStackReference(0,out var borrow));
        Assert.IsNull(borrow.Owner);
        Assert.AreEqual(M1MemoryStatus.Success,c.TrySpillBorrow(1,borrow));
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryReadStack(0,out _));
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryWriteStack(0,0));
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryCopyStack(0,1,1));
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryCopyStack(1,0,1));
        Assert.AreEqual(M1MemoryStatus.AccessDenied,c.TryCopyStack(0,long.MaxValue,1));
        Assert.AreEqual(M1MemoryStatus.OwnershipViolation,c.TryResizeStack(Top));
        Assert.AreEqual(2,c.StackTagCount);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryCopyStack(1,2,1));
        Assert.AreEqual(M1MemoryStatus.InvalidHandle,c.TryLoadStackReference(2,out _));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryWriteStack(1,borrow.Word));
        Assert.AreEqual(M1MemoryStatus.InvalidHandle,c.TryLoadStackReference(1,out _));
        Assert.AreEqual(M1MemoryStatus.Success,c.TrySpillBorrow(1,borrow));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryTakeStackOwner(0,out owner));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryLoadStackReference(0,out var empty));
        Assert.AreEqual(default,empty);
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryRelease(ref owner,out _));
        Assert.AreEqual(M1MemoryStatus.InvalidHandle,c.TryLoadStackReference(1,out _));
        int sp = c.StackPointer;
        Assert.AreEqual(M1MemoryStatus.Success,c.TryResizeStack(Top));
        Assert.AreEqual(0,c.StackTagCount);
        Assert.AreEqual(M1MemoryStatus.Success,c.TryResizeStack(sp));
        Read(c,sp+1,0);
        k.Exit(1,c); k.Exit(2,foreign);
        Ledger(k,0,0);
    }
    /// <summary>Verifies stack crosses region boundary without renting frames and exit clears owners behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="modeled">The modeled the scenario value supplied by this test or contract helper.</param>
    /// <param name="profile">The profile the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void StackCrossesRegionBoundaryWithoutRentingFramesAndExitClearsOwners(bool modeled, bool profile)
    {
        var k = new M1MemoryKernel(735*W, modeled ? M1PageMode.Modeled : M1PageMode.Host, profile);
        var c = Load(k);
        int sp = Top-730*W+1;
        Assert.AreEqual(M1MemoryStatus.Success,c.TryResizeStack(sp));
        Assert.AreEqual(3,c.RegionCount);
        Ledger(k,731,1);
        Assert.AreEqual(M1HandleStatus.Success,c.Handles.TryInstall(new(25,W,1,1),out var owner));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryMoveToStack(0,ref owner));
        Assert.AreEqual(M1MemoryStatus.Success,c.TryLoadStackReference(0,out var borrow));
        k.Exit(1,c);
        Assert.AreEqual(M1HandleStatus.InvalidHandle,c.Handles.TryInspect(borrow,out _,out _));
        Assert.AreEqual(M1MemoryStatus.InvalidHandle,c.TryResizeStack(Top));
        var fresh = Load(k);
        Assert.AreEqual(Top,fresh.StackPointer);
        Assert.AreEqual(0,fresh.StackTagCount);
        Assert.AreNotSame(c.Incarnation,fresh.Incarnation);
        Ledger(k,1,1);
    }
}
