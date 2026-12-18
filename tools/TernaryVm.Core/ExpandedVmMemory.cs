using Triad.TernaryAlu;

namespace Triad.TernaryVm;

/// <summary>Single-threaded demand-zero memory with exclusive frame ownership.</summary>
public sealed class ExpandedVmMemory
{
    private readonly ExpandedVmPageTable table = new();
    private readonly ExpandedVmFramePool pool = new();
    private static readonly TritNumber Zero = TritNumber.Parse(new string('0', ExpandedVmMemoryProfile.WordTrits));
    private const int Width = ExpandedVmMemoryProfile.PageWords;

    public int MappedPages => table.MappedPages;
    public int ResidentPages => table.ResidentPages;
    public int AllocatedFrames => pool.AllocatedFrames;
    public int FreeFrames => pool.FreeFrames;
    public int ResidentWords => pool.ResidentWords;
    public int ReservedTableEntries => table.ReservedTableEntries;

    public void Map(long pageAddress) => table.Map(pageAddress);
    public ExpandedVmPageLookup Lookup(long address) => table.Lookup(address);

    public TritNumber Read(long address)
    {
        var entry = RequireMapping(address);
        if (entry.State == ExpandedVmPageState.Nonresident) return Zero;
        int physical = entry.PhysicalAddress!.Value;
        return pool.Read(physical / Width, physical % Width);
    }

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

    public void Write(long address, TritNumber value)
    {
        if (!TryWrite(address, value))
            throw new InvalidOperationException("Physical frame pool exhausted.");
    }

    public void Unmap(long pageAddress)
    {
        var entry = RequireMapping(pageAddress);
        // Unmap validates alignment before releasing any frame.
        table.Unmap(pageAddress);
        if (entry.State == ExpandedVmPageState.Resident)
            pool.Release(entry.PhysicalAddress!.Value / Width);
    }

    private ExpandedVmPageLookup RequireMapping(long address)
    {
        var entry = table.Lookup(address);
        if (entry.State == ExpandedVmPageState.Unmapped)
            throw new InvalidOperationException("Page is unmapped.");
        return entry;
    }
}
