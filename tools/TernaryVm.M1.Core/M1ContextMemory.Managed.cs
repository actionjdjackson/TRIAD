namespace Triad.TernaryVm.M1;

/// <summary>
/// Context-side managed object storage; the trusted arena holds pages by object extent,
/// independently of resident payload frames.
/// </summary>
internal sealed partial class M1ContextMemory
{
    private M1LocalHandleTable? handles;

    internal M1LocalHandleTable Handles
    {
        get
        {
            if (handles is not null) return handles;
            if (Closed) throw new InvalidOperationException("Context closed.");
            return handles = new M1LocalHandleTable(this);
        }
    }

    /// <summary>
    /// Enumerate the page numbers intersected by a previously validated, nonempty word
    /// extent.
    /// </summary>
    private static IEnumerable<int> Covered(int start, int count)
    {
        for (int p = start / Width; p <= (start + count - 1) / Width; p++)
            yield return p;
    }

    /// <summary>
    /// Resolve an automatically managed page that still has an object hold; missing or
    /// incompatible state is an invariant violation.
    /// </summary>
    private Page ManagedAt(int page)
    {
        if (AtPage(page) is not { ManagedUsers: > 0 } mapped || mapped.Extent.Kind != M1PageKind.Managed)
            throw new InvalidOperationException("Managed access without backing hold.");
        return mapped;
    }

    // Trusted arena only. Object-level overlap and span checks precede this
    // page-level reservation; other contexts, raw/code and manual placeholders
    // cannot share the automatically managed pages.
    internal bool TryHoldManaged(int start, int count)
    {
        if (Closed || !SpanValid(start,count) || count == 0) return false;
        int missing = 0;
        foreach (int p in Covered(start,count))
        {
            if (StackActive && p == GuardPage) return false;
            var page = AtPage(p);
            if (page is null) missing++;
            else if (page.Extent.Kind != M1PageKind.Managed || page.ManagedUsers == 0) return false;
        }
        if (!CanMap(missing)) return false;
        foreach (int p in Covered(start,count))
        {
            if (AtPage(p) is null && Reserve(p,1,M1DataRights.ReadWrite,M1PageKind.Managed,out _) != M1MemoryStatus.Success)
                throw new InvalidOperationException("Managed placement changed after preflight.");
            AtPage(p)!.ManagedUsers++;
        }
        return true;
    }

    // Drop a hold without touching any other payload (also used to roll back a
    // speculative destination). The arena clears the released object extent
    // explicitly on committed reclamation or relocation.
    internal void DropManaged(int start,int count)
    {
        foreach (int p in Covered(start,count))
        {
            var page = ManagedAt(p);
            if (--page.ManagedUsers == 0) Remove(page.Extent);
        }
    }

    /// <summary>
    /// Zero the resident portions of an object extent without touching adjacent objects
    /// sharing its pages.
    /// </summary>
    internal void ClearManaged(int start,int count)
    {
        foreach (int p in Covered(start,count))
        {
            if (ManagedAt(p).Frame is not { } frame) continue;
            int lo = Math.Max(start,p*Width)-p*Width;
            int hi = Math.Min(start+count,(p+1)*Width)-p*Width;
            Array.Clear(frame,lo,hi-lo);
        }
    }

    /// <summary>
    /// Read a trusted managed address, treating an unmaterialized page as zero.
    /// </summary>
    internal long ReadManaged(int address) => ManagedAt(address/Width).Frame?[address%Width] ?? 0;

    /// <summary>
    /// Stage any required frame before storing a scalar word in its managed page.
    /// </summary>
    internal bool TryWriteManaged(int address,long word)
    {
        var page = ManagedAt(address/Width);
        if (!TryMaterialize([page])) return false;
        page.Frame![address%Width] = word;
        return true;
    }

    /// <summary>
    /// Materialize all distinct managed pages needed by an impending multiword update,
    /// atomically with respect to frame allocation failure.
    /// </summary>
    internal bool TryPrepareManaged(IEnumerable<int> addresses) =>
        TryMaterialize(addresses.Select(a => a/Width).Distinct().Select(ManagedAt));

    /// <summary>
    /// Store a word into a managed frame whose residency was already prepared by the caller.
    /// </summary>
    internal void WritePreparedManaged(int address,long word) =>
        ManagedAt(address/Width).Frame![address%Width] = word;

    /// <summary>
    /// Enumerate nonzero words within the given managed extent without materializing its
    /// untouched pages.
    /// </summary>
    internal IEnumerable<KeyValuePair<int,long>> ManagedPayload(int start,int count)
    {
        foreach (int p in Covered(start,count))
        {
            if (ManagedAt(p).Frame is not { } frame) continue;
            int lo = Math.Max(start,p*Width)-p*Width;
            int hi = Math.Min(start+count,(p+1)*Width)-p*Width;
            for (int i = lo; i < hi; i++)
                if (frame[i] != 0) yield return new(p*Width+i,frame[i]);
        }
    }

    /// <summary>
    /// Walk present page-map regions to enumerate pages with automatic managed-object holds.
    /// </summary>
    private IEnumerable<(int Id,Page Page)> AutomaticManagedPages()
    {
        for (int r = 0; r < Width; r++)
            if (Entries(r) != 0)
                for (int p = 0; p < Width; p++)
                    if (AtPage(r*Width+p) is { ManagedUsers: > 0 } page)
                        yield return (r*Width+p,page);
    }

    /// <summary>
    /// Enumerate every nonzero scalar payload word across automatically managed pages for
    /// invariant checks.
    /// </summary>
    internal IEnumerable<KeyValuePair<int,long>> AllManagedPayload()
    {
        foreach (var (id,page) in AutomaticManagedPages())
            if (page.Frame is { } frame)
                for (int i = 0; i < Width; i++)
                    if (frame[i] != 0) yield return new(id*Width+i,frame[i]);
    }

    internal int ManagedNonzeroWords => AllManagedPayload().Count();
    internal int ManagedPageCount => AutomaticManagedPages().Count();

    /// <summary>
    /// Reconstruct expected per-page hold counts from live object descriptors and reconcile
    /// them with actual managed mappings.
    /// </summary>
    internal void ValidateManagedRanges(IEnumerable<M1ObjectDescriptor> descriptors)
    {
        var counts = new Dictionary<int,int>();
        foreach (var d in descriptors)
            foreach (int p in Covered(d.Base,d.ExtentWords))
                counts[p] = counts.GetValueOrDefault(p)+1;
        foreach (var (id,page) in AutomaticManagedPages())
        {
            if (page.Extent.Kind != M1PageKind.Managed || page.Extent.Pages != 1 ||
                counts.GetValueOrDefault(id) != page.ManagedUsers)
                throw new InvalidOperationException("Managed page hold mismatch.");
            counts.Remove(id);
        }
        if (counts.Count != 0) throw new InvalidOperationException("Managed extent lost its page mapping.");
    }
}
