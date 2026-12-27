using Triad.Architecture;

namespace Triad.TernaryVm;

/// <summary>Experimental M1C geometry; not an executable image version.</summary>
public static class ExpandedVmMemoryProfile
{
    public const int WordTrits = ExpandedMemoryGeometry.WordTrits;
    public const int AddressTrits = ExpandedMemoryGeometry.AddressTrits;
    public const int FieldTrits = ExpandedMemoryGeometry.FieldTrits;
    public const int PageWords = ExpandedMemoryGeometry.PageWords;
    public const int FrameCount = ExpandedMemoryGeometry.FrameCount;
    public const int InstalledWords = ExpandedMemoryGeometry.InstalledWords;
    public const int LogicalPages = ExpandedMemoryGeometry.LogicalPages;
    public const int LogicalWords = ExpandedMemoryGeometry.LogicalWords;

    public const int ArrayHeaderWords = ExpandedMemoryGeometry.ArrayHeaderWords;
    // Scalar protected tags; v6 HIA tags 32–33 are defined by ProtectedComplexElementCodec.
    public const int TritArrayTag = 28;
    public const int BoolArrayTag = 29;
    public const int CharArrayTag = 81;
    public const int StringArrayTag = 82; // Managed string-array kind (not a raw protected-array tag).
    public const int StringObjectTag = 83;
    public const int StringHeaderWords = 3;
    public const int MaximumSingleWordArrayCapacity = ExpandedMemoryGeometry.MaximumSingleWordArrayCapacity;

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
