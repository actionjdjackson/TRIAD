namespace Triad.TernaryVm.M1;

/// <summary>
/// Context-side downward-growing stack, guard page and protected reference-slot operations.
/// </summary>
internal sealed partial class M1ContextMemory
{
    // Only an activated M1 image has a stack/guard. Data-only fixtures retain
    // the full address space. Each stack mapping is a private one-page extent.
    /// <summary>
    /// Activated code image and entry point, or null for an unactivated data-only context.
    /// </summary>
    internal M1ActivatedImage? Image { get; private set; }
    /// <summary>
    /// Whether a validated image has activated stack and guard protection.
    /// </summary>
    internal bool StackActive => Image.HasValue;
    private int hostStackPointer = Top;
    /// <summary>
    /// Absolute stack pointer in logical words; modeled mode stores used words relative to the
    /// exclusive top.
    /// </summary>
    internal int StackPointer
    {
        get => Execution is null ? hostStackPointer : checked(Top - (int)Execution.Word(M1ExecutionMap.StackUsed));
        private set
        {
            if (Execution is null) hostStackPointer = value;
            else Execution.Write(M1ExecutionMap.StackUsed, [Top - value]);
        }
    }
    /// <summary>
    /// Logical page index immediately below the lowest stack page, including when the stack is
    /// empty.
    /// </summary>
    private int GuardPage => StackPointer / Width - 1;
    /// <summary>
    /// Absolute first word of the guard page, or null before image activation.
    /// </summary>
    internal int? GuardBase => StackActive ? GuardPage * Width : null;
    private readonly Dictionary<int, M1ReferenceWord> stackTags = new();
    /// <summary>
    /// Number of stack words with protected reference-tag witnesses.
    /// </summary>
    internal int StackTagCount => stackTags.Count;

    /// <summary>
    /// Activate a validated code-only image with an empty stack and an unmapped highest-page
    /// guard.
    /// </summary>
    /// <param name="image">Validated image matching the context's installed code.</param>
    /// <exception cref="InvalidOperationException">Context is closed, already activated or not a fresh matching code-only context.</exception>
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
    /// <param name="address">Absolute candidate word address.</param>
    /// <returns>True for an active guard page or unused prefix below SP.</returns>
    private bool InGuardOrStackSlack(long address) =>
        StackActive && address >= GuardPage * Width && address < StackPointer;

    /// <summary>
    /// Store the protected tag witness and, in modeled mode, its kind at the stack word's
    /// metadata address.
    /// </summary>
    /// <param name="address">Absolute address of the stack word.</param>
    /// <param name="value">Protected borrow or owner whose tag is being stored.</param>
    private void SetStackTag(int address, M1ReferenceWord value)
    {
        Execution?.Write(M1ExecutionMap.Tags + address, [M1ExecutionMap.Kind(value)]);
        stackTags[address] = Execution is null ? value : value with { Word = 0 };
    }

    /// <summary>
    /// Remove a stack tag and clear its modeled metadata word if present.
    /// </summary>
    /// <param name="address">Absolute logical address whose tag should be cleared.</param>
    private void RemoveStackTag(int address)
    {
        if (stackTags.Remove(address)) Execution?.Clear(M1ExecutionMap.Tags + address, 1);
    }

    /// <summary>
    /// Resolve a stack tag from its host witness and authoritative modeled kind and payload
    /// in modeled mode.
    /// </summary>
    /// <param name="address">Absolute stack word address.</param>
    /// <param name="value">Receives the witnessed reference or default; modeled mode decodes and reconciles the kind and resident numeric word.</param>
    /// <returns>True when a host stack-tag witness exists.</returns>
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
    /// <param name="address">Absolute word address.</param>
    /// <returns>True when the active stack word holds an owning token.</returns>
    private bool IsOwningStackWord(int address) =>
        address >= StackPointer && TryStackTag(address, out var tag) && tag.Owner is not null;

    /// <summary>
    /// Remove all tag witnesses in a released half-open address interval.
    /// </summary>
    /// <param name="start">Inclusive first released address.</param>
    /// <param name="end">Exclusive end of the released interval.</param>
    private void ClearStackTags(int start, int end)
    {
        foreach (int address in stackTags.Keys.Where(a => a >= start && a < end).ToArray())
            RemoveStackTag(address);
    }

    // Trusted absolute SP transition. Whole-page commitments (not frames) are
    // acquired on growth. No guest register or instruction binding is made.
    /// <summary>
    /// Transition the active stack to an absolute pointer, checking the new guard and quota on
    /// growth and preventing loss of live owners on shrink.
    /// </summary>
    /// <param name="pointer">Proposed absolute SP in logical words.</param>
    /// <returns>Success or closed-context, stack-bounds, memory-limit or ownership rejection.</returns>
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
    /// <param name="offset">Nonnegative stack-relative word displacement.</param>
    /// <param name="count">Number of words in the span, including zero at the exclusive end.</param>
    /// <param name="address">Receives absolute logical start on success; zero otherwise.</param>
    /// <returns>Success or closed-context/stack-bounds status.</returns>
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
    /// <param name="offset">Word displacement from current SP.</param>
    /// <param name="word">Receives numeric word or zero on failure.</param>
    /// <returns>Status of stack range validation and numeric read.</returns>
    internal M1MemoryStatus TryReadStack(long offset, out long word)
    {
        word = 0;
        var status = StackSpan(offset, 1, out int address);
        return status == M1MemoryStatus.Success ? TryRead(address, out word) : status;
    }

    /// <summary>
    /// Write one stack-relative numeric word without overwriting an owning slot.
    /// </summary>
    /// <param name="offset">Word displacement from current SP.</param>
    /// <param name="word">Signed numeric word to write, without propagating any reference tag.</param>
    /// <returns>Status of stack range validation and checked numeric write.</returns>
    internal M1MemoryStatus TryWriteStack(long offset, long word)
    {
        var status = StackSpan(offset, 1, out int address);
        return status == M1MemoryStatus.Success ? TryWrite(address, word) : status;
    }

    /// <summary>
    /// Preflight source before destination and copy numeric stack words with overlap-safe
    /// semantics.
    /// </summary>
    /// <param name="source">Source word displacement from SP.</param>
    /// <param name="destination">Destination word displacement from SP.</param>
    /// <param name="count">Length in words, possibly zero.</param>
    /// <returns>Status of both range checks and checked copy.</returns>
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
    /// <summary>
    /// Spill a validated nonowning reference or canonical null without retaining an owner;
    /// preserve ownership of any existing owning slot.
    /// </summary>
    /// <param name="offset">Word displacement from SP.</param>
    /// <param name="reference">Candidate reference, from which only a borrow is obtained.</param>
    /// <returns>Success or range, handle, ownership or frame denial.</returns>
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
    /// <param name="offset">Word displacement from SP.</param>
    /// <param name="reference">Receives a validated nonowning reference, or default for canonical null or failure.</param>
    /// <returns>Success or stack, context or handle rejection.</returns>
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
    /// <summary>
    /// Move a live owner into a stack slot only after validating the source, empty ownership
    /// state and residency.
    /// </summary>
    /// <param name="offset">Destination word displacement from SP.</param>
    /// <param name="source">Source owner by reference; consumed only when the move succeeds.</param>
    /// <returns>Success or stack, handle, ownership or memory-limit rejection.</returns>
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
    /// <param name="offset">Source word displacement from SP.</param>
    /// <param name="owner">Receives the new owning reference on success; otherwise default.</param>
    /// <returns>Success or range/ownership rejection.</returns>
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
