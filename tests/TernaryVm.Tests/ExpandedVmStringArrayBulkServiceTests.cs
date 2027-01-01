using Triad.TernaryVm;
using static Triad.TernaryVm.TernaryVmInteger;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm string array service behavior and validates the documented test or verification contract.</summary>

public sealed partial class ExpandedVmStringArrayServiceTests
{
    /// <summary>Verifies guest bulk push policies preserve all registers and parent identity behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void GuestBulkPushPoliciesPreserveAllRegistersAndParentIdentity()
    {
        foreach (var (policy, initial, expected) in new[] {
            (0L, 5, 5), (1L, 2, 4), (2L, 2, 4), (3L, 2, 6), (-1L, 2, 6)
        })
        foreach (bool profile in new[] { false, true })
        {
            string setup = CallSetup(3676, ToInt64(Parent), ToInt64(Parent), policy);
            var vm = Machine(setup + "SYS 13\nHALT", profile: profile, adaptive: policy == -1, bulk: true);
            var heap = vm.Heap;
            Assert.IsNull(heap.CreateManagedStringArray(2, initial, policy == 0, out var a));
            Assert.AreEqual(Parent, a);
            Assert.AreEqual(Child, NewString(heap, "A😀"));
            Assert.IsNull(heap.StoreManagedStringElement(a, 0, Child));
            Assert.IsNull(heap.ManagedStringArrayReference(a, 1));
            Success(vm, Pause(vm, setup));
            Assert.IsNull(heap.ManagedStringArraySize(a, out int length, out int capacity));
            Assert.AreEqual(4, length);
            Assert.AreEqual(expected, capacity);
            Assert.AreEqual(policy == 0 ? -82L : 82L, ToInt64(heap.Read(H(a), 3)));
            Assert.AreEqual(2L, Count(heap, a));
            Assert.AreEqual(3L, Count(heap, Child));
            CollectionAssert.AreEqual(new[] { Child, Zero, Child, Zero },
                Enumerable.Range(0, 4).Select(i => heap.Read(H(a), 4 + i)).ToArray());
            Assert.AreEqual(2, heap.LiveCount);
            Assert.AreEqual(TernaryVmStopReason.Halted, vm.Run(1));
            Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
            Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
            Assert.IsNull(heap.StringReference(Child, -1));
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies guest bulk pop returns only r3 and transfers saturated child counts behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestBulkPopReturnsOnlyR3AndTransfersSaturatedChildCounts()
    {
        foreach (int remove in new[] { 0, 2, 3 })
        {
            string setup = CallSetup(3677, ToInt64(Parent), remove, 4294967296L);
            var vm = Machine(setup + "SYS 13\nHALT", adaptive: false, bulk: true);
            var heap = vm.Heap;
            Assert.IsNull(heap.CreateManagedStringArray(3, 5, true, out var a));
            Assert.AreEqual(Parent, a);
            Assert.AreEqual(Child, NewString(heap, "A"));
            Assert.IsNull(heap.StoreManagedStringElement(a, 0, Child));
            Assert.IsNull(heap.StoreManagedStringElement(a, 2, Child));
            Assert.IsNull(heap.ManagedStringArrayReference(a, 1));
            heap.Write(H(Child), 0, FromInt64(ExpandedVmOwnershipWord.MaximumCount));
            var suffix = Success(vm, Pause(vm, setup), 3).Registers[3];
            Assert.AreEqual(new ExpandedVmHandle(2, 1), H(suffix));
            Assert.AreEqual(ExpandedVmOwnershipWord.MaximumCount, Count(heap, Child));
            heap.Write(H(Child), 0, FromInt64(3));
            Assert.AreEqual(1L, Count(heap, suffix));
            Assert.AreEqual(2L, Count(heap, a));
            Assert.IsNull(heap.ManagedStringArraySize(a, out int length, out int capacity));
            Assert.AreEqual(3 - remove, length);
            Assert.AreEqual(5, capacity);
            Assert.AreEqual(-82L, ToInt64(heap.Read(H(a), 3)));
            Assert.IsNull(heap.ManagedStringArraySize(suffix, out length, out capacity));
            Assert.AreEqual(remove, length);
            Assert.AreEqual(remove, capacity);
            Assert.AreEqual(82L, ToInt64(heap.Read(H(suffix), 3)));
            var original = new[] { Child, Zero, Child };
            for (int i = 0; i < 5; i++)
                Assert.AreEqual(i < 3 - remove ? original[i] : Zero, heap.Read(H(a), 4 + i));
            for (int i = 0; i < remove; i++)
                Assert.AreEqual(original[3 - remove + i], heap.Read(H(suffix), 4 + i));
            Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
            Assert.IsNull(heap.ManagedStringArrayReference(a, -1));
            Assert.IsNull(heap.ManagedStringArrayReference(suffix, -1));
            Assert.IsNull(heap.StringReference(Child, -1));
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies guest bulk capabilities fail closed and adaptive is independent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestBulkCapabilitiesFailClosedAndAdaptiveIsIndependent()
    {
        Assert.ThrowsExactly<ArgumentException>(() => Machine("HALT", arrays: false, bulk: true));
        foreach (int selector in new[] { 3676, 3677 })
        {
            FaultCall(selector, TernaryVmTrap.InvalidSystemCall, ToInt64(Parent),
                ToInt64(Parent), 0, seed: heap => Seed(heap));
            FaultCall(selector, TernaryVmTrap.InvalidSystemCall, arrays: false);
            FaultCall(selector, TernaryVmTrap.InvalidSystemCall, arrays: false, owned: false, strings: false);
            FaultCall(4294967296L + selector, TernaryVmTrap.InvalidSystemCall, bulk: true);
        }
        FaultCall(3678, TernaryVmTrap.InvalidSystemCall, bulk: true);
        // Adaptive must be enabled even when the array would fit as-is.
        FaultCall(3676, TernaryVmTrap.InvalidSystemCall, ToInt64(Parent),
            ToInt64(Parent), -1, seed: heap => Seed(heap), adaptive: false, bulk: true);
        FaultCall(3676, TernaryVmTrap.InvalidSystemCall, ToInt64(Parent),
            ToInt64(Parent), -1, seed: heap => Seed(heap, occupied: false, length: 0),
            adaptive: false, bulk: true);
    }
    /// <summary>Verifies guest bulk validates wide policies counts and both parent identities behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestBulkValidatesWidePoliciesCountsAndBothParentIdentities()
    {
        foreach (long policy in new[] { -2L, 4L, 4294967296L, -4294967297L })
            FaultCall(3676, TernaryVmTrap.InvalidSystemCall, ToInt64(Parent),
                ToInt64(Parent), policy, seed: heap => Seed(heap), bulk: true);
        foreach (long count in new[] { -1L, 2L, 4294967296L, -4294967296L })
            FaultCall(3677, TernaryVmTrap.IndexOutOfBounds, ToInt64(Parent),
                count, 19, seed: heap => Seed(heap), bulk: true);
        foreach (int selector in new[] { 3676, 3677 })
        {
            FaultCall(selector, TernaryVmTrap.MemoryBounds, bulk: true);
            FaultCall(selector, TernaryVmTrap.MemoryBounds, ToInt64(Parent), bulk: true);
            FaultCall(selector, TernaryVmTrap.BufferTypeMismatch, ToInt64(Parent),
                seed: heap => NewString(heap, "A"), bulk: true);
        }
        FaultCall(3676, TernaryVmTrap.MemoryBounds, ToInt64(Parent), 0,
            seed: heap => Seed(heap), bulk: true);
        FaultCall(3676, TernaryVmTrap.BufferTypeMismatch, ToInt64(Parent), ToInt64(Child),
            seed: heap => Seed(heap), bulk: true);
        FaultCall(3676, TernaryVmTrap.IndexOutOfBounds, ToInt64(Parent), ToInt64(Parent), 3,
            seed: heap =>
            {
                Assert.IsNull(heap.CreateManagedStringArray(1, 1, true, out var parent));
                Assert.AreEqual(Parent, parent);
            }, bulk: true);
    }
    /// <summary>Verifies guest bulk aggregate overflow and corrupt suffix preserve every word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestBulkAggregateOverflowAndCorruptSuffixPreserveEveryWord()
    {
        foreach (bool overflow in new[] { false, true })
        {
            string setup = CallSetup(overflow ? 3676 : 3677, ToInt64(Parent),
                overflow ? ToInt64(Parent) : 2, 3);
            var vm = Machine(setup + "SYS 13\nHALT", bulk: true);
            var heap = vm.Heap;
            Seed(heap, length: 2, capacity: 2);
            Assert.IsNull(heap.StoreManagedStringElement(Parent, 1, Child));
            if (overflow)
                heap.Write(H(Child), 0, FromInt64(ExpandedVmOwnershipWord.MaximumCount - 1));
            else
                heap.Write(H(Parent), 5, Parent); // typed kind violation in later slot
            var words = Enumerable.Range(0, 6).Select(i => heap.Read(H(Parent), i)).ToArray();
            var child = heap.Read(H(Child), 0);
            Fault(vm, Pause(vm, setup), overflow ? TernaryVmTrap.ArithmeticOverflow : TernaryVmTrap.BufferTypeMismatch);
            CollectionAssert.AreEqual(words, Enumerable.Range(0, 6).Select(i => heap.Read(H(Parent), i)).ToArray());
            Assert.AreEqual(child, heap.Read(H(Child), 0));
        }
    }
    /// <summary>Verifies guest bulk logical exhaustion preserves registers graph and extent behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestBulkLogicalExhaustionPreservesRegistersGraphAndExtent()
    {
        foreach (bool pop in new[] { false, true })
        {
            int length = pop ? 500 : 250;
            string setup = CallSetup(pop ? 3677 : 3676, ToInt64(Parent),
                pop ? length : ToInt64(Parent), -1);
            // One logical heap page. All new candidate extents exceed the
            // free space while the old allocation remains live.
            var vm = Machine(setup + "SYS 13\nHALT", stackLimit: 3 * Page, bulk: true);
            Seed(vm.Heap, length: length, capacity: length);
            var heap = vm.Heap;
            Fault(vm, Pause(vm, setup), TernaryVmTrap.MemoryLimitExceeded);
            Assert.AreEqual(2L, Count(heap, Child));
            Assert.AreEqual(1L, Count(heap, Parent));
            Assert.AreEqual(Child, heap.Read(H(Parent), 4));
            Assert.IsNull(heap.ManagedStringArraySize(Parent, out int actualLength, out int capacity));
            Assert.AreEqual(length, actualLength);
            Assert.AreEqual(length, capacity);
            Assert.IsNull(heap.ManagedStringArrayReference(Parent, -1));
            Assert.IsNull(heap.StringReference(Child, -1));
            Reclaimed(vm);
        }
    }
    /// <summary>Verifies guest bulk lifecycle resumes at instruction boundaries and reclaims every owner behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GuestBulkLifecycleResumesAtInstructionBoundariesAndReclaimsEveryOwner()
    {
        string source = ConstructString("A😀") + """
            MOV r6, r0
            LI r0, 2
            LI r2, 2
            LI r3, 82
            LI r5, 3664
            SYS 13
            MOV r7, r0
            LI r2, 1
            MOV r3, r6
            LI r5, 3667
            SYS 13
            MOV r2, r7
            LI r3, -1
            LI r5, 3676
            SYS 13
            LI r2, 2
            LI r5, 3677
            SYS 13
            MOV r8, r3
            MOV r0, r6
            LI r2, -1
            LI r5, 3663
            SYS 13
            MOV r0, r7
            SYS 13
            MOV r0, r8
            LI r2, 1
            LI r5, 3666
            SYS 13
            MOV r6, r3
            LI r2, -1
            LI r5, 3663
            SYS 13
            MOV r0, r6
            LI r2, 1
            LI r5, 3658
            SYS 13
            MOV r4, r3
            LI r2, -1
            LI r5, 3663
            SYS 13
            MOV r0, r4
            HALT
            """;
        long? steps = null;
        foreach (bool profile in new[] { false, true })
        {
            var vm = Machine(source, profile: profile, bulk: true);
            while (vm.State is not (TernaryVmState.Halted or TernaryVmState.Trapped) && vm.MachineSteps < 10000)
                vm.Run(1);
            Assert.AreEqual(TernaryVmState.Halted, vm.State);
            Assert.AreEqual(0x1F600L, ToInt64(vm.Snapshot().Registers[0]));
            if (steps is { } expected) Assert.AreEqual(expected, vm.MachineSteps);
            steps = vm.MachineSteps;
            Reclaimed(vm);
        }
    }
}
