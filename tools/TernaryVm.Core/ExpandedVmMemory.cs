using Triad.TernaryAlu;

namespace Triad.TernaryVm;

/// <summary>Single-threaded demand-zero memory with exclusive frame ownership.</summary>
public sealed class ExpandedVmMemory
{
    private readonly ExpandedVmPageTable table = new();
    private readonly ExpandedVmFramePool pool = new();
    private static readonly TritNumber Zero = TritNumber.Parse(new string('0', ExpandedVmMemoryProfile.WordTrits));
    private const int Width = ExpandedVmMemoryProfile.PageWords;

    /// <summary>
    /// Number of logical pages mapped, including demand-zero pages.
    /// </summary>
    public int MappedPages => table.MappedPages;
    /// <summary>
    /// Number of mappings with resident payload.
    /// </summary>
    public int ResidentPages => table.ResidentPages;
    /// <summary>
    /// Allocated physical payload frames in the exclusive pool.
    /// </summary>
    public int AllocatedFrames => pool.AllocatedFrames;
    /// <summary>
    /// Remaining unused payload frames.
    /// </summary>
    public int FreeFrames => pool.FreeFrames;
    /// <summary>
    /// Physical words in allocated frames, whether or not nonzero.
    /// </summary>
    public int ResidentWords => pool.ResidentWords;
    /// <summary>
    /// Root and allocated leaf entry slots, not payload words.
    /// </summary>
    public int ReservedTableEntries => table.ReservedTableEntries;

    /// <summary>
    /// Create a demand-zero page mapping without allocating a payload frame.
    /// </summary>
    /// <param name="pageAddress">Aligned logical page base in words.</param>
    /// <exception cref="InvalidOperationException">Page is already mapped.</exception>
    public void Map(long pageAddress) => table.Map(pageAddress);
    /// <summary>
    /// Inspect a logical address's mapping and residency state.
    /// </summary>
    /// <param name="address">Logical word address within the geometry.</param>
    /// <returns>Unmapped, demand-zero or resident translation, with physical address only for a resident page.</returns>
    public ExpandedVmPageLookup Lookup(long address) => table.Lookup(address);

    /// <summary>
    /// Read a mapped word, returning canonical zero for a nonresident page.
    /// </summary>
    /// <param name="address">Mapped logical word address.</param>
    /// <returns>Stored word, or canonical 27-trit zero for a demand-zero mapping.</returns>
    /// <exception cref="InvalidOperationException">Page is unmapped.</exception>
    public TritNumber Read(long address)
    {
        var entry = RequireMapping(address);
        if (entry.State == ExpandedVmPageState.Nonresident) return Zero;
        int physical = entry.PhysicalAddress!.Value;
        return pool.Read(physical / Width, physical % Width);
    }

    /// <summary>
    /// Store a 27-trit word, allocating and publishing a frame on first write; report
    /// exhausted frames without changing the mapping.
    /// </summary>
    /// <param name="address">Mapped logical word address.</param>
    /// <param name="value">Non-null canonical-width word to store, including explicit zero.</param>
    /// <returns>True when the write completes; false if a required frame cannot be allocated.</returns>
    /// <exception cref="InvalidOperationException">Page is unmapped.</exception>
    /// <exception cref="ArgumentException">Value width is not 27.</exception>
    public bool TryWrite(long address, TritNumber value)
    {
        var entry = RequireMapping(address);
        ArgumentNullException.ThrowIfNull(value);
        if (value.Width != ExpandedVmMemoryProfile.WordTrits)
            throw new ArgumentException("Expected a 27-trit word.", nameof(value));
        if (entry.State == ExpandedVmPageState.Resident)
        {
            int physical = entry.PhysicalAddress!.Value;
            pool.Write(physical / Width, physical % Width, value);
            return true;
        }
        if (!pool.TryAllocate(out int frame)) return false;
        int offset = (int)(address % Width);
        try
        {
            pool.Write(frame, offset, value);
            table.SetFrame(address - offset, frame);
        }
        catch
        {
            pool.Release(frame);
            throw;
        }
        return true;
    }

    /// <summary>
    /// Require a successful checked write or report physical frame exhaustion.
    /// </summary>
    /// <param name="address">Mapped logical word address.</param>
    /// <param name="value">Non-null 27-trit value to store.</param>
    /// <exception cref="InvalidOperationException">Mapping is absent or physical frame allocation fails.</exception>
    public void Write(long address, TritNumber value)
    {
        if (!TryWrite(address, value))
            throw new InvalidOperationException("Physical frame pool exhausted.");
    }

    /// <summary>
    /// Remove an aligned mapping and release its exclusively held resident frame if present.
    /// </summary>
    /// <param name="pageAddress">Aligned logical page base whose mapping is removed.</param>
    /// <exception cref="InvalidOperationException">Page is unmapped.</exception>
    /// <exception cref="ArgumentException">Address is not aligned.</exception>
    public void Unmap(long pageAddress)
    {
        var entry = RequireMapping(pageAddress);
        // Unmap validates alignment before releasing any frame.
        table.Unmap(pageAddress);
        if (entry.State == ExpandedVmPageState.Resident)
            pool.Release(entry.PhysicalAddress!.Value / Width);
    }

    /// <summary>
    /// Require an in-range address to be mapped, whether resident or demand-zero.
    /// </summary>
    /// <param name="address">Logical word address.</param>
    /// <returns>Lookup result for a resident or demand-zero page.</returns>
    /// <exception cref="InvalidOperationException">Address has no mapping.</exception>
    private ExpandedVmPageLookup RequireMapping(long address)
    {
        var entry = table.Lookup(address);
        if (entry.State == ExpandedVmPageState.Unmapped)
            throw new InvalidOperationException("Page is unmapped.");
        return entry;
    }
}
