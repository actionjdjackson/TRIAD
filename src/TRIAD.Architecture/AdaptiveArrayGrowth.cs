namespace Triad.Architecture;

/// <summary>Ordered replacement capacities. Each runtime checks its own storage constraints.</summary>
public static class AdaptiveArrayGrowth
{
    private static readonly int[] GrowthFactors = [6, 4, 3];

    public static IEnumerable<(int Capacity, int Factor)> Candidates(int capacity)
    {
        // Factor is expressed in halves. Zero denotes the initial allocation.
        if (capacity == 0)
        {
            yield return (1, 0);
            yield break;
        }
        int previous = -1;
        foreach (int factor in GrowthFactors)
        {
            long scaled = ((long)capacity * factor + 1) / 2;
            int next = (int)Math.Min(scaled, ExpandedMemoryGeometry.MaximumSingleWordArrayCapacity);
            if (next <= capacity || next == previous) continue;
            previous = next;
            yield return (next, factor);
        }
    }
}
