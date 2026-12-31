using Triad.TernaryAlu;

namespace Triad.TernaryVm;

/// <summary>Single-threaded physical payload pool. Frame IDs are privileged indices, not guest handles.</summary>
public sealed class ExpandedVmFramePool
{
    private readonly TritNumber[]?[] frames = new TritNumber[ExpandedVmMemoryProfile.FrameCount][];
    private static readonly TritNumber Zero = TritNumber.Parse(new string('0', ExpandedVmMemoryProfile.WordTrits));
    public int AllocatedFrames { get; private set; }
    public int FreeFrames => frames.Length - AllocatedFrames;
    public int ResidentWords => AllocatedFrames * ExpandedVmMemoryProfile.PageWords;

    /// <summary>
    /// Allocate the lowest unused frame index and zero-fill its payload; report exhaustion
    /// without modifying the pool.
    /// </summary>
    public bool TryAllocate(out int frame)
    {
        for (int i = 0; i < frames.Length; i++)
        {
            if (frames[i] is not null) continue;
            var words = new TritNumber[ExpandedVmMemoryProfile.PageWords];
            Array.Fill(words, Zero);
            frames[i] = words;
            AllocatedFrames++;
            frame = i;
            return true;
        }
        frame = -1;
        return false;
    }

    /// <summary>
    /// Validate and release an allocated frame, reducing resident storage accounting.
    /// </summary>
    public void Release(int frame)
    {
        _ = RequireFrame(frame);
        frames[frame] = null;
        AllocatedFrames--;
    }

    /// <summary>
    /// Read one payload word at a checked frame and offset.
    /// </summary>
    public TritNumber Read(int frame, int offset)
    {
        ExpandedVmMemoryProfile.PhysicalAddress(frame, offset);
        return RequireFrame(frame)[offset];
    }

    /// <summary>
    /// Write exactly one 27-trit value to a validated frame offset.
    /// </summary>
    public void Write(int frame, int offset, TritNumber value)
    {
        ExpandedVmMemoryProfile.PhysicalAddress(frame, offset);
        ArgumentNullException.ThrowIfNull(value);
        if (value.Width != ExpandedVmMemoryProfile.WordTrits)
            throw new ArgumentException("Expected a 27-trit word.", nameof(value));
        RequireFrame(frame)[offset] = value;
    }

    /// <summary>
    /// Require a valid frame index whose payload array is currently allocated.
    /// </summary>
    private TritNumber[] RequireFrame(int frame)
    {
        ExpandedVmMemoryProfile.PhysicalAddress(frame, 0);
        return frames[frame] ?? throw new InvalidOperationException("Frame is not allocated.");
    }
}
