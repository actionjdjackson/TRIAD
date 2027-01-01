using Triad.Architecture;

namespace Triad.TernaryVm.M1;

/// <summary>Frozen M1A P2 balanced fields. No legacy/expanded-v5/v6 handle conversion.</summary>
/// <param name="Slot">Process-local slot residue; zero is reserved for null.</param>
/// <param name="Generation">Generation residue for the slot; zero is reserved for null.</param>
internal readonly record struct M1LocalHandle(int Slot, int Generation)
{
    internal const int SlotRadix = 531_441;
    internal const int MaximumSlot = SlotRadix - 1;
    internal const int GenerationRadix = 14_348_907;
    internal const int MaximumGeneration = GenerationRadix - 1;
    internal const long MaximumWord = 3_812_798_742_493;

    /// <summary>
    /// Convert an unsigned field residue to its independently centered balanced
    /// representation.
    /// </summary>
    /// <param name="value">Unsigned field residue in its radix.</param>
    /// <param name="radix">Odd radix of the balanced field.</param>
    /// <returns>Centered signed residue.</returns>
    private static long Center(int value, int radix) => value > radix / 2 ? (long)value - radix : value;

    /// <summary>
    /// Pack the local slot and generation into a 27-trit word; reserve all-zero for null and
    /// reject mixed zero fields.
    /// </summary>
    /// <returns>Packed signed 27-trit encoding, or zero for the default null handle.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A non-null handle contains an invalid slot or generation.</exception>
    internal long Pack()
    {
        if (this == default) return 0;
        if (Slot is < 1 or > MaximumSlot || Generation is < 1 or > MaximumGeneration)
            throw new ArgumentOutOfRangeException(nameof(Slot), "Both fields must be nonzero.");
        return Center(Slot, SlotRadix) + SlotRadix * Center(Generation, GenerationRadix);
    }

    /// <summary>
    /// Decode a numeric handle encoding, restoring unsigned residues without granting
    /// authority or checking liveness.
    /// </summary>
    /// <param name="word">Raw signed word to decode without authority.</param>
    /// <param name="handle">Decoded numeric identity on success; default on rejection or canonical null.</param>
    /// <returns>True for canonical null or a syntactically valid non-null identity, not evidence of liveness or ownership.</returns>
    internal static bool TryDecode(long word, out M1LocalHandle handle)
    {
        handle = default;
        if (word < -MaximumWord || word > MaximumWord) return false;
        if (word == 0) return true; // canonical null, not dereferenceable
        long low = word % SlotRadix;
        if (low > SlotRadix / 2) low -= SlotRadix;
        if (low < -SlotRadix / 2) low += SlotRadix;
        long high = (word - low) / SlotRadix;
        int slot = (int)(low < 0 ? low + SlotRadix : low);
        int generation = (int)(high < 0 ? high + GenerationRadix : high);
        if (slot == 0 || generation == 0) return false;
        handle = new(slot, generation);
        return true;
    }
}

/// <summary>Trusted host descriptor; typed object layout and process page rights are checked by later kernel stages.</summary>
/// <param name="Type">Positive descriptor type identifier.</param>
/// <param name="Base">Start address in process-local logical words.</param>
/// <param name="ExtentWords">Positive allocated word count.</param>
/// <param name="LogicalLength">Logical object length checked against the extent's word bound.</param>
internal readonly record struct M1ObjectDescriptor(int Type, int Base, int ExtentWords, int LogicalLength)
{
    /// <summary>
    /// Validate trusted descriptor shape, positive type and extent, and logical length
    /// against the logical word range.
    /// </summary>
    /// <exception cref="ArgumentException">The trusted descriptor has invalid type, extent or length fields.</exception>
    internal void Validate()
    {
        if (Type <= 0 || Base < 0 || Base >= ExpandedMemoryGeometry.LogicalWords ||
            ExtentWords <= 0 || ExtentWords > ExpandedMemoryGeometry.LogicalWords - Base ||
            LogicalLength < 0 || LogicalLength > ExtentWords)
            throw new ArgumentException("Invalid trusted object descriptor.");
    }
}

/// <summary>Reference identity, not a guest numeric process ID or a reusable credential.</summary>
/// <param name="processId">Numeric process identifier associated with this unique host identity object.</param>
internal sealed class M1Incarnation(int processId)
{
    /// <summary>
    /// Numeric process ID label; incarnation identity remains the object identity.
    /// </summary>
    internal int ProcessId { get; } = processId;
}
/// <summary>
/// Opaque provenance witness binding a local handle to its particular process incarnation.
/// </summary>
/// <param name="incarnation">Host identity of the originating process incarnation.</param>
/// <param name="handle">Process-local slot and generation witnessed by the tag.</param>
internal sealed class M1ProtectedTag(M1Incarnation incarnation, M1LocalHandle handle)
{
    /// <summary>
    /// Specific process incarnation to which this provenance witness belongs.
    /// </summary>
    internal M1Incarnation Incarnation { get; } = incarnation;
    /// <summary>
    /// Local numeric handle whose provenance this tag authenticates.
    /// </summary>
    internal M1LocalHandle Handle { get; } = handle;
}

/// <summary>One transferable owning capability. Ordinary numeric words cannot create this.</summary>
/// <param name="tag">Protected provenance witness carried by the owner token.</param>
internal sealed class M1OwnerToken(M1ProtectedTag tag)
{
    /// <summary>
    /// Protected provenance witness associated with the capability.
    /// </summary>
    internal M1ProtectedTag Tag { get; } = tag;
    /// <summary>
    /// True until the owner token has been consumed.
    /// </summary>
    internal bool Active { get; private set; } = true;
    /// <summary>
    /// Mark a transferred or released owner token inactive so it cannot authorize a second
    /// release.
    /// </summary>
    internal void Consume() => Active = false;
}

/// <summary>Host-only tagged word. A numeric instruction would use Numeric, never propagate Tag.</summary>
/// <param name="Word">Signed architectural word value.</param>
/// <param name="Tag">Optional host-only provenance witness; null for numeric words.</param>
/// <param name="Owner">Optional owning capability distinct from a bare borrow or numeric encoding.</param>
internal readonly record struct M1ReferenceWord(long Word, M1ProtectedTag? Tag, M1OwnerToken? Owner)
{
    /// <summary>
    /// Construct a checked numeric word with neither tag nor owning capability.
    /// </summary>
    /// <param name="word">Signed 27-trit numeric value.</param>
    /// <returns>An untagged, non-owning reference-word container.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The numeric word exceeds the architectural signed range.</exception>
    internal static M1ReferenceWord Numeric(long word)
    {
        if (word < -M1LocalHandle.MaximumWord || word > M1LocalHandle.MaximumWord)
            throw new ArgumentOutOfRangeException(nameof(word));
        return new(word, null, null);
    }
}

/// <summary>
/// Local-handle operation outcomes for identity, bounds, lifetime, ownership and resource
/// failures.
/// </summary>
internal enum M1HandleStatus { Success, InvalidHandle, HandleLimitExceeded, ReferenceOverflow, OwnershipViolation, ObjectBounds, ObjectBusy, MemoryLimitExceeded }
