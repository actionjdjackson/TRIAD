namespace Triad.Architecture;

/// <summary>Shared geometry of the experimental expanded VM target.</summary>
public static class ExpandedMemoryGeometry
{
    // Data words hold 27 trits. The 18-trit logical address space is
    // partitioned into 6-trit fields (729 distinct offsets per page).
    public const int WordTrits = 27;
    public const int AddressTrits = 18;
    public const int FieldTrits = 6;
    public const int PageWords = 729;
    public const int FrameCount = 729;
    // Installed physical words and logical virtual words use different bounds;
    // a single array cannot consume the entire logical address space as payload.
    public const int InstalledWords = PageWords * FrameCount;
    public const int LogicalPages = PageWords * PageWords;
    public const int LogicalWords = LogicalPages * PageWords;
    public const int ArrayHeaderWords = 3;
    public const int MaximumSingleWordArrayCapacity = LogicalWords - ArrayHeaderWords;
}
