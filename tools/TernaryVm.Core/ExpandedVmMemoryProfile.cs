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

    /// <summary>
    /// Split a validated logical word address into its directory, page and within-page
    /// offset.
    /// </summary>
    /// <param name="address">Unsigned logical word address below LogicalWords.</param>
    /// <returns>Directory, page and offset indices, each from zero through 728.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Address is outside the logical space.</exception>
    public static (int Directory, int Page, int Offset) Decode(long address)
    {
        if (address < 0 || address >= LogicalWords)
            throw new ArgumentOutOfRangeException(nameof(address));
        return ((int)(address / LogicalPages), (int)(address / PageWords % PageWords), (int)(address % PageWords));
    }

    /// <summary>
    /// Combine three validated 6-trit unsigned address indices into one logical word address.
    /// </summary>
    /// <param name="directory">Unsigned directory index.</param>
    /// <param name="page">Unsigned page index within the directory.</param>
    /// <param name="offset">Unsigned word offset within the page.</param>
    /// <returns>Combined logical word address.</returns>
    /// <exception cref="ArgumentOutOfRangeException">An index falls outside zero through 728.</exception>
    public static int Encode(int directory, int page, int offset)
    {
        ValidateField(directory, nameof(directory));
        ValidateField(page, nameof(page));
        ValidateField(offset, nameof(offset));
        return (directory * PageWords + page) * PageWords + offset;
    }

    /// <summary>
    /// Compute a checked physical word address from frame and within-frame offset.
    /// </summary>
    /// <param name="frame">Installed physical frame index.</param>
    /// <param name="offset">Word offset within the physical frame.</param>
    /// <returns>Physical word address in installed payload memory.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Either index exceeds its geometry.</exception>
    public static int PhysicalAddress(int frame, int offset)
    {
        ValidateField(frame, nameof(frame));
        ValidateField(offset, nameof(offset));
        return frame * PageWords + offset;
    }

    /// <summary>
    /// Require an unsigned geometry field in the range zero through 728.
    /// </summary>
    /// <param name="value">Index to validate.</param>
    /// <param name="name">Parameter name for diagnostic exceptions.</param>
    /// <exception cref="ArgumentOutOfRangeException">Index is outside zero through 728.</exception>
    private static void ValidateField(int value, string name)
    {
        if (value < 0 || value >= PageWords)
            throw new ArgumentOutOfRangeException(name);
    }
}
