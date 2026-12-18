using Triad.TernaryAlu;

namespace Triad.TernaryVm;

/// <summary>Single-threaded protected heap with demand-zero payload pages.</summary>
public sealed class ExpandedVmHeap
{
    private const int Width = ExpandedVmMemoryProfile.PageWords;
    private static readonly TritNumber Zero = TritNumber.Parse(new string('0', 27));
    private readonly ExpandedVmHandleAllocator handles;
    private readonly ExpandedVmMemory memory = new();
    private readonly Dictionary<ExpandedVmHandle, int> sizes = new();
    private readonly Dictionary<int, int> owners = new();
    public int LiveCount => handles.LiveCount;
    public int LiveWords => handles.LiveWords;
    public int MappedPages => memory.MappedPages;
    public int ResidentPages => memory.ResidentPages;
    public int FreeFrames => memory.FreeFrames;
    public int ReservedTableEntries => memory.ReservedTableEntries;

    public ExpandedVmHeap(int start = 0, int endExclusive = ExpandedVmMemoryProfile.LogicalWords,
        int identifierCount = ExpandedVmHandle.IdentifierCount, int generationLimit = ExpandedVmHandle.MaximumGeneration)
    {
        handles = new(start, endExclusive, identifierCount, generationLimit);
    }

    public bool TryAllocate(int words, out ExpandedVmHandle handle)
    {
        if (!handles.TryAllocate(words, out handle)) return false;
        int start = handles.Resolve(handle, 0);
        int last = (start + words - 1) / Width;
        for (int page = start / Width; page <= last; page++)
        {
            if (owners.TryGetValue(page, out int count)) owners[page] = count + 1;
            else { memory.Map(page * Width); owners.Add(page, 1); }
        }
        sizes.Add(handle, words);
        return true;
    }

    public TritNumber Read(ExpandedVmHandle handle, int offset) => memory.Read(handles.Resolve(handle, offset));
    public bool TryWrite(ExpandedVmHandle handle, int offset, TritNumber value) => memory.TryWrite(handles.Resolve(handle, offset), value);
    public void Write(ExpandedVmHandle handle, int offset, TritNumber value) => memory.Write(handles.Resolve(handle, offset), value);

    public void Release(ExpandedVmHandle handle)
    {
        int start = handles.Resolve(handle, 0);
        int end = start + sizes[handle];
        for (int page = start / Width; page <= (end - 1) / Width; page++)
        {
            int address = page * Width;
            if (owners[page] == 1)
            {
                memory.Unmap(address);
                owners.Remove(page);
            }
            else
            {
                // Never allocate a frame just to clear an already-zero range.
                if (memory.Lookup(address).State == ExpandedVmPageState.Resident)
                    for (int word = Math.Max(start, address); word < Math.Min(end, address + Width); word++)
                        memory.Write(word, Zero);
                owners[page]--;
            }
        }
        handles.Release(handle);
        sizes.Remove(handle);
    }
}
