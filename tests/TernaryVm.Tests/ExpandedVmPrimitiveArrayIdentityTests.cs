using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm primitive array identity behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmPrimitiveArrayIdentityTests
{
    /// <summary>Verifies primitive backing lifecycle and mixed kinds behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void PrimitiveBackingLifecycleAndMixedKinds()
    {
        foreach (int tag in Enumerable.Range(1, 27)
                     .Append(ExpandedVmMemoryProfile.TritArrayTag)
                     .Append(ExpandedVmMemoryProfile.BoolArrayTag)
                     .Append(ExpandedVmMemoryProfile.CharArrayTag))
        foreach (bool fixedCapacity in new[] { false, true })
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            Assert.IsNull(heap.CreatePrimitiveArrayIdentity(2, 6, tag, fixedCapacity, out var id));
            Assert.AreEqual(2, heap.LiveCount);
            Assert.IsNull(heap.CreateArrayIdentity(2, 6, false, out var text));
            Assert.AreEqual(24, heap.LiveWords);
            Assert.IsNull(heap.PrimitiveArrayIdentitySize(id, tag, out int length, out int capacity));
            Assert.AreEqual(2, length);
            Assert.AreEqual(6, capacity);
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.PrimitiveArrayIdentitySize(id, 30, out _, out _));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.PrimitiveArrayIdentitySize(text, tag, out _, out _));
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch, heap.ArrayIdentitySize(id, out _, out _));
            var handle = ExpandedVmHandle.Unpack(id);
            var backing = ExpandedVmHandle.Unpack(heap.Read(handle, 1));
            Assert.AreEqual(FromInt64(fixedCapacity ? -tag : tag), heap.Read(backing, 3));
            Assert.AreEqual(FromInt64(0), heap.Read(backing, 4));
            Assert.IsFalse(heap.TryRelease(id));
            Assert.IsFalse(heap.TryRelease(backing.Pack()));
            Assert.IsNull(heap.ArrayIdentityReference(id, 1));
            Assert.AreEqual(FromInt64(2), heap.Read(handle, 0));
            Assert.AreEqual(FromInt64(1), heap.Read(backing, 0));
            Assert.IsNull(heap.ArrayIdentityReference(id, -1));
            Assert.AreEqual(FromInt64(1), heap.Read(backing, 0));
            heap.ValidateAllocationInvariants();
            Assert.IsNull(heap.ArrayIdentityReference(id, -1));
            Assert.AreEqual(12, heap.LiveWords);
            Assert.IsNull(heap.ArrayIdentityReference(text, -1));
            heap.ValidateAllocationInvariants();
            Assert.AreEqual(0, heap.LiveWords);
            Assert.AreEqual(0, heap.LiveCount);
            Assert.AreEqual(0, heap.ResidentPages);
        }
    }
    /// <summary>Verifies trit and bool tags are distinct and malformed descriptors are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TritAndBoolTagsAreDistinctAndMalformedDescriptorsAreRejected()
    {
        foreach (int tag in new[] { ExpandedVmMemoryProfile.TritArrayTag, ExpandedVmMemoryProfile.BoolArrayTag })
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            Assert.IsNull(heap.CreatePrimitiveArrayIdentity(1, 3, tag, false, out var id));
            Assert.AreEqual(2, heap.LiveCount);
            var identity = ExpandedVmHandle.Unpack(id);
            var backing = ExpandedVmHandle.Unpack(heap.Read(identity, 1));
            Assert.AreEqual(FromInt64(tag), heap.Read(backing, 3));
            Assert.AreEqual(FromInt64(0), heap.Read(backing, 4));

            long otherTag = tag == ExpandedVmMemoryProfile.TritArrayTag
                ? ExpandedVmMemoryProfile.BoolArrayTag
                : ExpandedVmMemoryProfile.TritArrayTag;
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch,
                heap.PrimitiveArrayIdentitySize(id, otherTag, out _, out _));
            foreach (long invalidTag in new long[] { 0, 32, 80, 82, 83 })
            {
                heap.Write(backing, 3, FromInt64(invalidTag));
                Assert.AreEqual(TernaryVmTrap.InvalidEncoding,
                    heap.PrimitiveArrayIdentitySize(id, tag, out _, out _), $"tag {invalidTag}");
            }

            heap.Write(backing, 3, FromInt64(tag));
            Assert.IsNull(heap.ArrayIdentityReference(id, -1));
            heap.ValidateAllocationInvariants();
            Assert.AreEqual(0, heap.LiveWords);
            Assert.AreEqual(0, heap.LiveCount);
        }

        foreach (long invalidTag in new long[] { 0, -28, -29, -30, -31, 32, 80, 82, 83 })
        {
            var heap = new ExpandedVmHeap(enableStringOwnership: true);
            Assert.AreEqual(TernaryVmTrap.BufferTypeMismatch,
                heap.CreatePrimitiveArrayIdentity(1, 3, invalidTag, false, out var result), $"tag {invalidTag}");
            Assert.AreEqual(FromInt64(0), result);
            Assert.AreEqual(0, heap.LiveWords);
            Assert.AreEqual(0, heap.LiveCount);
            Assert.AreEqual(0, heap.ResidentPages);
            heap.ValidateAllocationInvariants();
        }
    }
    /// <summary>Verifies primitive backing allocation failure is atomic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PrimitiveBackingAllocationFailureIsAtomic()
    {
        foreach (var heap in new[] {
            new ExpandedVmHeap(endExclusive: 11, enableStringOwnership: true),
            new ExpandedVmHeap(identifierCount: 1, enableStringOwnership: true) })
        {
            Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded,
                heap.CreatePrimitiveArrayIdentity(2, 6, 12, false, out var result));
            Assert.AreEqual(FromInt64(0), result);
            Assert.AreEqual(0, heap.LiveWords);
            Assert.AreEqual(0, heap.LiveCount);
            Assert.AreEqual(0, heap.ResidentPages);
            heap.ValidateAllocationInvariants();
        }
    }
}
