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
    /// <param name="tag">Opaque tag authenticating this slot and generation.</param>
    /// <param name="descriptor">Descriptor used for a metadata-only object table when no backing exists.</param>
    /// <param name="token">Initial independent owner token.</param>
    /// <param name="backing">Optional backing record holding the current object descriptor and payload.</param>
    /// <param name="extent">Optional trusted raw or shared mapping receipt instead of an object.</param>
    private sealed class Slot(M1ProtectedTag tag, M1ObjectDescriptor descriptor, M1OwnerToken token, M1BackingRecord? backing, M1PageExtent? extent = null)
    {
        /// <summary>
        /// Stable protected capability identity of this live slot.
        /// </summary>
        internal M1ProtectedTag Tag { get; } = tag;
        /// <summary>
        /// Managed backing record, or null for metadata-only objects and extent receipts.
        /// </summary>
        internal M1BackingRecord? Backing { get; } = backing;
        /// <summary>
        /// Trusted mapping receipt for a linear extent slot, or null for an object slot.
        /// </summary>
        internal M1PageExtent? Extent { get; } = extent;
        /// <summary>
        /// Current backed-object descriptor or metadata-only descriptor.
        /// </summary>
        internal M1ObjectDescriptor Descriptor => Backing?.Descriptor ?? descriptor;
        private long hostOwners = 1;
        /// <summary>
        /// Optional modeled handle store that holds authoritative owner counts.
        /// </summary>
        internal M1ModeledHandles? Map { get; init; }
        /// <summary>
        /// Modeled target discriminator: positive backing ID, minus two for shared and minus
        /// one for raw receipt.
        /// </summary>
        internal int Target => Backing?.Id ?? (Extent?.Kind == M1PageKind.Shared ? -2 : -1);
        /// <summary>
        /// Current owner multiplicity, read and written through protected records in modeled
        /// mode.
        /// </summary>
        internal long Owners
        {
            get => Map?.Owners(Tag.Handle.Slot) ?? hostOwners;
            set
            {
                if (Map is null) hostOwners = value;
                else Map.Owners(Tag.Handle.Slot, value);
            }
        }
        /// <summary>
        /// Set of distinct active owner-token witnesses for this slot.
        /// </summary>
        internal HashSet<M1OwnerToken> Tokens { get; } = new() { token };
    }

    private readonly M1ModeledHandles? map;
    /// <summary>
    /// Read the last issued generation from the active generation representation, including a
    /// previously freed slot.
    /// </summary>
    /// <param name="id">Candidate reusable or never-issued slot ID.</param>
    /// <returns>Previous generation, or zero for a never-issued slot.</returns>
    private int Previous(int id) => map?.Previous(id) ?? lastIssued.GetValueOrDefault(id);
    private readonly M1Incarnation incarnation;
    private readonly int maximumSlot;
    private readonly long maximumOwners;
    private readonly M1BackingArena? arena;
    private readonly Dictionary<int, Slot> live = new();
    private readonly Dictionary<int, int> lastIssued = new();
    private readonly SortedSet<int> reusable = new();
    private int next = 1;
    /// <summary>
    /// Whether context-local authority has been torn down.
    /// </summary>
    internal bool Closed { get; private set; }
    /// <summary>
    /// Number of live local object and extent slots.
    /// </summary>
    internal int LiveCount => live.Count;
    /// <summary>
    /// Number of slots permanently retired at their maximum generation.
    /// </summary>
    internal int RetiredCount { get; private set; }
    /// <summary>
    /// Number of issuable slots, including reusable generations and never-issued slots; zero
    /// when closed.
    /// </summary>
    internal int AvailableSlots => Closed ? 0 : reusable.Count + maximumSlot - next + 1;
    /// <summary>
    /// Total live owner tokens across object and extent slots.
    /// </summary>
    internal long TotalOwners { get; private set; }

    /// <summary>
    /// Create a standalone table with architectural slot and owner limits and a private
    /// sparse backing arena.
    /// </summary>
    /// <param name="incarnation">Unique process incarnation that owns the standalone table.</param>
    internal M1LocalHandleTable(M1Incarnation incarnation) :
        this(incarnation, M1LocalHandle.MaximumSlot, M1LocalHandle.MaximumWord, 0,
            new M1BackingArena(ExpandedMemoryGeometry.LogicalWords, M1LocalHandle.MaximumWord)) { }

    // Integrated M1F-B arena uses this context's single private page root.
    /// <summary>
    /// Create an integrated table whose managed backing and metadata use the private context
    /// root.
    /// </summary>
    /// <param name="memory">Context providing incarnation, managed pages and selected metadata mode.</param>
    internal M1LocalHandleTable(M1ContextMemory memory) :
        this(memory.Incarnation, M1LocalHandle.MaximumSlot, M1LocalHandle.MaximumWord, 0,
            new M1BackingArena(ExpandedMemoryGeometry.LogicalWords, M1LocalHandle.MaximumWord, memory)) { map = memory.HandleMap; }

    // Bounded private backing arena for the independent M1E-B tests.
    /// <summary>
    /// Create a bounded standalone backed table for independent lifetime and resource tests.
    /// </summary>
    /// <param name="incarnation">Unique process incarnation.</param>
    /// <param name="maximumSlot">Configured maximum slot ID.</param>
    /// <param name="maximumOwners">Maximum owners per object slot.</param>
    /// <param name="firstSlotLastIssued">Prior generation seeded into slot one, or zero for unseeded state.</param>
    /// <param name="arenaWords">Logical arena capacity in words.</param>
    /// <param name="maximumPins">Maximum active kernel pins.</param>
    internal M1LocalHandleTable(M1Incarnation incarnation, int maximumSlot, long maximumOwners,
        int firstSlotLastIssued, int arenaWords, long maximumPins) :
        this(incarnation, maximumSlot, maximumOwners, firstSlotLastIssued,
            new M1BackingArena(arenaWords, maximumPins)) { }

    // Verification constructor: restrict host resource/count limits; seed only slot
    // one before its first test allocation to exercise the architectural last generation.
    /// <summary>
    /// Create a bounded metadata-only table for generation and multiplicity tests.
    /// </summary>
    /// <param name="incarnation">Unique process incarnation.</param>
    /// <param name="maximumSlot">Configured maximum slot ID.</param>
    /// <param name="maximumOwners">Maximum owners per object slot.</param>
    /// <param name="firstSlotLastIssued">Prior generation seeded into slot one, or zero for unseeded state.</param>
    internal M1LocalHandleTable(M1Incarnation incarnation, int maximumSlot, long maximumOwners,
        int firstSlotLastIssued) : this(incarnation, maximumSlot, maximumOwners, firstSlotLastIssued, null) { }

    /// <summary>
    /// Validate table limits and optional test generation seed, initializing reuse state
    /// without publishing any live slot.
    /// </summary>
    /// <param name="incarnation">Process identity authenticating all locally issued tags.</param>
    /// <param name="maximumSlot">Positive slot bound within the architectural range.</param>
    /// <param name="maximumOwners">Positive per-slot owner bound within the signed word range.</param>
    /// <param name="firstSlotLastIssued">Optional historical generation for the first reusable slot.</param>
    /// <param name="arena">Optional payload backing arena; null for metadata-only verification.</param>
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
    /// <summary>
    /// Install a reference-free object by using an empty owning-field layout.
    /// </summary>
    /// <param name="descriptor">Validated object descriptor specifying extent and type.</param>
    /// <param name="owner">Receives a fresh owning reference on success; otherwise default.</param>
    /// <returns>Status of object admission and slot allocation.</returns>
    internal M1HandleStatus TryInstall(M1ObjectDescriptor descriptor, out M1ReferenceWord owner) =>
        TryInstall(descriptor, Array.Empty<int>(), out owner);

    /// <summary>
    /// Validate descriptor and owning-field layout, choose the lowest free slot, and reserve
    /// backing before issuing a fresh generation and owner.
    /// </summary>
    /// <param name="descriptor">Object descriptor specifying logical extent, length and type.</param>
    /// <param name="owningOffsets">Distinct object-relative owning-cell offsets, empty for reference-free objects.</param>
    /// <param name="owner">Receives a fresh owner only on success.</param>
    /// <returns>Success or handle, bounds, ownership or memory-limit rejection.</returns>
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
    /// <summary>
    /// Publish a preflighted live slot, advance reuse/generation accounting and issue its
    /// initial owner.
    /// </summary>
    /// <param name="handle">Fresh local slot and generation.</param>
    /// <param name="slot">Prepared slot witness and target.</param>
    /// <param name="token">Initial owner token belonging to the slot.</param>
    /// <returns>Packed handle with protected tag and owner token.</returns>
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
    /// <param name="reference">Candidate word and capability witnesses.</param>
    /// <returns>Authenticated slot if live in this incarnation and any supplied owner remains valid; otherwise null.</returns>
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
    /// <param name="reference">Tagged candidate object reference, owning or borrowed.</param>
    /// <param name="descriptor">Receives current object descriptor; default if invalid.</param>
    /// <param name="owners">Receives current live owner count; zero if invalid.</param>
    /// <returns>Success or InvalidHandle.</returns>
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
    /// <param name="reference">Candidate live tagged reference, including a linear extent receipt.</param>
    /// <param name="borrowed">Receives packed word and protected tag without an owner token; default on failure.</param>
    /// <returns>Success or InvalidHandle.</returns>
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
    /// <param name="reference">Live tagged object reference.</param>
    /// <param name="retained">Receives an independent owner on success; default otherwise.</param>
    /// <returns>Success, InvalidHandle, OwnershipViolation or ReferenceOverflow.</returns>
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
    /// <param name="source">Existing owning reference, cleared only on successful transfer; copied old tokens become invalid.</param>
    /// <param name="moved">Receives the replacement owner on success; default on failure.</param>
    /// <returns>Success or handle/ownership rejection.</returns>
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
    /// <param name="reference">Owning object reference consumed and cleared on success.</param>
    /// <param name="finalRelease">Receives the descriptor only on final local release, even when a pin preserves backing; otherwise null.</param>
    /// <returns>Success or handle/ownership rejection.</returns>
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
    /// <param name="slot">Authenticated live object slot.</param>
    /// <param name="token">Active owner token to consume.</param>
    /// <param name="finalRelease">Receives descriptor if the last local owner was removed; otherwise null.</param>
    /// <returns>Outgoing owners to release if the backing was reclaimed; otherwise empty.</returns>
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
    /// <summary>
    /// Count of unreclaimed managed backings, including pinned orphans; zero for metadata-only
    /// tables.
    /// </summary>
    internal int BackingCount => arena?.LiveCount ?? 0;
    /// <summary>
    /// Sum of unreclaimed logical object extent words.
    /// </summary>
    internal int BackingWords => arena?.LiveWords ?? 0;
    /// <summary>
    /// Current number of active kernel pins.
    /// </summary>
    internal int PinCount => arena?.PinCount ?? 0;
    /// <summary>
    /// Count of nonzero scalar arena payload words.
    /// </summary>
    internal int NonzeroWords => arena?.NonzeroWords ?? 0;
    /// <summary>
    /// Cumulative number of backing reclaims.
    /// </summary>
    internal long ReclaimedCount => arena?.ReclaimedCount ?? 0;

    /// <summary>
    /// Resolve an object and read a scalar offset through its backing's protected bounds and
    /// layout checks.
    /// </summary>
    /// <param name="reference">Tagged backed object reference.</param>
    /// <param name="offset">Object-relative word offset.</param>
    /// <param name="word">Receives scalar word on success; zero on failure.</param>
    /// <returns>Handle-resolution or protected scalar read status.</returns>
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
    /// <param name="reference">Tagged backed object reference.</param>
    /// <param name="offset">Object-relative word offset.</param>
    /// <param name="word">Signed 27-trit word to write.</param>
    /// <returns>Handle-resolution or protected scalar write status.</returns>
    internal M1HandleStatus TryWriteWord(M1ReferenceWord reference, int offset, long word) =>
        Resolve(reference)?.Backing is { } backing
            ? arena!.TryWrite(backing, offset, word) : M1HandleStatus.InvalidHandle;

    /// <summary>
    /// Acquire a kernel lifetime pin through a live backed object handle.
    /// </summary>
    /// <param name="reference">Live backed object reference.</param>
    /// <param name="pin">Receives a distinct kernel pin, or null on failure.</param>
    /// <returns>Status of handle validation and pin admission.</returns>
    internal M1HandleStatus TryPin(M1ReferenceWord reference, out M1KernelPin? pin)
    {
        pin = null;
        return Resolve(reference)?.Backing is { } backing
            ? arena!.TryPin(backing, out pin) : M1HandleStatus.InvalidHandle;
    }
    /// <summary>
    /// Release a kernel pin and process outgoing edges if this was the last backing hold.
    /// </summary>
    /// <param name="pin">Trusted candidate pin to consume.</param>
    /// <returns>Status of arena pin resolution and release.</returns>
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
    /// <param name="pin">Trusted candidate pin.</param>
    /// <param name="descriptor">Receives current descriptor on success; default on failure.</param>
    /// <returns>Status of arena pin inspection, or InvalidHandle without an arena.</returns>
    internal M1HandleStatus TryInspectPin(M1KernelPin? pin, out M1ObjectDescriptor descriptor)
    {
        descriptor = default;
        return arena is not null ? arena.TryInspectPin(pin, out descriptor) : M1HandleStatus.InvalidHandle;
    }
    /// <summary>
    /// Read a scalar offset through arena pin authority.
    /// </summary>
    /// <param name="pin">Trusted pin.</param>
    /// <param name="offset">Scalar offset in words.</param>
    /// <param name="word">Receives scalar data on success; zero otherwise.</param>
    /// <returns>Status of arena pin read.</returns>
    internal M1HandleStatus TryReadPin(M1KernelPin? pin, int offset, out long word)
    {
        word = 0;
        return arena is not null ? arena.TryReadPin(pin, offset, out word) : M1HandleStatus.InvalidHandle;
    }
    /// <summary>
    /// Write a scalar offset through arena pin authority.
    /// </summary>
    /// <param name="pin">Trusted pin.</param>
    /// <param name="offset">Scalar offset in words.</param>
    /// <param name="word">Numeric word to store.</param>
    /// <returns>Status of arena pin write.</returns>
    internal M1HandleStatus TryWritePin(M1KernelPin? pin, int offset, long word) =>
        arena?.TryWritePin(pin, offset, word) ?? M1HandleStatus.InvalidHandle;
    /// <summary>
    /// Resolve a live object and request overlap-safe relocation of its unpinned backing.
    /// </summary>
    /// <param name="reference">Live backed object reference.</param>
    /// <param name="destination">New logical base in words.</param>
    /// <returns>Status of handle validation and relocation, including busy or memory-limit rejection.</returns>
    internal M1HandleStatus TryRelocate(M1ReferenceWord reference, int destination) =>
        Resolve(reference)?.Backing is { } backing
            ? arena!.TryRelocate(backing, destination) : M1HandleStatus.InvalidHandle;

    // Trusted context teardown invalidates every local owner and borrow even
    // if their host values survive. Return one local-release record per live
    // slot, then cancel all remaining pins. Shared-process grants remain deferred.
    // Integration note: M1ContextMemory.Close now calls CloseLinks before this
    // local-table operation; this method remains responsible for local teardown.
    /// <summary>
    /// Invalidate local tags and owners, release object holds, cancel pins and clear slot
    /// history. Shared mapping teardown is performed separately by the context.
    /// </summary>
    /// <returns>Descriptors of live object slots before teardown in slot order; empty if already closed.</returns>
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
    /// <param name="processId">Unused positive process ID.</param>
    /// <returns>Fresh standalone handle table bound to a new incarnation.</returns>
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
    /// <param name="processId">PID of the active standalone table.</param>
    /// <param name="table">Exact currently registered table for that PID.</param>
    /// <returns>Final local object-release descriptors, returned before PID is reusable.</returns>
    /// <exception cref="InvalidOperationException">PID and table identity do not match.</exception>
    internal IReadOnlyList<M1ObjectDescriptor> Exit(int processId, M1LocalHandleTable table)
    {
        if (!active.TryGetValue(processId, out var found) || !ReferenceEquals(found, table))
            throw new InvalidOperationException("Invalid process incarnation.");
        var released = table.Close();
        active.Remove(processId);
        return released;
    }
}
