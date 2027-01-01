namespace Triad.TernaryVm.M1;

/// <summary>A trusted retaining-store request; default reference represents null.</summary>
/// <param name="Offset">Object-relative word offset of the owning cell.</param>
/// <param name="Reference">Candidate child object reference, or canonical null to clear the field.</param>
internal readonly record struct M1OwningStore(int Offset, M1ReferenceWord Reference);

/// <summary>
/// Local slot-table extension for protected acyclic object graphs and iterative child
/// ownership reclamation.
/// </summary>
internal sealed partial class M1LocalHandleTable
{
    /// <summary>
    /// Total declared owning-field positions in unreclaimed backing records.
    /// </summary>
    internal int OwningFieldCount => arena?.OwningFieldCount ?? 0;
    /// <summary>
    /// Number of populated outgoing ownership edges, counting duplicate child references
    /// separately.
    /// </summary>
    internal int OwningEdgeCount => arena?.OwningEdgeCount ?? 0;

    /// <summary>
    /// Resolve a parent handle and load its owning field as a borrow, never transferring the
    /// stored owner's token.
    /// </summary>
    /// <param name="parent">Tagged live parent object reference.</param>
    /// <param name="offset">Object-relative owning-field offset.</param>
    /// <param name="borrowed">Receives a nonowning child reference or default for null or failure.</param>
    /// <returns>Status of parent/field resolution.</returns>
    internal M1HandleStatus TryLoadOwning(M1ReferenceWord parent, int offset, out M1ReferenceWord borrowed) =>
        LoadOwning(Resolve(parent)?.Backing, offset, out borrowed);

    // A pin-held orphan retains the fields of its backing. Load only; the
    // token is not authority to perform arbitrary owning stores.
    /// <summary>
    /// Read an owning field through a trusted kernel pin, including a pinned orphan, without
    /// conferring owning-store authority.
    /// </summary>
    /// <param name="pin">Candidate kernel pin.</param>
    /// <param name="offset">Object-relative owning-field offset.</param>
    /// <param name="borrowed">Receives a nonowning child reference or default for null or failure.</param>
    /// <returns>Status of pin and field resolution.</returns>
    internal M1HandleStatus TryLoadOwningPin(M1KernelPin? pin, int offset, out M1ReferenceWord borrowed) =>
        LoadOwning(arena?.ResolvePin(pin), offset, out borrowed);

    /// <summary>
    /// Check the parent backing, offset and field layout, then return a validated borrow or
    /// canonical null.
    /// </summary>
    /// <param name="parent">Resolved parent backing or null if authority was invalid.</param>
    /// <param name="offset">Object-relative word offset.</param>
    /// <param name="borrowed">Receives borrowed child reference or canonical null.</param>
    /// <returns>Success or handle, object-bounds or ownership rejection.</returns>
    private M1HandleStatus LoadOwning(M1BackingRecord? parent, int offset, out M1ReferenceWord borrowed)
    {
        borrowed = default;
        if (parent is null) return M1HandleStatus.InvalidHandle;
        if (offset < 0 || offset >= parent.Descriptor.ExtentWords) return M1HandleStatus.ObjectBounds;
        if (!parent.TryField(offset, out var stored)) return M1HandleStatus.OwnershipViolation;
        if (stored == default) return M1HandleStatus.Success;
        // The stored owner is never exported. The load grants only a borrow.
        if (TryBorrow(stored, out borrowed) != M1HandleStatus.Success)
            throw new InvalidOperationException("Owning field has lost its live child.");
        return M1HandleStatus.Success;
    }

    /// <summary>
    /// Apply a single retaining-store request through the same transactional preflight as a
    /// multi-field update.
    /// </summary>
    /// <param name="parent">Tagged parent object reference.</param>
    /// <param name="offset">Declared owning-field offset.</param>
    /// <param name="child">Tagged child object reference or canonical null.</param>
    /// <returns>Status of the retaining-store transaction.</returns>
    internal M1HandleStatus TryStoreOwning(M1ReferenceWord parent, int offset, M1ReferenceWord child) =>
        TryStoreOwning(parent, [new(offset, child)]);

    // Transaction over distinct fields of a single backing. The entire incoming
    // multiplicity must fit before any outgoing edge is released. A same-child
    // replacement is a no-op even at the owner limit. Evaluate requests in order.
    /// <summary>
    /// Preflight a transaction over distinct owning cells, reject cycles and excessive incoming
    /// multiplicity, then retain new children before releasing replaced edges.
    /// </summary>
    /// <param name="parent">Tagged live parent object reference.</param>
    /// <param name="stores">Ordered list of distinct field updates; references are borrowed for retention rather than consumed.</param>
    /// <returns>Success or handle, bounds, ownership or reference-overflow rejection; no modeled denial after preflight.</returns>
    internal M1HandleStatus TryStoreOwning(M1ReferenceWord parent, IReadOnlyList<M1OwningStore> stores)
    {
        if (Resolve(parent)?.Backing is not { } backing) return M1HandleStatus.InvalidHandle;
        ArgumentNullException.ThrowIfNull(stores);
        var seen = new HashSet<int>();
        var incoming = new Dictionary<Slot, int>();
        var changes = new List<(int Offset, M1ReferenceWord Old, Slot? Child)>();
        foreach (var (offset, reference) in stores)
        {
            if (offset < 0 || offset >= backing.Descriptor.ExtentWords) return M1HandleStatus.ObjectBounds;
            if (!seen.Add(offset) || !backing.TryField(offset, out var old))
                return M1HandleStatus.OwnershipViolation;
            Slot? child = null;
            if (reference != default)
            {
                child = Resolve(reference);
                if (child?.Backing is null) return M1HandleStatus.InvalidHandle;
            }

            // Resolve first: a forged or consumed copy cannot be used to bypass validation.
            if (old == default ? child is null : ReferenceEquals(old.Tag, child?.Tag)) continue;
            if (child is not null)
            {
                if (Reaches(child.Backing!, backing)) return M1HandleStatus.OwnershipViolation;
                int n = incoming.GetValueOrDefault(child) + 1;
                if (n > maximumOwners - child.Owners) return M1HandleStatus.ReferenceOverflow;
                incoming[child] = n;
            }
            changes.Add((offset, old, child));
        }

        // Modeled denials end here. Retain every new edge before publishing
        // replacements or releasing old edges (including edges into subgraphs).
        var replacements = new M1ReferenceWord[changes.Count];
        for (int i = 0; i < changes.Count; i++)
            if (changes[i].Child is { } slot)
            {
                var token = new M1OwnerToken(slot.Tag);
                slot.Tokens.Add(token);
                slot.Owners++;
                TotalOwners++;
                replacements[i] = new(slot.Tag.Handle.Pack(), slot.Tag, token);
            }
        for (int i = 0; i < changes.Count; i++)
            backing.StoreField(changes[i].Offset, replacements[i]);
        ReleaseEdges(changes.Where(c => c.Old != default).Select(c => c.Old));
        return M1HandleStatus.Success;
    }

    // All existing edges form a DAG. A transaction only changes outgoing edges
    // of one parent, so reaching that parent from any incoming child suffices.
    /// <summary>
    /// Determine whether a backing is reachable through existing owning edges by iterative
    /// graph traversal.
    /// </summary>
    /// <param name="start">Starting child backing.</param>
    /// <param name="target">Parent backing to detect.</param>
    /// <returns>True if the target is reachable, including the start itself.</returns>
    private bool Reaches(M1BackingRecord start, M1BackingRecord target)
    {
        var pending = new Stack<M1BackingRecord>();
        var seen = new HashSet<M1BackingRecord>();
        pending.Push(start);
        while (pending.TryPop(out var record))
        {
            if (ReferenceEquals(record, target)) return true;
            if (!seen.Add(record)) continue;
            foreach (var reference in record.Edges)
                if (reference != default)
                    pending.Push(ResolveEdge(reference).Backing!);
        }
        return false;
    }

    /// <summary>
    /// Resolve an existing protected edge to its live child slot, requiring an owning token.
    /// </summary>
    /// <param name="edge">Existing nonnull owned child edge.</param>
    /// <returns>Authenticated live child slot with a backing.</returns>
    /// <exception cref="InvalidOperationException">Protected edge no longer authenticates a live owning child.</exception>
    private Slot ResolveEdge(M1ReferenceWord edge) =>
        edge.Owner is not null && Resolve(edge) is { Backing: not null } slot
            ? slot : throw new InvalidOperationException("Invalid protected edge.");

    // No recursion: a very deep ownership chain cannot overflow the host stack.
    /// <summary>
    /// Iteratively consume outgoing owners and enqueue newly reclaimed descendants, avoiding
    /// host stack growth proportional to graph depth.
    /// </summary>
    /// <param name="edges">Outgoing child owners whose parent backing has been reclaimed or whose fields were replaced.</param>
    private void ReleaseEdges(IEnumerable<M1ReferenceWord> edges)
    {
        var pending = new Queue<M1ReferenceWord>(edges);
        while (pending.TryDequeue(out var edge))
            foreach (var child in ReleaseOne(ResolveEdge(edge), edge.Owner!, out _))
                pending.Enqueue(child);
    }

    /// <summary>
    /// Validate unique edge tokens and the acyclic graph by topological traversal, counting
    /// duplicate edges and pin-held orphan backings.
    /// </summary>
    private void ValidateOwningGraph()
    {
        if (arena is null) return;
        var indegree = arena.Records.ToDictionary(r => r, _ => 0);
        var tokens = new HashSet<M1OwnerToken>();
        foreach (var record in arena.Records)
            foreach (var edge in record.Edges)
            {
                if (edge == default) continue;
                var child = ResolveEdge(edge).Backing!;
                if (!tokens.Add(edge.Owner!))
                    throw new InvalidOperationException("Edge owner reused.");
                indegree[child]++;
            }
        // Kahn's algorithm counts duplicate edges separately and includes
        // orphaned pinned backings even though they no longer have a local slot.
        var pending = new Queue<M1BackingRecord>(indegree.Where(p => p.Value == 0).Select(p => p.Key));
        int visited = 0;
        while (pending.TryDequeue(out var record))
        {
            visited++;
            foreach (var edge in record.Edges)
                if (edge != default)
                {
                    var child = ResolveEdge(edge).Backing!;
                    if (--indegree[child] == 0) pending.Enqueue(child);
                }
        }
        if (visited != indegree.Count)
            throw new InvalidOperationException("Owning graph contains a cycle.");
    }
}
