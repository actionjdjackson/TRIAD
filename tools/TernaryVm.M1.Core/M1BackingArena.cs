using Triad.Architecture;

namespace Triad.TernaryVm.M1;

/// <summary>Stable protected metadata; relocation changes the descriptor, not the backing identity.</summary>
/// <param name="descriptor">Initial object layout with logical base, extent, length and type.</param>
/// <param name="owningOffsets">Distinct logical offsets of protected owning cells.</param>
internal sealed class M1BackingRecord(M1ObjectDescriptor descriptor, IReadOnlyList<int> owningOffsets)
{
    private M1ObjectDescriptor host = descriptor;
    private M1ModeledHandles? map;
    /// <summary>
    /// Positive modeled backing ID after publication; zero in the standalone host
    /// representation.
    /// </summary>
    internal int Id { get; private set; }
    /// <summary>
    /// Current authoritative descriptor, read from protected storage when modeled.
    /// </summary>
    internal M1ObjectDescriptor Descriptor => map?.Descriptor(Id) ?? host;
    /// <summary>
    /// Transfer the descriptor and owning-field layout into protected modeled records, then
    /// discard the host descriptor.
    /// </summary>
    /// <param name="records">Protected slot, descriptor and owning-field store receiving the record.</param>
    internal void Publish(M1ModeledHandles records)
    {
        Id = records.Allocate(host);
        map = records;
        foreach (int offset in OwningFields.Keys) map.SetField(host.Base + offset, 0);
        host = default;
    }
    /// <summary>
    /// Whether a live local handle slot still holds this backing, independently of kernel pins.
    /// </summary>
    internal bool HasLocalSlot { get; private set; } = true;
    // Modeled entries hold only host capability witnesses. Load numeric
    // words and check the layout marker on every access, including scalar IO.
    /// <summary>
    /// Owning-cell offsets mapped to host capability witnesses; modeled numeric words reside in
    /// the protected store.
    /// </summary>
    internal Dictionary<int, M1ReferenceWord> OwningFields { get; } =
        owningOffsets.ToDictionary(offset => offset, _ => default(M1ReferenceWord));
    /// <summary>
    /// Resolve an owning field by offset; in modeled mode reconcile its stored word with the
    /// retained host capability witness.
    /// </summary>
    /// <param name="offset">Object-relative word offset.</param>
    /// <param name="field">Receives the field reference, or the default word if absent; modeled mode reconciles the numeric word.</param>
    /// <returns>True for a declared owning field, including a null field.</returns>
    internal bool TryField(int offset, out M1ReferenceWord field)
    {
        bool found = OwningFields.TryGetValue(offset, out field);
        if (map is null) return found;
        if (map.TryField(Descriptor.Base + offset, out long word) != found ||
            word != (field.Tag?.Handle.Pack() ?? 0))
            throw new InvalidOperationException("Protected owning field mismatch.");
        field = field with { Word = word };
        return found;
    }

    /// <summary>
    /// Enumerate current reference words of all declared owning cells, including nulls,
    /// reconciling modeled fields as needed.
    /// </summary>
    internal IEnumerable<M1ReferenceWord> Edges
    {
        get
        {
            foreach (int offset in OwningFields.Keys)
            {
                TryField(offset, out var edge);
                yield return edge;
            }
        }
    }

    /// <summary>
    /// Replace a protected owning field, keeping its numeric encoding in the modeled store
    /// when enabled.
    /// </summary>
    /// <param name="offset">Declared owning-cell offset.</param>
    /// <param name="field">Replacement owned reference with numeric word and capability witness.</param>
    internal void StoreField(int offset, M1ReferenceWord field)
    {
        if (map is null) OwningFields[offset] = field;
        else
        {
            map.SetField(Descriptor.Base + offset, field.Word);
            OwningFields[offset] = field with { Word = 0 };
        }
    }

    /// <summary>
    /// Remove all owning-field records from both the modeled map and the host witness
    /// collection.
    /// </summary>
    internal void ClearFields()
    {
        if (map is not null)
            foreach (int offset in OwningFields.Keys) map.ClearField(Descriptor.Base + offset);
        OwningFields.Clear();
    }

    /// <summary>
    /// Move the descriptor base and owning-field records without changing backing identity;
    /// stage fields before clearing overlapping addresses.
    /// </summary>
    /// <param name="destination">New logical base address in words; extent and type remain unchanged.</param>
    internal void Relocate(int destination)
    {
        var current = Descriptor;
        var updated = current with { Base = destination };
        if (map is null) { host = updated; return; }
        // Stage every edge before clearing an overlapping source interval.
        var fields = OwningFields.Keys.Select(offset =>
        {
            TryField(offset, out var edge);
            return (offset, edge.Word);
        }).ToArray();
        foreach (var field in fields) map.ClearField(current.Base + field.offset);
        foreach (var field in fields) map.SetField(destination + field.offset, field.Word);
        map.Update(Id, updated);
    }
    /// <summary>
    /// Mark the local slot invalidated while allowing outstanding kernel pins to preserve the
    /// backing.
    /// </summary>
    internal void DropLocalSlot() => HasLocalSlot = false;
}

/// <summary>Trusted kernel lifetime token; not a guest handle, and never transferable as a numeric word.</summary>
/// <param name="backing">Backing whose lifetime the independent pin preserves.</param>
internal sealed class M1KernelPin(M1BackingRecord backing)
{
    /// <summary>
    /// Protected backing associated with this pin.
    /// </summary>
    internal M1BackingRecord Backing { get; } = backing;
    /// <summary>
    /// Whether this pin has not yet been consumed.
    /// </summary>
    internal bool Active { get; private set; } = true;
    /// <summary>
    /// Invalidate the kernel pin after its lifetime hold has been released.
    /// </summary>
    internal void Consume() => Active = false;
}

/// <summary>
/// Private, bounded reference arena of sparse logical words. All operations are
/// serialized by the trusted caller. No physical paging, guest access, or grants.
/// </summary>
internal sealed class M1BackingArena
{
    // The standalone arena does not implement paging itself. In the integrated
    // processor, managed scalar payload resides in M1ContextMemory page frames;
    // shared grants are coordinated separately by the context and kernel.
    private readonly int capacity;
    private readonly long maximumPins;
    private readonly HashSet<M1BackingRecord> live = new();
    private readonly HashSet<M1KernelPin> pins = new();
    // Used only for historical standalone M1E replay. Integrated objects
    // store scalar payload exclusively in the context's managed page frames.
    private readonly Dictionary<int, long> words = new();
    private readonly M1ContextMemory? memory;

    /// <summary>
    /// Construct the arena with bounded logical capacity and pin limit; an integrated context
    /// supplies managed page storage.
    /// </summary>
    /// <param name="capacity">Maximum logical words addressable in the arena.</param>
    /// <param name="maximumPins">Maximum simultaneous live pins.</param>
    /// <param name="memory">Optional context providing page-backed managed payload and modeled metadata; null for the standalone fixture.</param>
    /// <exception cref="ArgumentOutOfRangeException">Capacity or pin limit falls outside its supported domain.</exception>
    internal M1BackingArena(int capacity, long maximumPins, M1ContextMemory? memory = null)
    {
        if (capacity is < 1 or > ExpandedMemoryGeometry.LogicalWords)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        if (maximumPins is < 1 or > M1LocalHandle.MaximumWord)
            throw new ArgumentOutOfRangeException(nameof(maximumPins));
        this.capacity = capacity;
        this.maximumPins = maximumPins;
        this.memory = memory;
    }

    /// <summary>
    /// Number of unreclaimed objects, including pinned orphans.
    /// </summary>
    internal int LiveCount => live.Count;
    /// <summary>
    /// Total logical extent words of unreclaimed objects.
    /// </summary>
    internal int LiveWords { get; private set; }
    /// <summary>
    /// Number of active kernel pins.
    /// </summary>
    internal int PinCount => pins.Count;
    /// <summary>
    /// Number of nonzero scalar payload words, excluding owning-field metadata.
    /// </summary>
    internal int NonzeroWords => memory?.ManagedNonzeroWords ?? words.Count;
    /// <summary>
    /// Cumulative count of backings reclaimed since arena creation.
    /// </summary>
    internal long ReclaimedCount { get; private set; }
    /// <summary>
    /// Live backing records, for trusted inspection and reconciliation.
    /// </summary>
    internal IEnumerable<M1BackingRecord> Records => live;
    /// <summary>
    /// Total declared owning cells across live records, including null fields.
    /// </summary>
    internal int OwningFieldCount => live.Sum(r => r.OwningFields.Count);
    /// <summary>
    /// Count of populated owning cells, counting duplicate child references separately.
    /// </summary>
    internal int OwningEdgeCount => live.Sum(r => r.Edges.Count(v => v != default));

    /// <summary>
    /// Check that a positive extent lies completely inside the arena without overflowing its
    /// endpoint.
    /// </summary>
    /// <param name="start">Proposed logical starting word.</param>
    /// <param name="count">Positive extent length in words.</param>
    /// <returns>True when the entire nonempty extent lies within capacity.</returns>
    internal bool InRange(int start, int count) => start >= 0 && start < capacity &&
        count > 0 && count <= capacity - start;
    /// <summary>
    /// Detect intersection with a live backing, optionally excluding the record being
    /// relocated.
    /// </summary>
    /// <param name="start">Proposed starting word.</param>
    /// <param name="count">Extent length in words.</param>
    /// <param name="except">Optional existing backing omitted from the overlap check.</param>
    /// <returns>True when the interval intersects any other live extent.</returns>
    private bool Overlaps(int start, int count, M1BackingRecord? except = null) =>
        live.Any(r => !ReferenceEquals(r, except) && start < r.Descriptor.Base + r.Descriptor.ExtentWords &&
            r.Descriptor.Base < start + count);

    /// <summary>
    /// Reserve a nonoverlapping object extent and its owning-field layout; acquire managed
    /// page holds before publishing a live backing.
    /// </summary>
    /// <param name="descriptor">Proposed object descriptor.</param>
    /// <param name="owningOffsets">Declared owning-cell layout offsets.</param>
    /// <param name="backing">Receives the new live backing on success; null on denial.</param>
    /// <returns>Success, ObjectBounds or MemoryLimitExceeded.</returns>
    internal M1HandleStatus TryAllocate(M1ObjectDescriptor descriptor, IReadOnlyList<int> owningOffsets, out M1BackingRecord? backing)
    {
        backing = null;
        if (!InRange(descriptor.Base, descriptor.ExtentWords)) return M1HandleStatus.ObjectBounds;
        if (Overlaps(descriptor.Base, descriptor.ExtentWords)) return M1HandleStatus.MemoryLimitExceeded;
        var record = new M1BackingRecord(descriptor, owningOffsets);
        if (memory is not null && !memory.TryHoldManaged(descriptor.Base, descriptor.ExtentWords))
            return M1HandleStatus.MemoryLimitExceeded;
        if (memory?.HandleMap is { } map) record.Publish(map);
        live.Add(record);
        LiveWords += descriptor.ExtentWords;
        backing = record;
        return M1HandleStatus.Success;
    }

    /// <summary>
    /// Obtain the authoritative pin count from modeled records or count the live host pin
    /// witnesses.
    /// </summary>
    /// <param name="record">Live backing whose pin count is needed.</param>
    /// <returns>Count of pins from the selected metadata implementation.</returns>
    private long CountPins(M1BackingRecord record) => memory?.HandleMap?.Pins(record.Id) ?? pins.Count(p => ReferenceEquals(p.Backing, record));

    /// <summary>
    /// Issue a new independent kernel pin for a live local backing, respecting the pin limit.
    /// </summary>
    /// <param name="record">Live backing with a valid local slot.</param>
    /// <param name="pin">Receives a distinct active pin on success; otherwise null.</param>
    /// <returns>Success, InvalidHandle or ReferenceOverflow.</returns>
    internal M1HandleStatus TryPin(M1BackingRecord record, out M1KernelPin? pin)
    {
        pin = null;
        if (!live.Contains(record) || !record.HasLocalSlot) return M1HandleStatus.InvalidHandle;
        if (pins.Count >= maximumPins) return M1HandleStatus.ReferenceOverflow;
        var token = new M1KernelPin(record);
        memory?.HandleMap?.AdjustPins(record.Id, 1);
        pins.Add(token);
        pin = token;
        return M1HandleStatus.Success;
    }

    /// <summary>
    /// Resolve a still-active pin belonging to this arena, including a pinned orphan whose
    /// local slot was released.
    /// </summary>
    /// <param name="pin">Candidate trusted pin, possibly null or consumed.</param>
    /// <returns>Pinned live backing when the token belongs to this arena; otherwise null.</returns>
    internal M1BackingRecord? ResolvePin(M1KernelPin? pin) =>
        pin is not null && pin.Active && pins.Contains(pin) && live.Contains(pin.Backing) ? pin.Backing : null;

    /// <summary>
    /// Read the current protected descriptor through a valid kernel pin.
    /// </summary>
    /// <param name="pin">Candidate trusted pin.</param>
    /// <param name="descriptor">Receives the current descriptor on success; otherwise default.</param>
    /// <returns>Success or InvalidHandle.</returns>
    internal M1HandleStatus TryInspectPin(M1KernelPin? pin, out M1ObjectDescriptor descriptor)
    {
        descriptor = default;
        if (ResolvePin(pin) is not { } record) return M1HandleStatus.InvalidHandle;
        descriptor = record.Descriptor;
        return M1HandleStatus.Success;
    }

    /// <summary>
    /// Consume a pin and reclaim the backing if no other lifetime holds remain; return child
    /// owners for release.
    /// </summary>
    /// <param name="pin">Trusted pin to consume.</param>
    /// <param name="released">Receives outgoing owned edges if final reclamation occurs; otherwise an empty array.</param>
    /// <returns>Success or InvalidHandle.</returns>
    internal M1HandleStatus TryUnpin(M1KernelPin? pin, out M1ReferenceWord[] released)
    {
        released = [];
        if (ResolvePin(pin) is not { } record) return M1HandleStatus.InvalidHandle;
        memory?.HandleMap?.AdjustPins(record.Id, -1);
        pins.Remove(pin!);
        pin!.Consume();
        released = ReclaimIfUnheld(record);
        return M1HandleStatus.Success;
    }

    /// <summary>
    /// Drop the local slot's lifetime hold; reclaim only if the backing is no longer pinned.
    /// </summary>
    /// <param name="record">Backing whose local slot has been invalidated.</param>
    /// <returns>Outgoing owner references if the backing is reclaimed, otherwise an empty array.</returns>
    /// <exception cref="InvalidOperationException">Backing is not live or its local hold was already dropped.</exception>
    internal M1ReferenceWord[] ReleaseLocal(M1BackingRecord record)
    {
        if (!live.Contains(record) || !record.HasLocalSlot)
            throw new InvalidOperationException("Backing local slot already released.");
        record.DropLocalSlot();
        return ReclaimIfUnheld(record);
    }

    /// <summary>
    /// Enumerate nonzero scalar payload within an extent, using managed frames or the
    /// standalone sparse fixture.
    /// </summary>
    /// <param name="d">Descriptor specifying the logical payload range.</param>
    /// <returns>Nonzero scalar word entries with absolute logical addresses.</returns>
    private IEnumerable<KeyValuePair<int, long>> ExtentPayload(M1ObjectDescriptor d) =>
        memory is not null ? memory.ManagedPayload(d.Base, d.ExtentWords) :
            words.Where(pair => pair.Key >= d.Base && pair.Key < d.Base + d.ExtentWords);

    /// <summary>
    /// Reclaim an unheld backing exactly once, clear its payload and fields, drop page holds
    /// and return outgoing child owners.
    /// </summary>
    /// <param name="record">Backing whose local slot or pin hold may have ended.</param>
    /// <returns>Outgoing owners to release if the backing was reclaimed; otherwise an empty array.</returns>
    private M1ReferenceWord[] ReclaimIfUnheld(M1BackingRecord record)
    {
        if (record.HasLocalSlot || CountPins(record) != 0) return [];
        // The table releases these owner capabilities iteratively. They belong
        // to the backing, not the local slot, so a pinned orphan retains them.
        var released = record.Edges.Where(v => v != default).ToArray();
        record.ClearFields();
        var d = record.Descriptor;
        if (memory is not null)
        {
            memory.ClearManaged(d.Base, d.ExtentWords);
            memory.DropManaged(d.Base, d.ExtentWords);
        }
        else foreach (var entry in ExtentPayload(d).ToArray()) words.Remove(entry.Key);
        if (!live.Remove(record)) throw new InvalidOperationException("Backing reclaimed twice.");
        memory?.HandleMap?.Free(record.Id);
        LiveWords -= d.ExtentWords;
        ReclaimedCount++;
        return released;
    }

    /// <summary>
    /// Read a checked scalar offset of a live backing; owning-field offsets are inaccessible
    /// through the scalar path.
    /// </summary>
    /// <param name="record">Live backing, including one retained by a kernel pin.</param>
    /// <param name="offset">Word offset within the backing extent.</param>
    /// <param name="word">Receives scalar data or zero on failure or an untouched word.</param>
    /// <returns>Success or a handle, bounds or ownership rejection.</returns>
    internal M1HandleStatus TryRead(M1BackingRecord record, int offset, out long word)
    {
        word = 0;
        if (!live.Contains(record)) return M1HandleStatus.InvalidHandle;
        if (offset < 0 || offset >= record.Descriptor.ExtentWords) return M1HandleStatus.ObjectBounds;
        if (record.TryField(offset, out _)) return M1HandleStatus.OwnershipViolation;
        word = memory is not null ? memory.ReadManaged(record.Descriptor.Base + offset) : words.GetValueOrDefault(record.Descriptor.Base + offset);
        return M1HandleStatus.Success;
    }

    /// <summary>
    /// Write a checked scalar word into a live backing; stage demand-zero frame allocation
    /// and forbid writes to owning fields.
    /// </summary>
    /// <param name="record">Live backing.</param>
    /// <param name="offset">Word offset within the backing extent.</param>
    /// <param name="word">Signed 27-trit value to store.</param>
    /// <returns>Success or a handle, bounds, ownership or memory-limit rejection.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Word is not representable in the signed word range.</exception>
    internal M1HandleStatus TryWrite(M1BackingRecord record, int offset, long word)
    {
        if (!live.Contains(record)) return M1HandleStatus.InvalidHandle;
        if (offset < 0 || offset >= record.Descriptor.ExtentWords) return M1HandleStatus.ObjectBounds;
        if (record.TryField(offset, out _)) return M1HandleStatus.OwnershipViolation;
        if (word < -M1LocalHandle.MaximumWord || word > M1LocalHandle.MaximumWord)
            throw new ArgumentOutOfRangeException(nameof(word));
        int address = record.Descriptor.Base + offset;
        if (memory is not null)
            return memory.TryWriteManaged(address, word) ? M1HandleStatus.Success : M1HandleStatus.MemoryLimitExceeded;
        if (word == 0) words.Remove(address);
        else words[address] = word;
        return M1HandleStatus.Success;
    }

    /// <summary>
    /// Read a scalar word through a validated kernel pin, even after user access has ended.
    /// </summary>
    /// <param name="pin">Trusted pin that may retain an orphan.</param>
    /// <param name="offset">Scalar word offset.</param>
    /// <param name="word">Receives data on success or zero on failure.</param>
    /// <returns>Status from pin validation or checked read.</returns>
    internal M1HandleStatus TryReadPin(M1KernelPin? pin, int offset, out long word)
    {
        word = 0;
        return ResolvePin(pin) is { } record ? TryRead(record, offset, out word) : M1HandleStatus.InvalidHandle;
    }
    /// <summary>
    /// Write a scalar word through a validated kernel pin using the ordinary protected bounds
    /// and field checks.
    /// </summary>
    /// <param name="pin">Trusted pin to authorize access.</param>
    /// <param name="offset">Scalar word offset.</param>
    /// <param name="word">Signed 27-trit data word.</param>
    /// <returns>Status from pin validation or checked write.</returns>
    internal M1HandleStatus TryWritePin(M1KernelPin? pin, int offset, long word) =>
        ResolvePin(pin) is { } record ? TryWrite(record, offset, word) : M1HandleStatus.InvalidHandle;

    /// <summary>
    /// Relocate an unpinned live backing with overlap-safe staged payload; obtain destination
    /// holds and frames before changing its descriptor.
    /// </summary>
    /// <param name="record">Live backing with a local slot and no pins.</param>
    /// <param name="destination">New logical word base.</param>
    /// <returns>Success or a handle, bounds, busy or memory-limit rejection; modeled denial precedes descriptor publication.</returns>
    internal M1HandleStatus TryRelocate(M1BackingRecord record, int destination)
    {
        if (!live.Contains(record) || !record.HasLocalSlot) return M1HandleStatus.InvalidHandle;
        var d = record.Descriptor;
        if (!InRange(destination, d.ExtentWords)) return M1HandleStatus.ObjectBounds;
        if (CountPins(record) != 0) return M1HandleStatus.ObjectBusy;
        if (Overlaps(destination, d.ExtentWords, record)) return M1HandleStatus.MemoryLimitExceeded;
        if (destination == d.Base) return M1HandleStatus.Success;

        // All modeled denials precede publication. Stage nonzero words for an
        // overlap-safe move; untouched words remain demand-zero in this reference.
        var staged = ExtentPayload(d).ToArray();
        if (memory is not null)
        {
            // Hold destination pages before dropping old pages. If a new
            // commitment or frame cannot be staged, the old extent survives.
            if (!memory.TryHoldManaged(destination,d.ExtentWords))
                return M1HandleStatus.MemoryLimitExceeded;
            if (!memory.TryPrepareManaged(staged.Select(e => destination + e.Key - d.Base)))
            {
                memory.DropManaged(destination,d.ExtentWords);
                return M1HandleStatus.MemoryLimitExceeded;
            }
            memory.ClearManaged(d.Base,d.ExtentWords);
            foreach (var entry in staged)
                memory.WritePreparedManaged(destination + entry.Key - d.Base,entry.Value);
            memory.DropManaged(d.Base,d.ExtentWords);
        }
        else
        {
            foreach (var entry in staged) words.Remove(entry.Key);
            foreach (var entry in staged) words.Add(destination + (entry.Key - d.Base), entry.Value);
        }
        record.Relocate(destination); // update exactly one protected descriptor
        return M1HandleStatus.Success;
    }

    // Dropping a process incarnation cancels its remaining pins, including
    // orphaned pinned backings whose last local slot was already invalidated.
    /// <summary>
    /// Cancel outstanding pins after local slots have been released and verify all backing data
    /// has been reclaimed.
    /// </summary>
    internal void Close()
    {
        if (live.Any(r => r.HasLocalSlot))
            throw new InvalidOperationException("Close requires all local slots to be released first.");
        foreach (var pin in pins.ToArray())
            if (TryUnpin(pin, out _) != M1HandleStatus.Success) throw new InvalidOperationException("Pin cancellation failed.");
        if (live.Count != 0 || NonzeroWords != 0 || LiveWords != 0)
            throw new InvalidOperationException("Closed arena retained backing data.");
    }

    /// <summary>
    /// Reconcile local slots, pin witnesses, nonoverlapping extents, managed page holds and
    /// sparse payload with the arena ledger.
    /// </summary>
    /// <param name="localRecords">Backing records witnessed by the live local slots.</param>
    /// <exception cref="InvalidOperationException">Local membership, lifetime, layout, pin, payload or accounting invariants disagree.</exception>
    internal void ValidateInvariants(IEnumerable<M1BackingRecord> localRecords)
    {
        var local = localRecords.ToArray();
        if (local.Distinct().Count() != local.Length || !local.ToHashSet().SetEquals(live.Where(r => r.HasLocalSlot)))
            throw new InvalidOperationException("Local-slot/backing membership mismatch.");
        int total = 0, end = 0;
        foreach (var record in live.OrderBy(r => r.Descriptor.Base))
        {
            var d = record.Descriptor;
            if (memory?.HandleMap is not null && CountPins(record) != pins.Count(p => p.Backing == record))
                throw new InvalidOperationException("Protected pin count mismatch.");
            if (!InRange(d.Base, d.ExtentWords) || d.Base < end ||
                (!record.HasLocalSlot && CountPins(record) == 0))
                throw new InvalidOperationException("Backing extent or lifetime mismatch.");
            total += d.ExtentWords;
            end = d.Base + d.ExtentWords;
        }
        memory?.ValidateManagedRanges(live.Select(r => r.Descriptor));
        if (memory is not null && words.Count != 0)
            throw new InvalidOperationException("Integrated arena cannot have shadow scalar payload.");
        if (live.Any(r => r.OwningFields.Keys.Any(offset => offset < 0 || offset >= r.Descriptor.ExtentWords ||
                (memory is not null ? memory.ReadManaged(r.Descriptor.Base + offset) != 0 : words.ContainsKey(r.Descriptor.Base + offset)))))
            throw new InvalidOperationException("Owning field layout or raw payload mismatch.");
        if (total != LiveWords || pins.Count > maximumPins ||
            pins.Any(p => !p.Active || !live.Contains(p.Backing)) ||
            (memory is not null ? memory.AllManagedPayload() : words).Any(pair => pair.Value == 0 || pair.Value < -M1LocalHandle.MaximumWord || pair.Value > M1LocalHandle.MaximumWord ||
                !live.Any(r => pair.Key >= r.Descriptor.Base && pair.Key < r.Descriptor.Base + r.Descriptor.ExtentWords)))
            throw new InvalidOperationException("Backing/pin/payload ledger mismatch.");
    }
}
