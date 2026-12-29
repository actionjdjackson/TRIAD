using Triad.Architecture;

namespace Triad.TernaryVm.M1;

/// <summary>Frozen M1A P2 balanced fields. No legacy/expanded-v5/v6 handle conversion.</summary>
internal readonly record struct M1LocalHandle(int Slot, int Generation)
{
    internal const int SlotRadix = 531_441;
    internal const int MaximumSlot = SlotRadix - 1;
    internal const int GenerationRadix = 14_348_907;
    internal const int MaximumGeneration = GenerationRadix - 1;
    internal const long MaximumWord = 3_812_798_742_493;

    private static long Center(int value, int radix) => value > radix / 2 ? (long)value - radix : value;

    internal long Pack()
    {
        if (this == default) return 0;
        if (Slot is < 1 or > MaximumSlot || Generation is < 1 or > MaximumGeneration)
            throw new ArgumentOutOfRangeException(nameof(Slot), "Both fields must be nonzero.");
        return Center(Slot, SlotRadix) + SlotRadix * Center(Generation, GenerationRadix);
    }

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
internal readonly record struct M1ObjectDescriptor(int Type, int Base, int ExtentWords, int LogicalLength)
{
    internal void Validate()
    {
        if (Type <= 0 || Base < 0 || Base >= ExpandedMemoryGeometry.LogicalWords ||
            ExtentWords <= 0 || ExtentWords > ExpandedMemoryGeometry.LogicalWords - Base ||
            LogicalLength < 0 || LogicalLength > ExtentWords)
            throw new ArgumentException("Invalid trusted object descriptor.");
    }
}

/// <summary>Reference identity, not a guest numeric process ID or a reusable credential.</summary>
internal sealed class M1Incarnation(int processId)
{
    internal int ProcessId { get; } = processId;
}
internal sealed class M1ProtectedTag(M1Incarnation incarnation, M1LocalHandle handle)
{
    internal M1Incarnation Incarnation { get; } = incarnation;
    internal M1LocalHandle Handle { get; } = handle;
}

/// <summary>One transferable owning capability. Ordinary numeric words cannot create this.</summary>
internal sealed class M1OwnerToken(M1ProtectedTag tag)
{
    internal M1ProtectedTag Tag { get; } = tag;
    internal bool Active { get; private set; } = true;
    internal void Consume() => Active = false;
}

/// <summary>Host-only tagged word. A numeric instruction would use Numeric, never propagate Tag.</summary>
internal readonly record struct M1ReferenceWord(long Word, M1ProtectedTag? Tag, M1OwnerToken? Owner)
{
    internal static M1ReferenceWord Numeric(long word)
    {
        if (word < -M1LocalHandle.MaximumWord || word > M1LocalHandle.MaximumWord)
            throw new ArgumentOutOfRangeException(nameof(word));
        return new(word, null, null);
    }
}

internal enum M1HandleStatus { Success, InvalidHandle, HandleLimitExceeded, ReferenceOverflow, OwnershipViolation, ObjectBounds, ObjectBusy, MemoryLimitExceeded }
