namespace Triad.TernaryVm.M1;

/// <summary>
/// Context-side downward-growing stack, guard page and protected reference-slot operations.
/// </summary>
internal sealed partial class M1ContextMemory
{
    // Only an activated M1 image has a stack/guard. Data-only fixtures retain
    // the full address space. Each stack mapping is a private one-page extent.
    internal M1ActivatedImage? Image { get; private set; }
    internal bool StackActive => Image.HasValue;
    private int hostStackPointer = Top;
    internal int StackPointer
    {
        get => Execution is null ? hostStackPointer : checked(Top - (int)Execution.Word(M1ExecutionMap.StackUsed));
        private set
        {
            if (Execution is null) hostStackPointer = value;
            else Execution.Write(M1ExecutionMap.StackUsed, [Top - value]);
        }
    }
    private int GuardPage => StackPointer / Width - 1;
    internal int? GuardBase => StackActive ? GuardPage * Width : null;
    private readonly Dictionary<int, M1ReferenceWord> stackTags = new();
    internal int StackTagCount => stackTags.Count;

    /// <summary>
    /// Activate a validated code-only image with an empty stack and an unmapped highest-page
    /// guard.
    /// </summary>
    internal void ActivateImage(M1ActivatedImage image)
    {
        if (Closed || StackActive || codeLength == 0 || image.CodeWords != codeLength ||
            image.EntryPoint < 0 || image.EntryPoint >= codeLength ||
            AtPage(Top / Width - 1) is not null || MappedPages != (codeLength + Width - 1) / Width)
            throw new InvalidOperationException("Activation needs a fresh, validated code-only context.");
        Image = image;
    }

    /// <summary>
    /// Identify addresses in the guard or unused prefix of the lowest stack page, which raw
    /// accesses must not reach.
    /// </summary>
    private bool InGuardOrStackSlack(long address) =>
        StackActive && address >= GuardPage * Width && address < StackPointer;

    /// <summary>
    /// Store the protected tag witness and, in modeled mode, its kind at the stack word's
    /// metadata address.
    /// </summary>
    private void SetStackTag(int address, M1ReferenceWord value)
    {
        Execution?.Write(M1ExecutionMap.Tags + address, [M1ExecutionMap.Kind(value)]);
        stackTags[address] = Execution is null ? value : value with { Word = 0 };
    }

    /// <summary>
    /// Remove a stack tag and clear its modeled metadata word if present.
    /// </summary>
    private void RemoveStackTag(int address)
    {
        if (stackTags.Remove(address)) Execution?.Clear(M1ExecutionMap.Tags + address, 1);
    }

    /// <summary>
    /// Resolve a stack tag from its host witness and authoritative modeled kind and payload
    /// in modeled mode.
    /// </summary>
    private bool TryStackTag(int address, out M1ReferenceWord value)
    {
        bool found = stackTags.TryGetValue(address, out value);
        if (Execution is null) return found;
        long kind = Execution.Word(M1ExecutionMap.Tags + address);
        long payload = found ? AtPage(address / Width)!.Frame![address % Width] : 0;
        value = M1ExecutionMap.Decode(payload, kind, value);
        return found;
    }

    /// <summary>
    /// Determine whether an active stack address contains an owning reference that cannot be
    /// overwritten numerically.
    /// </summary>
    private bool IsOwningStackWord(int address) =>
        address >= StackPointer && TryStackTag(address, out var tag) && tag.Owner is not null;

    /// <summary>
    /// Remove all tag witnesses in a released half-open address interval.
    /// </summary>
    private void ClearStackTags(int start, int end)
    {
        foreach (int address in stackTags.Keys.Where(a => a >= start && a < end).ToArray())
            RemoveStackTag(address);
    }

    // Trusted absolute SP transition. Whole-page commitments (not frames) are
    // acquired on growth. No guest register or instruction binding is made.
    internal M1MemoryStatus TryResizeStack(long pointer)
    {
        if (Closed) return M1MemoryStatus.InvalidHandle;
        if (!StackActive || pointer < Width || pointer > Top) return M1MemoryStatus.StackBounds;
        int next = (int)pointer;
        int oldFirst = StackPointer / Width, newFirst = next / Width;
        if (next < StackPointer)
        {
            // The new guard and every newly consumed stack page must be absent.
            for (int p = newFirst - 1; p < oldFirst; p++)
                if (AtPage(p) is not null) return M1MemoryStatus.StackBounds;
            int missing = oldFirst - newFirst;
            if (!CanMap(missing)) return M1MemoryStatus.MemoryLimitExceeded;
            for (int p = newFirst; p < oldFirst; p++)
                if (Reserve(p, 1, M1DataRights.ReadWrite, M1PageKind.Stack, out _) != M1MemoryStatus.Success)
                    throw new InvalidOperationException("Stack growth changed after preflight.");
        }
        else if (next > StackPointer)
        {
            // Owning values must explicitly move out/release before their slots
            // disappear. A stale borrowed tag may be discarded.
            if (stackTags.Any(kv => kv.Key < next && IsOwningStackWord(kv.Key)))
                return M1MemoryStatus.OwnershipViolation;
            ClearStackTags(StackPointer, next);
            for (int p = oldFirst; p < newFirst; p++) Remove(AtPage(p)!.Extent);
            if (next < Top && next % Width != 0 && AtPage(newFirst)!.Frame is { } frame)
                Array.Clear(frame, Math.Max(StackPointer, newFirst * Width) % Width,
                    next % Width - Math.Max(StackPointer, newFirst * Width) % Width);
        }
        StackPointer = next;
        return M1MemoryStatus.Success;
    }

    /// <summary>
    /// Validate a stack-relative range against the active SP and exclusive top, returning its
    /// absolute word address.
    /// </summary>
    private M1MemoryStatus StackSpan(long offset, long count, out int address)
    {
        address = 0;
        if (Closed) return M1MemoryStatus.InvalidHandle;
        long used = Top - StackPointer;
        if (!StackActive || offset < 0 || offset > used || count < 0 || count > used - offset)
            return M1MemoryStatus.StackBounds;
        address = StackPointer + (int)offset;
        return M1MemoryStatus.Success;
    }

    /// <summary>
    /// Read one stack-relative numeric word through ordinary checked data access.
    /// </summary>
    internal M1MemoryStatus TryReadStack(long offset, out long word)
    {
        word = 0;
        var status = StackSpan(offset, 1, out int address);
        return status == M1MemoryStatus.Success ? TryRead(address, out word) : status;
    }

    /// <summary>
    /// Write one stack-relative numeric word without overwriting an owning slot.
    /// </summary>
    internal M1MemoryStatus TryWriteStack(long offset, long word)
    {
        var status = StackSpan(offset, 1, out int address);
        return status == M1MemoryStatus.Success ? TryWrite(address, word) : status;
    }

    /// <summary>
    /// Preflight source before destination and copy numeric stack words with overlap-safe
    /// semantics.
    /// </summary>
    internal M1MemoryStatus TryCopyStack(long source, long destination, long count)
    {
        var status = StackSpan(source, count, out int src);
        if (status != M1MemoryStatus.Success) return status;
        if (count != 0)
        {
            status = Preflight(src, count, false, null, out _);
            if (status != M1MemoryStatus.Success) return status;
        }
        status = StackSpan(destination, count, out int dst);
        return status != M1MemoryStatus.Success || count == 0 ? status : TryCopy(src, dst, count);
    }

    // Protected transient-reference spill. A numeric store or numeric copy
    // does not propagate the tag. Null is the canonical numeric zero.
    internal M1MemoryStatus TrySpillBorrow(long offset, M1ReferenceWord reference)
    {
        var status = StackSpan(offset, 1, out int address);
        if (status != M1MemoryStatus.Success) return status;
        M1ReferenceWord borrow = default;
        if (reference != default && (handles is null ||
            handles.TryBorrow(reference, out borrow) != M1HandleStatus.Success))
            return M1MemoryStatus.InvalidHandle;
        status = TryWrite(address, borrow.Word);
        if (status == M1MemoryStatus.Success && borrow.Tag is not null) SetStackTag(address, borrow);
        return status;
    }

    /// <summary>
    /// Load a borrow from a valid tagged stack slot or canonical null; never expose the
    /// slot's owner token.
    /// </summary>
    internal M1MemoryStatus TryLoadStackReference(long offset, out M1ReferenceWord reference)
    {
        reference = default;
        var status = StackSpan(offset, 1, out int address);
        if (status != M1MemoryStatus.Success) return status;
        if (!TryStackTag(address, out var stored))
            return (AtPage(address / Width)!.Frame?[address % Width] ?? 0) == 0
                ? M1MemoryStatus.Success : M1MemoryStatus.InvalidHandle;
        return handles!.TryBorrow(stored, out reference) == M1HandleStatus.Success
            ? M1MemoryStatus.Success : M1MemoryStatus.InvalidHandle;
    }

    // Owning spills are explicit transfers, not retains. Stage the frame
    // before consuming the source owner. Never expose its token through a load.
    internal M1MemoryStatus TryMoveToStack(long offset, ref M1ReferenceWord source)
    {
        var status = StackSpan(offset, 1, out int address);
        if (status != M1MemoryStatus.Success) return status;
        if (handles is null || handles.TryInspect(source, out _, out _) != M1HandleStatus.Success)
            return M1MemoryStatus.InvalidHandle;
        if (source.Owner is null || IsOwningStackWord(address)) return M1MemoryStatus.OwnershipViolation;
        var page = AtPage(address / Width)!;
        if (!TryMaterialize([page])) return M1MemoryStatus.MemoryLimitExceeded;
        if (handles.TryMove(ref source, out var moved) != M1HandleStatus.Success)
            throw new InvalidOperationException("Owner changed after stack spill preflight.");
        page.Frame![address % Width] = moved.Word;
        SetStackTag(address, moved);
        return M1MemoryStatus.Success;
    }

    /// <summary>
    /// Move the protected owner out of a stack slot, clearing both its payload and tag after
    /// validation.
    /// </summary>
    internal M1MemoryStatus TryTakeStackOwner(long offset, out M1ReferenceWord owner)
    {
        owner = default;
        var status = StackSpan(offset, 1, out int address);
        if (status != M1MemoryStatus.Success) return status;
        if (!TryStackTag(address, out var stored) || stored.Owner is null)
            return M1MemoryStatus.OwnershipViolation;
        if (handles!.TryMove(ref stored, out owner) != M1HandleStatus.Success)
            throw new InvalidOperationException("Stack lost its protected owner.");
        RemoveStackTag(address);
        AtPage(address / Width)!.Frame![address % Width] = 0;
        return M1MemoryStatus.Success;
    }

    /// <summary>
    /// Reconcile stack extents, unmapped guard, zeroed slack and protected tag/owner
    /// witnesses with the current SP.
    /// </summary>
    private void ValidateStackInvariants()
    {
        var stack = extents.Where(e => e.Kind == M1PageKind.Stack).ToArray();
        if (!StackActive)
        {
            if (StackPointer != Top || stack.Length != 0 || stackTags.Count != 0)
                throw new InvalidOperationException("Unactivated context retained stack state.");
            return;
        }
        if (StackPointer < Width || StackPointer > Top || AtPage(GuardPage) is not null ||
            stack.Length != (Top - StackPointer + Width - 1) / Width ||
            Image!.Value.CodeWords != codeLength || codeLength > GuardPage * Width)
            throw new InvalidOperationException("Stack/guard layout mismatch.");
        foreach (var extent in stack)
            if (extent.Pages != 1 || extent.StartPage < StackPointer / Width ||
                extent.Rights != M1DataRights.ReadWrite)
                throw new InvalidOperationException("Invalid stack extent.");
        if (StackPointer < Top && StackPointer % Width != 0 &&
            AtPage(StackPointer / Width)!.Frame is { } first &&
            first.AsSpan(0, StackPointer % Width).ContainsAnyExcept(0L))
            throw new InvalidOperationException("Released stack slack contains data.");
        var owners = new HashSet<M1OwnerToken>();
        foreach (int address in stackTags.Keys)
        {
            TryStackTag(address, out var reference);
            if (address < StackPointer || address >= Top || reference.Tag is null ||
                !ReferenceEquals(reference.Tag.Incarnation, Incarnation) ||
                AtPage(address / Width)!.Frame?[address % Width] != reference.Word ||
                (reference.Owner is { } owner && (!owners.Add(owner) ||
                    handles!.TryInspect(reference, out _, out _) != M1HandleStatus.Success)))
                throw new InvalidOperationException("Invalid protected stack tag.");
        }
    }
}
