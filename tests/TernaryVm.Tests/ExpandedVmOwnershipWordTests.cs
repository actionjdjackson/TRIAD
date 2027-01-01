using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm ownership word behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmOwnershipWordTests
{
    /// <summary>Verifies decode behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="word">The word the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        // Independent arithmetic oracle. Do not use the VM converter to
    // decode the candidate arithmetic output.
    private static long Decode(TritNumber word)
    {
        Assert.AreEqual(27, word.Width);
        long power = 1, sum = 0;
        for (int i = 0; i < word.Width; i++)
        {
            sum += power * word.GetDigit(i);
            power *= 3;
        }
        return sum;
    }

    private static readonly long Maximum = CountMaximum();
    /// <summary>Verifies count maximum behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long CountMaximum()
    {
        long power = 1;
        for (int i = 0; i < 27; i++) power *= 3;
        return (power - 1) / 2;
    }
    /// <summary>Verifies word behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static TritNumber Word(long count) => TernaryVmInteger.FromInt64(count);
    /// <summary>Verifies check behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
    /// <param name="delta">The delta the scenario value supplied by this test or contract helper.</param>
    
    private static void Check(long count, long delta)
    {
        var word = Word(count);
        string before = word.ToString();
        var trap = ExpandedVmOwnershipWord.Plan(word, delta, out var plan);
        Assert.AreEqual(before, word.ToString(), "Planning mutated the input.");
        Assert.IsTrue(ExpandedVmOwnershipWord.IsLiveCount(word));
        if (count == Maximum && delta == 1)
        {
            Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, trap);
            Assert.AreEqual(default(ExpandedVmOwnershipPlan), plan);
            return;
        }

        Assert.IsNull(trap);
        if (delta == 0)
        {
            Assert.AreEqual(default(ExpandedVmOwnershipPlan), plan);
            return;
        }

        if (count == 1 && delta == -1)
        {
            Assert.AreEqual(ExpandedVmOwnershipAction.Reclaim, plan.Action);
            Assert.IsNull(plan.Word);
            return;
        }

        Assert.AreEqual(ExpandedVmOwnershipAction.Write, plan.Action);
        Assert.IsNotNull(plan.Word);
        Assert.AreEqual(count + delta, Decode(plan.Word!));
        Assert.IsTrue(ExpandedVmOwnershipWord.IsLiveCount(plan.Word));
    }
    /// <summary>Verifies initial word and full width range behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InitialWordAndFullWidthRange()
    {
        Assert.AreEqual(ExpandedVmOwnershipWord.MaximumCount, Maximum);
        Assert.AreEqual(1L, Decode(ExpandedVmOwnershipWord.Initial));
        Assert.AreEqual(new string('+', 27), Word(Maximum).ToString());
        foreach (long count in new[] { 1L, 2L, 3L, Maximum - 1, Maximum })
        foreach (long delta in new[] { -1L, 0L, 1L })
            Check(count, delta);
    }
    /// <summary>Verifies balanced carry and borrow boundaries behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void BalancedCarryAndBorrowBoundaries()
    {
        // Every width of a trailing +/− carry chain, including the
        // 27-trit positive limit. Probe both neighbors when representable.
        long power = 1;
        for (int digits = 1; digits <= 27; digits++)
        {
            power *= 3;
            long boundary = (power - 1) / 2;
            for (long count = Math.Max(1, boundary - 1); count <= Math.Min(Maximum, boundary + 2); count++)
            foreach (long delta in new[] { -1L, 0L, 1L })
                Check(count, delta);
        }
    }
    /// <summary>Verifies deterministic differential transitions behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DeterministicDifferentialTransitions()
    {
        var random = new Random(4501);
        for (int i = 0; i < 5000; i++)
        {
            long count = random.NextInt64(1, Maximum + 1);
            foreach (long delta in new[] { -1L, 0L, 1L })
                Check(count, delta);
        }
    }
    /// <summary>Verifies malformed counts and full signed operations fail without plan behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MalformedCountsAndFullSignedOperationsFailWithoutPlan()
    {
        TritNumber?[] invalid = [null, Word(0), Word(-1), Word(-Maximum),
            TritNumber.Parse("+"), TritNumber.Parse(new string('+', 28))];
        foreach (var count in invalid)
        foreach (long delta in new[] { -1L, 0L, 1L })
        {
            Assert.IsFalse(ExpandedVmOwnershipWord.IsLiveCount(count));
            Assert.AreEqual(TernaryVmTrap.InvalidEncoding,
                ExpandedVmOwnershipWord.Plan(count, delta, out var plan));
            Assert.AreEqual(default(ExpandedVmOwnershipPlan), plan);
        }

        foreach (long delta in new[] { long.MinValue, -Maximum, -4L, -2L, 2L, 4L, Maximum, long.MaxValue })
        {
            // Invalid operation takes precedence over a malformed count.
            Assert.AreEqual(TernaryVmTrap.InvalidSystemCall,
                ExpandedVmOwnershipWord.Plan(null, delta, out var bad));
            Assert.AreEqual(default(ExpandedVmOwnershipPlan), bad);
            Assert.AreEqual(TernaryVmTrap.InvalidSystemCall,
                ExpandedVmOwnershipWord.Plan(ExpandedVmOwnershipWord.Initial, delta, out var live));
            Assert.AreEqual(default(ExpandedVmOwnershipPlan), live);
        }
    }
    /// <summary>Verifies shared owner trace does not reclaim until final release behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SharedOwnerTraceDoesNotReclaimUntilFinalRelease()
    {
        var word = ExpandedVmOwnershipWord.Initial;
        // Owner, two shared obligations, one transfer/borrow (no adjustment),
        // then each owner releases. Only the last transition asks to reclaim.
        foreach (long delta in new[] { 1L, 1L, 0L, -1L, -1L })
        {
            Assert.IsNull(ExpandedVmOwnershipWord.Plan(word, delta, out var plan));
            if (delta == 0)
            {
                Assert.AreEqual(ExpandedVmOwnershipAction.None, plan.Action);
                continue;
            }
            Assert.AreEqual(ExpandedVmOwnershipAction.Write, plan.Action);
            Assert.IsNotNull(plan.Word);
            word = plan.Word!;
        }
        Assert.AreEqual(1L, Decode(word));
        Assert.IsNull(ExpandedVmOwnershipWord.Plan(word, -1, out var final));
        Assert.AreEqual(ExpandedVmOwnershipAction.Reclaim, final.Action);
        Assert.IsNull(final.Word);
        // The primitive has no actual memory identity; replay prevention
        // belongs to the generation-validated heap commit, not this plan.
        Assert.AreEqual(1L, Decode(word));
    }
}
