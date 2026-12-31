using Triad.Architecture;

namespace Triad.TernaryVm.M1;

/// <summary>
/// Protected local slots for M1A P2. The table is part of a trusted,
/// serialized kernel boundary, not a guest-callable service or a physical heap.
/// </summary>
internal sealed partial class M1LocalHandleTable
{
    /// <summary>
    /// Live slot containing protected provenance, object or extent authority and independent
    /// owner tokens; modeled owner counts are stored separately.
    /// </summary>
    private sealed class Slot(M1ProtectedTag tag, M1ObjectDescriptor descriptor, M1OwnerToken token, M1BackingRecord? backing, M1PageExtent? extent = null)
    {
        internal M1ProtectedTag Tag { get; } = tag;
        internal M1BackingRecord? Backing { get; } = backing;
        internal M1PageExtent? Extent { get; } = extent;
        internal M1ObjectDescriptor Descriptor => Backing?.Descriptor ?? descriptor;
        private long hostOwners = 1;
        internal M1ModeledHandles? Map { get; init; }
        internal int Target => Backing?.Id ?? (Extent?.Kind == M1PageKind.Shared ? -2 : -1);
        internal long Owners
        {
            get => Map?.Owners(Tag.Handle.Slot) ?? hostOwners;
            set
            {
                if (Map is null) hostOwners = value;
                else Map.Owners(Tag.Handle.Slot, value);
            }
        }
        internal HashSet<M1OwnerToken> Tokens { get; } = new() { token };
    }

    private readonly M1ModeledHandles? map;
    /// <summary>
    /// Read the last issued generation from the active generation representation, including a
    /// previously freed slot.
    /// </summary>
    private int Previous(int id) => map?.Previous(id) ?? lastIssued.GetValueOrDefault(id);
    private readonly M1Incarnation incarnation;
    private readonly int maximumSlot;
    private readonly long maximumOwners;
    private readonly M1BackingArena? arena;
    private readonly Dictionary<int, Slot> live = new();
    private readonly Dictionary<int, int> lastIssued = new();
    private readonly SortedSet<int> reusable = new();
    private int next = 1;
    internal bool Closed { get; private set; }
    internal int LiveCount => live.Count;
    internal int RetiredCount { get; private set; }
    internal int AvailableSlots => Closed ? 0 : reusable.Count + maximumSlot - next + 1;
    internal long TotalOwners { get; private set; }

    /// <summary>
    /// Create a standalone table with architectural slot and owner limits and a private
    /// sparse backing arena.
    /// </summary>
    internal M1LocalHandleTable(M1Incarnation incarnation) :
        this(incarnation, M1LocalHandle.MaximumSlot, M1LocalHandle.MaximumWord, 0,
            new M1BackingArena(ExpandedMemoryGeometry.LogicalWords, M1LocalHandle.MaximumWord)) { }

    // Integrated M1F-B arena uses this context's single private page root.
    internal M1LocalHandleTable(M1ContextMemory memory) :
        this(memory.Incarnation, M1LocalHandle.MaximumSlot, M1LocalHandle.MaximumWord, 0,
            new M1BackingArena(ExpandedMemoryGeometry.LogicalWords, M1LocalHandle.MaximumWord, memory)) { map = memory.HandleMap; }

    // Bounded private backing arena for the independent M1E-B tests.
    internal M1LocalHandleTable(M1Incarnation incarnation, int maximumSlot, long maximumOwners,
        int firstSlotLastIssued, int arenaWords, long maximumPins) :
        this(incarnation, maximumSlot, maximumOwners, firstSlotLastIssued,
            new M1BackingArena(arenaWords, maximumPins)) { }

    // Verification constructor: restrict host resource/count limits; seed only slot
    // one before its first test allocation to exercise the architectural last generation.
    internal M1LocalHandleTable(M1Incarnation incarnation, int maximumSlot, long maximumOwners,
        int firstSlotLastIssued) : this(incarnation, maximumSlot, maximumOwners, firstSlotLastIssued, null) { }

    /// <summary>
    /// Validate table limits and optional test generation seed, initializing reuse state
    /// without publishing any live slot.
    /// </summary>
    private M1LocalHandleTable(M1Incarnation incarnation, int maximumSlot, long maximumOwners,
        int firstSlotLastIssued, M1BackingArena? arena)
    {
        ArgumentNullException.ThrowIfNull(incarnation);
        if (maximumSlot is < 1 or > M1LocalHandle.MaximumSlot)
            throw new ArgumentOutOfRangeException(nameof(maximumSlot));
        if (maximumOwners is < 1 or > M1LocalHandle.MaximumWord)
            throw new ArgumentOutOfRangeException(nameof(maximumOwners));
        if (firstSlotLastIssued is < 0 or >= M1LocalHandle.MaximumGeneration)
            throw new ArgumentOutOfRangeException(nameof(firstSlotLastIssued));
        this.incarnation = incarnation;
        this.maximumSlot = maximumSlot;
        this.maximumOwners = maximumOwners;
        this.arena = arena;
        if (firstSlotLastIssued != 0)
        {
            lastIssued.Add(1, firstSlotLastIssued);
            reusable.Add(1);
            next = 2;
        }
    }

    // Trusted placement request. Backed tables reserve a private, disjoint extent
    // before slot publication; metadata-only A test tables retain their old behavior.
    internal M1HandleStatus TryInstall(M1ObjectDescriptor descriptor, out M1ReferenceWord owner) =>
        TryInstall(descriptor, Array.Empty<int>(), out owner);

    /// <summary>
    /// Validate descriptor and owning-field layout, choose the lowest free slot, and reserve
    /// backing before issuing a fresh generation and owner.
    /// </summary>
    internal M1HandleStatus TryInstall(M1ObjectDescriptor descriptor, IReadOnlyList<int> owningOffsets,
        out M1ReferenceWord owner)
    {
        owner = default;
        if (Closed) return M1HandleStatus.InvalidHandle;
        descriptor.Validate();
        ArgumentNullException.ThrowIfNull(owningOffsets);
        if (owningOffsets.Any(offset => offset < 0 || offset >= descriptor.ExtentWords))
            return M1HandleStatus.ObjectBounds;
        if (owningOffsets.Distinct().Count() != owningOffsets.Count ||
            (arena is null && owningOffsets.Count != 0))
            return M1HandleStatus.OwnershipViolation;
        if (arena is not null && !arena.InRange(descriptor.Base, descriptor.ExtentWords))
            return M1HandleStatus.ObjectBounds;
        if (AvailableSlots == 0) return M1HandleStatus.HandleLimitExceeded;
        int id = reusable.Count != 0 ? reusable.Min : next;
        int generation = Previous(id) + 1;
        var handle = new M1LocalHandle(id, generation);
        var tag = new M1ProtectedTag(incarnation, handle);
        var token = new M1OwnerToken(tag);
        M1BackingRecord? backing = null;
        if (arena is not null)
        {
            var status = arena.TryAllocate(descriptor, owningOffsets, out backing);
            if (status != M1HandleStatus.Success) return status;
        }
        var slot = new Slot(tag, backing is null ? descriptor : default, token, backing) { Map = map };
        owner = PublishSlot(handle, slot, token);
        return M1HandleStatus.Success;
    }

    // No modeled rejection is possible after this publication boundary.
    private M1ReferenceWord PublishSlot(M1LocalHandle handle, Slot slot, M1OwnerToken token)
    {
        int id = handle.Slot, generation = handle.Generation;
        if (!reusable.Remove(id)) next++;
        if (map is null) lastIssued[id] = generation;
        else map.Publish(handle, slot.Target);
        live.Add(id, slot);
        TotalOwners++;
        return new(handle.Pack(), slot.Tag, token);
    }

    /// <summary>
    /// Authenticate the packed handle against incarnation, tag identity, live generation,
    /// modeled record and optional active owner token.
    /// </summary>
    private Slot? Resolve(M1ReferenceWord reference)
    {
        if (Closed || reference.Tag is not { } tag ||
            !ReferenceEquals(tag.Incarnation, incarnation) ||
            !M1LocalHandle.TryDecode(reference.Word, out var handle) ||
            handle == default || handle != tag.Handle ||
            !live.TryGetValue(handle.Slot, out var slot) ||
            !ReferenceEquals(slot.Tag, tag))
            return null;
        map?.Check(handle, slot.Target, slot.Tokens.Count);
        if (reference.Owner is { } owner &&
            (!owner.Active || !ReferenceEquals(owner.Tag, tag) || !slot.Tokens.Contains(owner))) return null;
        return slot;
    }

    /// <summary>
    /// Inspect a live object descriptor and owner count; linear extent receipts are excluded.
    /// </summary>
    internal M1HandleStatus TryInspect(M1ReferenceWord reference, out M1ObjectDescriptor descriptor, out long owners)
    {
        descriptor = default;
        owners = 0;
        if (Resolve(reference) is not { Extent: null } slot) return M1HandleStatus.InvalidHandle;
        descriptor = slot.Descriptor;
        owners = slot.Owners;
        return M1HandleStatus.Success;
    }

    /// <summary>
    /// Return a non-owning tagged reference to a live slot without changing its count.
    /// </summary>
    internal M1HandleStatus TryBorrow(M1ReferenceWord reference, out M1ReferenceWord borrowed)
    {
        borrowed = default;
        if (Resolve(reference) is not { } slot) return M1HandleStatus.InvalidHandle;
        borrowed = new(reference.Word, slot.Tag, null);
        return M1HandleStatus.Success;
    }

    /// <summary>
    /// Retain an object by issuing a distinct owner token, rejecting linear receipts and
    /// count overflow.
    /// </summary>
    internal M1HandleStatus TryRetain(M1ReferenceWord reference, out M1ReferenceWord retained)
    {
        retained = default;
        if (Resolve(reference) is not { } slot) return M1HandleStatus.InvalidHandle;
        if (slot.Extent is not null) return M1HandleStatus.OwnershipViolation;
        if (slot.Owners == maximumOwners) return M1HandleStatus.ReferenceOverflow;
        var token = new M1OwnerToken(slot.Tag);
        slot.Tokens.Add(token);
        slot.Owners++;
        TotalOwners++;
        retained = new(reference.Word, slot.Tag, token);
        return M1HandleStatus.Success;
    }

    /// <summary>
    /// Transfer an existing owner into a fresh token, consuming the source without changing
    /// counts; shared receipts remain nontransferable.
    /// </summary>
    internal M1HandleStatus TryMove(ref M1ReferenceWord source, out M1ReferenceWord moved)
    {
        moved = default;
        if (Resolve(source) is not { } slot) return M1HandleStatus.InvalidHandle;
        // I-A keeps the sole shared receipt in the trusted mapping record.
        if (slot.Extent?.Kind == M1PageKind.Shared || source.Owner is not { } token) return M1HandleStatus.OwnershipViolation;
        var replacement = new M1OwnerToken(slot.Tag);
        moved = new(source.Word, slot.Tag, replacement);
        slot.Tokens.Add(replacement);
        slot.Tokens.Remove(token);
        token.Consume(); // copied host capability cannot become a second owner
        source = default;
        return M1HandleStatus.Success;
    }

    /// <summary>
    /// Consume one valid object owner, returning a final local-release descriptor if needed
    /// and iteratively releasing reclaimed child edges.
    /// </summary>
    internal M1HandleStatus TryRelease(ref M1ReferenceWord reference, out M1ObjectDescriptor? finalRelease)
    {
        finalRelease = null;
        if (Resolve(reference) is not { } slot) return M1HandleStatus.InvalidHandle;
        if (slot.Extent is not null || reference.Owner is not { } token) return M1HandleStatus.OwnershipViolation;
        reference = default;
        var released = ReleaseOne(slot, token, out finalRelease);
        ReleaseEdges(released);
        return M1HandleStatus.Success;
    }

    /// <summary>
    /// Remove one owner, retire the slot on final release, and drop its arena hold while
    /// preserving any outstanding pins.
    /// </summary>
    private M1ReferenceWord[] ReleaseOne(Slot slot, M1OwnerToken token, out M1ObjectDescriptor? finalRelease)
    {
        finalRelease = null;
        if (!slot.Tokens.Remove(token))
            throw new InvalidOperationException("Missing owner token during release.");
        token.Consume();
        slot.Owners--;
        TotalOwners--;
        if (slot.Owners != 0) return [];

        // Local slot authority disappears immediately. This is a final LOCAL
        // release notification; the backing can survive while a kernel pin is held.
        RetireSlot(slot);
        finalRelease = slot.Descriptor;
        return slot.Backing is { } backing ? arena!.ReleaseLocal(backing) : [];
    }

    // Backing-aware trusted services; all ordinary access resolves the local
    // handle before inspecting a backing, including on a metadata-only table.
    internal int BackingCount => arena?.LiveCount ?? 0;
    internal int BackingWords => arena?.LiveWords ?? 0;
    internal int PinCount => arena?.PinCount ?? 0;
    internal int NonzeroWords => arena?.NonzeroWords ?? 0;
    internal long ReclaimedCount => arena?.ReclaimedCount ?? 0;

    /// <summary>
    /// Resolve an object and read a scalar offset through its backing's protected bounds and
    /// layout checks.
    /// </summary>
    internal M1HandleStatus TryReadWord(M1ReferenceWord reference, int offset, out long word)
    {
        word = 0;
        return Resolve(reference)?.Backing is { } backing
            ? arena!.TryRead(backing, offset, out word) : M1HandleStatus.InvalidHandle;
    }
    /// <summary>
    /// Resolve an object and write a scalar offset through its backing without touching
    /// owning fields.
    /// </summary>
    internal M1HandleStatus TryWriteWord(M1ReferenceWord reference, int offset, long word) =>
        Resolve(reference)?.Backing is { } backing
            ? arena!.TryWrite(backing, offset, word) : M1HandleStatus.InvalidHandle;

    /// <summary>
    /// Acquire a kernel lifetime pin through a live backed object handle.
    /// </summary>
    internal M1HandleStatus TryPin(M1ReferenceWord reference, out M1KernelPin? pin)
    {
        pin = null;
        return Resolve(reference)?.Backing is { } backing
            ? arena!.TryPin(backing, out pin) : M1HandleStatus.InvalidHandle;
    }
    /// <summary>
    /// Release a kernel pin and process outgoing edges if this was the last backing hold.
    /// </summary>
    internal M1HandleStatus TryUnpin(M1KernelPin? pin)
    {
        if (arena is null) return M1HandleStatus.InvalidHandle;
        var status = arena.TryUnpin(pin, out var released);
        if (status == M1HandleStatus.Success) ReleaseEdges(released);
        return status;
    }
    /// <summary>
    /// Inspect a descriptor through a valid arena pin without requiring a surviving local
    /// slot.
    /// </summary>
    internal M1HandleStatus TryInspectPin(M1KernelPin? pin, out M1ObjectDescriptor descriptor)
    {
        descriptor = default;
        return arena is not null ? arena.TryInspectPin(pin, out descriptor) : M1HandleStatus.InvalidHandle;
    }
    /// <summary>
    /// Read a scalar offset through arena pin authority.
    /// </summary>
    internal M1HandleStatus TryReadPin(M1KernelPin? pin, int offset, out long word)
    {
        word = 0;
        return arena is not null ? arena.TryReadPin(pin, offset, out word) : M1HandleStatus.InvalidHandle;
    }
    /// <summary>
    /// Write a scalar offset through arena pin authority.
    /// </summary>
    internal M1HandleStatus TryWritePin(M1KernelPin? pin, int offset, long word) =>
        arena?.TryWritePin(pin, offset, word) ?? M1HandleStatus.InvalidHandle;
    /// <summary>
    /// Resolve a live object and request overlap-safe relocation of its unpinned backing.
    /// </summary>
    internal M1HandleStatus TryRelocate(M1ReferenceWord reference, int destination) =>
        Resolve(reference)?.Backing is { } backing
            ? arena!.TryRelocate(backing, destination) : M1HandleStatus.InvalidHandle;

    // Trusted context teardown invalidates every local owner and borrow even
    // if their host values survive. Return one local-release record per live
    // slot, then cancel all remaining pins. Shared-process grants remain deferred.
    // Integration note: M1ContextMemory.Close now calls CloseLinks before this
    // local-table operation; this method remains responsible for local teardown.
    internal IReadOnlyList<M1ObjectDescriptor> Close()
    {
        if (Closed) return Array.Empty<M1ObjectDescriptor>();
        var released = live.OrderBy(p => p.Key).Where(p => p.Value.Extent is null).Select(p => p.Value.Descriptor).ToArray();
        // Whole-context teardown consumes every token, including edge owners,
        // once. Ignore outgoing release lists here: every slot is being closed.
        Closed = true;
        foreach (var slot in live.Values)
        {
            foreach (var token in slot.Tokens) token.Consume();
            if (slot.Backing is { } backing) arena!.ReleaseLocal(backing);
        }
        arena?.Close();
        live.Clear();
        reusable.Clear();
        lastIssued.Clear();
        map?.Close(next - 1);
        TotalOwners = 0;
        return released;
    }

    /// <summary>
    /// Reconcile live, reusable and retired slots, generations, owner tokens, modeled
    /// occupancy and backing graph invariants.
    /// </summary>
    internal void ValidateInvariants()
    {
        arena?.ValidateInvariants(live.Values.Where(s => s.Extent is null).Select(s => s.Backing!));
        ValidateOwningGraph();
        if (Closed)
        {
            if (live.Count != 0 || reusable.Count != 0 || lastIssued.Count != 0 || TotalOwners != 0)
                throw new InvalidOperationException("Closed local table retained authority.");
            return;
        }
        if (next < 1 || next > maximumSlot + 1 ||
            LiveCount + reusable.Count + RetiredCount != next - 1 ||
            (map is null ? lastIssued.Count != next - 1 :
                lastIssued.Count != 0 || map.Store.Usage.ActiveWords != next - 1L + 2L * LiveCount + 4L * BackingCount + 2L * OwningFieldCount) ||
            LiveCount + AvailableSlots + RetiredCount != maximumSlot)
            throw new InvalidOperationException("Slot partition mismatch.");
        long owners = 0;
        int retired = 0;
        for (int id = 1; id < next; id++)
        {
            int generation = map?.Generation(id) ?? lastIssued[id];
            if (id < 1 || id >= next || generation < 1 || generation > M1LocalHandle.MaximumGeneration)
                throw new InvalidOperationException("Generation table mismatch.");
            if (live.TryGetValue(id, out var slot))
            {
                map?.Check(slot.Tag.Handle, slot.Target, slot.Tokens.Count);
                if (reusable.Contains(id) || slot.Tag.Handle != new M1LocalHandle(id, generation) ||
                    !ReferenceEquals(slot.Tag.Incarnation, incarnation) ||
                    slot.Owners < 1 || slot.Owners > maximumOwners || slot.Tokens.Count != slot.Owners ||
                    (slot.Extent is not null && (slot.Backing is not null || slot.Owners != 1)) ||
                    slot.Tokens.Any(t => !t.Active || !ReferenceEquals(t.Tag, slot.Tag)))
                    throw new InvalidOperationException("Live slot mismatch.");
                owners += slot.Owners;
            }
            else if (reusable.Contains(id))
            {
                if (generation == M1LocalHandle.MaximumGeneration)
                    throw new InvalidOperationException("Retired slot reusable.");
            }
            else
            {
                if (generation != M1LocalHandle.MaximumGeneration)
                    throw new InvalidOperationException("Lost free slot.");
                retired++;
            }
        }
        if (owners != TotalOwners || retired != RetiredCount)
            throw new InvalidOperationException("Local owner/retirement accounting mismatch.");
    }
}

/// <summary>Host-controlled process incarnation directory; numeric PID reuse grants no authority.</summary>
internal sealed class M1ProcessDirectory
{
    private readonly Dictionary<int, M1LocalHandleTable> active = new();

    /// <summary>
    /// Register a fresh standalone table for an unused positive process ID.
    /// </summary>
    internal M1LocalHandleTable Create(int processId)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(processId);
        if (active.ContainsKey(processId)) throw new InvalidOperationException("Process ID already active.");
        var table = new M1LocalHandleTable(new M1Incarnation(processId));
        active.Add(processId, table);
        return table;
    }

    /// <summary>
    /// Derive final local releases and invalidate the exact active process table before
    /// allowing PID reuse.
    /// </summary>
    internal IReadOnlyList<M1ObjectDescriptor> Exit(int processId, M1LocalHandleTable table)
    {
        if (!active.TryGetValue(processId, out var found) || !ReferenceEquals(found, table))
            throw new InvalidOperationException("Invalid process incarnation.");
        var released = table.Close();
        active.Remove(processId);
        return released;
    }
}
