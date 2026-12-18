namespace Triad.TernaryVm;

/// <summary>Experimental M1C geometry; not an executable image version.</summary>
public static class ExpandedVmMemoryProfile
{
    public const int WordTrits = 27;
    public const int AddressTrits = 18;
    public const int FieldTrits = 6;
    public const int PageWords = 729;
    public const int FrameCount = 729;
    public const int InstalledWords = PageWords * FrameCount;
    public const int LogicalPages = PageWords * PageWords;
    public const int LogicalWords = LogicalPages * PageWords;

    public static (int Directory, int Page, int Offset) Decode(long address)
    {
        if (address < 0 || address >= LogicalWords)
            throw new ArgumentOutOfRangeException(nameof(address));
        return ((int)(address / LogicalPages), (int)(address / PageWords % PageWords), (int)(address % PageWords));
    }

    public static int Encode(int directory, int page, int offset)
    {
        ValidateField(directory, nameof(directory));
        ValidateField(page, nameof(page));
        ValidateField(offset, nameof(offset));
        return (directory * PageWords + page) * PageWords + offset;
    }

    public static int PhysicalAddress(int frame, int offset)
    {
        ValidateField(frame, nameof(frame));
        ValidateField(offset, nameof(offset));
        return frame * PageWords + offset;
    }

    private static void ValidateField(int value, string name)
    {
        if (value < 0 || value >= PageWords)
            throw new ArgumentOutOfRangeException(name);
    }
}
