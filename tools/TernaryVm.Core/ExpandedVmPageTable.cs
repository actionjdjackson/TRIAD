namespace Triad.TernaryVm;

/// <summary>
/// Three page lookup states: absent mapping, mapped demand-zero and mapped resident.
/// </summary>
public enum ExpandedVmPageState { Unmapped, Nonresident, Resident }

/// <summary>
/// Page translation result with physical word address only when resident.
/// </summary>
public readonly record struct ExpandedVmPageLookup(ExpandedVmPageState State, int? PhysicalAddress);

/// <summary>Host-managed experimental two-level mapping model. Does not own frames.</summary>
public sealed class ExpandedVmPageTable
{
    private const int Width = ExpandedVmMemoryProfile.PageWords;
    // Null leaf: absent directory. Null entry: unmapped. -1: mapped, nonresident.
    private readonly int?[]?[] _root = new int?[Width][];
    private readonly int[] _counts = new int[Width];
    public int AllocatedLeafTables { get; private set; }
    public int MappedPages { get; private set; }
    public int ResidentPages { get; private set; }
    public int ReservedTableEntries => Width * (1 + AllocatedLeafTables);

    /// <summary>
    /// Install a new aligned page entry, allocating its leaf table if needed and accounting
    /// for optional residency.
    /// </summary>
    public void Map(long pageAddress, int? frame = null)
    {
        var (d, p) = PageFields(pageAddress);
        ValidateFrame(frame);
        if (_root[d]?[p] is not null)
            throw new InvalidOperationException("Page already mapped.");
        if (_root[d] is null)
        {
            _root[d] = new int?[Width];
            AllocatedLeafTables++;
        }
        _root[d]![p] = frame ?? -1;
        _counts[d]++;
        MappedPages++;
        if (frame.HasValue) ResidentPages++;
    }

    /// <summary>
    /// Change a mapped page's physical frame assignment while maintaining resident count.
    /// </summary>
    public void SetFrame(long pageAddress, int? frame)
    {
        var (d, p) = PageFields(pageAddress);
        ValidateFrame(frame);
        var leaf = _root[d];
        if (leaf is null || leaf[p] is not int old)
            throw new InvalidOperationException("Page is unmapped.");
        if (old >= 0) ResidentPages--;
        leaf[p] = frame ?? -1;
        if (frame.HasValue) ResidentPages++;
    }

    /// <summary>
    /// Remove an aligned mapping and discard its leaf table when the final page is removed.
    /// </summary>
    public void Unmap(long pageAddress)
    {
        var (d, p) = PageFields(pageAddress);
        var leaf = _root[d];
        if (leaf is null || leaf[p] is not int old)
            throw new InvalidOperationException("Page is unmapped.");
        if (old >= 0) ResidentPages--;
        leaf[p] = null;
        MappedPages--;
        if (--_counts[d] == 0)
        {
            _root[d] = null;
            AllocatedLeafTables--;
        }
    }

    /// <summary>
    /// Translate a checked logical address or return unmapped/nonresident status without
    /// allocating storage.
    /// </summary>
    public ExpandedVmPageLookup Lookup(long address)
    {
        var (d, p, offset) = ExpandedVmMemoryProfile.Decode(address);
        int? entry = _root[d]?[p];
        if (!entry.HasValue) return new(ExpandedVmPageState.Unmapped, null);
        if (entry.Value < 0) return new(ExpandedVmPageState.Nonresident, null);
        return new(ExpandedVmPageState.Resident,
            ExpandedVmMemoryProfile.PhysicalAddress(entry.Value, offset));
    }

    /// <summary>
    /// Decode the directory/page indices of an aligned logical page base.
    /// </summary>
    private static (int, int) PageFields(long address)
    {
        var (d, p, offset) = ExpandedVmMemoryProfile.Decode(address);
        if (offset != 0) throw new ArgumentException("Page address must be aligned.", nameof(address));
        return (d, p);
    }

    /// <summary>
    /// Validate the optional physical frame index before changing the table.
    /// </summary>
    private static void ValidateFrame(int? frame)
    {
        if (frame.HasValue) ExpandedVmMemoryProfile.PhysicalAddress(frame.Value, 0);
    }
}
