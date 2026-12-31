namespace Triad.TernaryVm;

// A plan is not a heap mutation. In particular Reclaim must be preflighted
// by the typed-object owner before the final allocation is destroyed.
internal enum ExpandedVmOwnershipAction
{
    None,
    Write,
    Reclaim
}

/// <summary>
/// Pure ownership transition result: no effect, a replacement positive count word or a final
/// reclamation request.
/// </summary>
internal readonly record struct ExpandedVmOwnershipPlan(ExpandedVmOwnershipAction Action, TritNumber? Word = null);

/// <summary>
/// C4J-D1A: pure checked ownership-word transition primitive. The input
/// is the current authoritative 27-trit metadata word, not a handle.
/// This does not validate reference identity, allocate, write or reclaim.
/// </summary>
internal static class ExpandedVmOwnershipWord
{
    internal const int Width = ExpandedVmMemoryProfile.WordTrits;
    internal const long MaximumCount = 3_812_798_742_493L;
    // TritNumber is immutable, so the initial word can be shared safely.
    internal static TritNumber Initial { get; } = TernaryVmInteger.FromInt64(1);

    /// <summary>
    /// Check that a correctly sized ownership word is positive using its highest nonzero
    /// digit.
    /// </summary>
    internal static bool IsLiveCount(TritNumber? word)
    {
        if (word is null || word.Width != Width) return false;
        // In balanced ternary the highest nonzero digit determines sign.
        // Neither zero nor a negative word denotes a live owner count.
        for (int i = Width - 1; i >= 0; i--)
        {
            sbyte digit = word.GetDigit(i);
            if (digit != 0) return digit > 0;
        }
        return false;
    }

    // Validate the entire signed operation before the count. None means
    // no write, Write carries a new positive word, and Reclaim carries no
    // word: zero must never be published as the count of a live object.
    // On every failure the plan is default (no effects).
    internal static TernaryVmTrap? Plan(TritNumber? word, long operation, out ExpandedVmOwnershipPlan plan)
    {
        plan = default;
        if (operation is < -1 or > 1) return TernaryVmTrap.InvalidSystemCall;
        if (word is null || !IsLiveCount(word)) return TernaryVmTrap.InvalidEncoding;
        if (operation == 0) return null;
        if (operation == -1 && word.Equals(Initial))
        {
            plan = new(ExpandedVmOwnershipAction.Reclaim);
            return null;
        }

        // Use the existing checked, digit-level arithmetic model. With a
        // positive input, the only reachable overflow is retain at max.
        var result = BalancedTernaryAlu.Run(
            operation == 1 ? AluOperation.Add : AluOperation.Subtract, word, Initial);
        if (result is TrapOutcome { Trap: AluTrap.Overflow })
            return TernaryVmTrap.ArithmeticOverflow;
        if (result is not IntegerOutcome integer || !IsLiveCount(integer.Value))
            throw new InvalidOperationException("Unexpected ownership arithmetic outcome.");
        plan = new(ExpandedVmOwnershipAction.Write, integer.Value);
        return null;
    }
}
