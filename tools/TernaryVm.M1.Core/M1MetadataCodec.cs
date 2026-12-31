using Triad.Architecture;

namespace Triad.TernaryVm.M1;

/// <summary>
/// Logical fields of a two-word page entry: backing identity, extent origin, managed holds,
/// mapping kind and data rights.
/// </summary>
internal readonly record struct M1PageEntry(long BackingId, int StartPage, int ManagedUsers,
    M1PageKind Kind, M1DataRights Rights);

// Each unsigned field is centered independently, matching the M1 handle
// convention. Checked field sizes keep all intermediate values in Int64.
internal static class M1MetadataCodec
{
    internal const int PageWords = 2, ObjectWords = 3;
    private const int Pages = ExpandedMemoryGeometry.LogicalPages;
    private const int Words = ExpandedMemoryGeometry.LogicalWords;
    private const int Limb = 19_683; // 3^9
    private const int Users = 2_187; // 3^7

    /// <summary>
    /// Center an unsigned field residue within its own balanced radix before packing.
    /// </summary>
    private static long Center(long n, int radix) => n > radix/2 ? n-radix : n;

    /// <summary>
    /// Extract the least-significant centered field, advance the packed word and restore its
    /// unsigned residue.
    /// </summary>
    private static int Take(ref long word, int radix)
    {
        long field = word % radix;
        if (field > radix/2) field -= radix;
        if (field < -(radix/2)) field += radix;
        word = (word-field)/radix;
        return (int)(field < 0 ? field+radix : field);
    }

    /// <summary>
    /// Require the exact record length and signed 27-trit range for every encoded word.
    /// </summary>
    private static bool Valid(ReadOnlySpan<long> words, int length)
    {
        if (words.Length != length) return false;
        foreach (long w in words)
            if (w is < -M1LocalHandle.MaximumWord or > M1LocalHandle.MaximumWord) return false;
        return true;
    }

    /// <summary>
    /// Check page-entry field domains and permitted combinations of mapping kind, rights and
    /// managed holds.
    /// </summary>
    private static bool Legal(M1PageEntry entry) =>
        entry.BackingId is > 0 and <= M1LocalHandle.MaximumWord &&
        entry.StartPage is >= 0 and < Pages &&
        entry.ManagedUsers is >= 0 and <= ExpandedMemoryGeometry.PageWords &&
        entry.Rights is >= M1DataRights.None and <= M1DataRights.ReadWrite &&
        (entry.ManagedUsers == 0 || entry.Kind == M1PageKind.Managed && entry.Rights == M1DataRights.ReadWrite) &&
        entry.Kind switch
        {
            M1PageKind.Raw or M1PageKind.Managed => true,
            M1PageKind.Code => entry.Rights == M1DataRights.ReadOnly && entry.StartPage == 0,
            M1PageKind.Stack => entry.Rights == M1DataRights.ReadWrite,
            M1PageKind.Shared => entry.Rights != M1DataRights.None,
            _ => false
        };

    /// <summary>
    /// Encode a valid page entry as two protected words with a layout marker in the second
    /// word.
    /// </summary>
    internal static bool TryPackPage(M1PageEntry entry, Span<long> words)
    {
        if (words.Length != PageWords || !Legal(entry)) return false;
        words[0] = entry.BackingId;
        words[1] = Center(entry.StartPage,Pages) + Pages * (Center(entry.ManagedUsers,Users) +
            Users * (Center((int)entry.Kind,9) + 9L * ((int)entry.Rights + 3L)));
        return true;
    }

    /// <summary>
    /// Decode the two-word page entry and reject invalid fields or an unexpected format
    /// marker.
    /// </summary>
    internal static bool TryUnpackPage(ReadOnlySpan<long> words, out M1PageEntry entry)
    {
        entry = default;
        if (!Valid(words,PageWords)) return false;
        long w = words[1];
        int start = Take(ref w,Pages), users = Take(ref w,Users), kind = Take(ref w,9);
        int rights = Take(ref w,3);
        var candidate = new M1PageEntry(words[0],start,users,(M1PageKind)kind,
            (M1DataRights)(rights == 2 ? -1 : rights));
        if (w != 1 || !Legal(candidate)) return false;
        entry = candidate;
        return true;
    }

    /// <summary>
    /// Validate object type, base, positive extent and logical length before packing.
    /// </summary>
    private static bool Legal(M1ObjectDescriptor d) =>
        d.Type > 0 && d.Base is >= 0 and < Words && d.ExtentWords > 0 &&
        d.ExtentWords <= Words-d.Base && d.LogicalLength >= 0 && d.LogicalLength <= d.ExtentWords;

    /// <summary>
    /// Pack a descriptor as three words with 18-trit address/size fields and split type
    /// limbs; encode the full-space length with its marker.
    /// </summary>
    internal static bool TryPackObject(M1ObjectDescriptor d, Span<long> words)
    {
        if (words.Length != ObjectWords || !Legal(d)) return false;
        words[0] = Center(d.Base,Words) + Words*Center(d.Type%Limb,Limb);
        words[1] = Center(d.ExtentWords-1,Words) + Words*Center(d.Type/Limb%Limb,Limb);
        long marker = d.LogicalLength == Words ? 2 : 1;
        words[2] = Center(d.LogicalLength%Words,Words) + Words*(Center(d.Type/Words,9) + 9*marker);
        return true;
    }

    /// <summary>
    /// Recover descriptor fields and type limbs, check the layout marker and reject
    /// inconsistent or out-of-range records.
    /// </summary>
    internal static bool TryUnpackObject(ReadOnlySpan<long> words, out M1ObjectDescriptor descriptor)
    {
        descriptor = default;
        if (!Valid(words,ObjectWords)) return false;
        long a = words[0], b = words[1], c = words[2];
        int start = Take(ref a,Words), extent = Take(ref b,Words)+1, length = Take(ref c,Words);
        long type = Take(ref a,Limb) + (long)Limb*Take(ref b,Limb) + (long)Words*Take(ref c,9);
        if (type > int.MaxValue || c is not (1 or 2) || (c == 2 && length != 0)) return false;
        var candidate = new M1ObjectDescriptor((int)type,start,extent,c == 2 ? Words : length);
        if (!Legal(candidate)) return false;
        descriptor = candidate;
        return true;
    }
}
