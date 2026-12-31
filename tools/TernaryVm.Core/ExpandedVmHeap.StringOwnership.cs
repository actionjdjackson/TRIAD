using static Triad.TernaryVm.TernaryVmInteger;

namespace Triad.TernaryVm;

/// <summary>
/// Handles reference-counted lifetime and explicit copying of protected strings.
/// </summary>
public sealed partial class ExpandedVmHeap
{
    // HREF validates operation, live identity, trusted kind and the
    // ownership word and descriptor. It deliberately does not scan text:
    // HSTRCHECK is the complete UTF-9T payload validation service.
    internal TernaryVmTrap? StringReference(TritNumber reference, long operation)
    {
        if (managedStrings is null || operation is < -1 or > 1)
            return TernaryVmTrap.InvalidSystemCall;
        if (Zero.Equals(reference)) return null;
        if (DescribeString(reference, out var descriptor) is { } fault) return fault;
        var handle = descriptor.Handle;
        if (ExpandedVmOwnershipWord.Plan(Read(handle, 0), operation, out var plan) is { } invalid)
            return invalid;
        switch (plan.Action)
        {
            case ExpandedVmOwnershipAction.None:
                return null;
            case ExpandedVmOwnershipAction.Write:
                // The positive existing count resides in a physical frame.
                // Replacement cannot require a new frame.
                Write(handle, 0, plan.Word!);
                return null;
            case ExpandedVmOwnershipAction.Reclaim:
                // Strings are leaf objects. There are no child obligations;
                // the allocator clears/unmaps the complete physical extent
                // and advances or retires the identifier on future reuse.
                ReleaseExtent(handle);
                return null;
            default:
                throw new InvalidOperationException("Unknown ownership plan.");
        }
    }

    // The new guest array profile extends HREF to either trusted kind.
    // Validate the whole signed mode before inspecting the reference.
    // Zero remains a generic ownership no-op, not an array dereference.
    internal TernaryVmTrap? ManagedObjectReference(TritNumber reference, long operation, bool enableArrayIdentities = false)
    {
        if (managedStrings is null || operation is < -1 or > 1)
            return TernaryVmTrap.InvalidSystemCall;
        if (Zero.Equals(reference)) return null;
        if (!TryGetLiveHandle(reference, out var handle, out _))
            return TernaryVmTrap.MemoryBounds;
        if (enableArrayIdentities && arrayIdentities?.Contains(handle) == true)
            return ArrayIdentityReference(reference, operation);
        return IsManagedStringArray(handle)
            ? ManagedStringArrayReference(reference, operation)
            : StringReference(reference, operation);
    }

    /// <summary>
    /// Validate the source and allocate a distinct managed string with the same encoded
    /// contents.
    /// </summary>
    internal TernaryVmTrap? CopyManagedString(TritNumber source, out TritNumber reference)
    {
        reference = Zero;
        if (managedStrings is null) return TernaryVmTrap.InvalidSystemCall;
        if (ValidatedString(source, out var descriptor) is { } fault) return fault;
        return CreateValidatedString(descriptor.Scalars, descriptor.Units, descriptor.Words,
            w => ToInt64(Read(descriptor.Handle, descriptor.HeaderWords + w)), out reference);
    }
}
