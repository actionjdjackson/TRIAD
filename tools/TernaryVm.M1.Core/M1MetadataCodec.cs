using Triad.Architecture;

namespace Triad.TernaryVm.M1;

/// <summary>
/// Logical fields of a two-word page entry: backing identity, extent origin, managed holds,
/// mapping kind and data rights.
/// </summary>
/// <param name="BackingId">Positive backing-store identity.</param>
/// <param name="StartPage">Logical start page of the mapped extent.</param>
/// <param name="ManagedUsers">Number of managed holds on the page.</param>
/// <param name="Kind">Page mapping category.</param>
/// <param name="Rights">Data access rights for the mapping.</param>
internal readonly record struct M1PageEntry(long BackingId, int StartPage, int ManagedUsers,
    M1PageKind Kind, M1DataRights Rights);

// Each unsigned field is centered independently, matching the M1 handle
// convention. Checked field sizes keep all intermediate values in Int64.
/// <summary>
/// Codec for the signed 27-trit words of the modeled M1 page table and object descriptors.
/// </summary>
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
    /// <param name="n">Unsigned field residue.</param>
    /// <param name="radix">Odd field radix.</param>
    /// <returns>Centered signed residue in that radix.</returns>
    private static long Center(long n, int radix) => n > radix/2 ? n-radix : n;

    /// <summary>
    /// Extract the least-significant centered field, advance the packed word and restore its
    /// unsigned residue.
    /// </summary>
    /// <param name="word">Packed word; replaced by the remaining higher-order fields after extraction.</param>
    /// <param name="radix">Radix of the least-significant field.</param>
    /// <returns>Unsigned residue of the extracted field.</returns>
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
    /// <param name="words">Encoded metadata record to check.</param>
    /// <param name="length">Required record length in protected words.</param>
    /// <returns>True only when the exact length and each architectural word bound are valid.</returns>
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
    /// <param name="entry">Decoded logical page entry fields.</param>
    /// <returns>True when field domains and rights/kind/hold combinations are valid.</returns>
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
    /// <param name="entry">Logical page entry to encode.</param>
    /// <param name="words">Destination span, which must contain exactly two words; not modified on rejection.</param>
    /// <returns>True when the entry was valid and encoded.</returns>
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
    /// <param name="words">Exactly two protected metadata words.</param>
    /// <param name="entry">Validated page entry on success; default otherwise.</param>
    /// <returns>True when word ranges, marker and field domains are valid.</returns>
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
    /// <param name="d">Trusted logical object descriptor fields.</param>
    /// <returns>True when type, base, extent and length are within their legal domains.</returns>
    private static bool Legal(M1ObjectDescriptor d) =>
        d.Type > 0 && d.Base is >= 0 and < Words && d.ExtentWords > 0 &&
        d.ExtentWords <= Words-d.Base && d.LogicalLength >= 0 && d.LogicalLength <= d.ExtentWords;

    /// <summary>
    /// Pack a descriptor as three words with 18-trit address/size fields and split type
    /// limbs; encode the full-space length with its marker.
    /// </summary>
    /// <param name="d">Logical object descriptor to encode.</param>
    /// <param name="words">Destination span, which must contain exactly three words; unchanged on rejection.</param>
    /// <returns>True when the descriptor was valid and encoded.</returns>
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
    /// <param name="words">Exactly three protected metadata words.</param>
    /// <param name="descriptor">Validated descriptor on success; default otherwise.</param>
    /// <returns>True when word ranges, marker, type fields and extent bounds are valid.</returns>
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
