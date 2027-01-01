namespace Triad.TernaryVm;

/// <summary>
/// Three page lookup states: absent mapping, mapped demand-zero and mapped resident.
/// </summary>
public enum ExpandedVmPageState { Unmapped, Nonresident, Resident }

/// <summary>
/// Page translation result with physical word address only when resident.
/// </summary>
/// <param name="State">Mapping state for the requested logical word.</param>
/// <param name="PhysicalAddress">Physical word address within the resident frame, or null if unmapped or demand-zero.</param>
public readonly record struct ExpandedVmPageLookup(ExpandedVmPageState State, int? PhysicalAddress);

/// <summary>Host-managed experimental two-level mapping model. Does not own frames.</summary>
public sealed class ExpandedVmPageTable
{
    private const int Width = ExpandedVmMemoryProfile.PageWords;
    // Null leaf: absent directory. Null entry: unmapped. -1: mapped, nonresident.
    private readonly int?[]?[] _root = new int?[Width][];
    private readonly int[] _counts = new int[Width];
    /// <summary>
    /// Number of allocated second-level tables containing at least one mapped page.
    /// </summary>
    public int AllocatedLeafTables { get; private set; }
    /// <summary>
    /// Number of mapped logical pages regardless of residency.
    /// </summary>
    public int MappedPages { get; private set; }
    /// <summary>
    /// Number of mapped pages assigned physical frames.
    /// </summary>
    public int ResidentPages { get; private set; }
    /// <summary>
    /// Total entry slots reserved in the root and allocated leaf tables.
    /// </summary>
    public int ReservedTableEntries => Width * (1 + AllocatedLeafTables);

    /// <summary>
    /// Install a new aligned page entry, allocating its leaf table if needed and accounting
    /// for optional residency.
    /// </summary>
    /// <param name="pageAddress">Aligned logical page base in words.</param>
    /// <param name="frame">Optional physical frame index; null creates a demand-zero mapping.</param>
    /// <exception cref="InvalidOperationException">Page already has a mapping.</exception>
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
    /// <param name="pageAddress">Aligned base of an existing logical mapping.</param>
    /// <param name="frame">Replacement physical frame index, or null to mark nonresident; frame ownership remains the caller's responsibility.</param>
    /// <exception cref="InvalidOperationException">Page is unmapped.</exception>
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
    /// <param name="pageAddress">Aligned logical page base to remove; frame reclamation is external to this table.</param>
    /// <exception cref="InvalidOperationException">Page is unmapped.</exception>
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
    /// <param name="address">Logical word address.</param>
    /// <returns>Translation with mapping state and optional physical word address.</returns>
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
    /// <param name="address">Logical address which must be page-aligned.</param>
    /// <returns>Directory and leaf page indices.</returns>
    /// <exception cref="ArgumentException">Address is not page-aligned.</exception>
    private static (int, int) PageFields(long address)
    {
        var (d, p, offset) = ExpandedVmMemoryProfile.Decode(address);
        if (offset != 0) throw new ArgumentException("Page address must be aligned.", nameof(address));
        return (d, p);
    }

    /// <summary>
    /// Validate the optional physical frame index before changing the table.
    /// </summary>
    /// <param name="frame">Optional frame index; null is valid for nonresident pages.</param>
    /// <exception cref="ArgumentOutOfRangeException">Present frame index lies outside the geometry.</exception>
    private static void ValidateFrame(int? frame)
    {
        if (frame.HasValue) ExpandedVmMemoryProfile.PhysicalAddress(frame.Value, 0);
    }
}
