namespace Triad.TernaryVm;

/// <summary>Logical codec and counter work, not host instructions or physical ALU cycles.</summary>
/// <param name="DescriptorEncodes">Attempted full descriptor pack calls.</param>
/// <param name="DescriptorDecodes">Attempted full descriptor unpack calls.</param>
/// <param name="DescriptorValidations">Attempted semantic block predicate evaluations.</param>
/// <param name="WordValidations">Attempted descriptor word shape checks.</param>
/// <param name="FieldExtractions">Completed field ALU extractions.</param>
/// <param name="ExtractedTrits">Sum of extracted field widths in trits.</param>
/// <param name="FieldInsertions">Completed field ALU insertions.</param>
/// <param name="InsertedTrits">Sum of inserted field widths in trits.</param>
/// <param name="LimbEncodes">Completed unsigned limb encodes.</param>
/// <param name="EncodedTrits">Sum of encoded limb widths in semantic trits.</param>
/// <param name="LimbDecodes">Completed unsigned limb decodes.</param>
/// <param name="DecodedTrits">Sum of decoded limb widths in semantic trits, excluding padding.</param>
/// <param name="ReferenceArithmetic">Completed managed count increments and nonfinal decrements.</param>
/// <param name="GenerationArithmetic">Completed checked generation increments.</param>
/// <param name="CounterArithmetic">Completed checked wide accounting additions other than generation.</param>
public sealed record PackedHeapAluWork(long DescriptorEncodes, long DescriptorDecodes, long DescriptorValidations, long WordValidations, long FieldExtractions, long ExtractedTrits, long FieldInsertions, long InsertedTrits, long LimbEncodes, long EncodedTrits, long LimbDecodes, long DecodedTrits, long ReferenceArithmetic, long GenerationArithmetic, long CounterArithmetic);
/// <summary>
/// Associates modeled ALU work with a named allocator operation.
/// </summary>
/// <param name="Name">Lowercase allocator operation name.</param>
/// <param name="Work">Logical work attributed to this operation, including work before failed requests.</param>
public sealed record PackedHeapAluOperationProfile(string Name, PackedHeapAluWork Work);
/// <summary>
/// Collects overall modeled metadata ALU work and its per-operation breakdown.
/// </summary>
/// <param name="Total">Componentwise sum of all operation rows, not an independent measurement.</param>
/// <param name="Operations">Detached per-operation work reports, including zero-call operations.</param>
public sealed record PackedHeapAluProfile(PackedHeapAluWork Total, IReadOnlyList<PackedHeapAluOperationProfile> Operations);

/// <summary>
/// Accumulates mutable counters for modeled descriptor arithmetic, validation and field
/// operations.
/// </summary>
internal sealed class PackedHeapAluCounters
{
    public long DescriptorEncodes, DescriptorDecodes, DescriptorValidations, WordValidations, FieldExtractions, ExtractedTrits, FieldInsertions, InsertedTrits, LimbEncodes, EncodedTrits, LimbDecodes, DecodedTrits, ReferenceArithmetic, GenerationArithmetic, CounterArithmetic;
    /// <summary>
    /// Capture the counters in an immutable work report.
    /// </summary>
    /// <returns>Immutable record of the current values of all logical work counters.</returns>
    public PackedHeapAluWork Snapshot() => new(DescriptorEncodes, DescriptorDecodes, DescriptorValidations, WordValidations, FieldExtractions, ExtractedTrits, FieldInsertions, InsertedTrits, LimbEncodes, EncodedTrits, LimbDecodes, DecodedTrits, ReferenceArithmetic, GenerationArithmetic, CounterArithmetic);
    /// <summary>
    /// Accumulate another counter set into this total.
    /// </summary>
    /// <param name="other">Counter values to add component by component; the source is not modified.</param>
    public void Add(PackedHeapAluCounters other)
    {
        DescriptorEncodes += other.DescriptorEncodes;
        DescriptorDecodes += other.DescriptorDecodes;
        DescriptorValidations += other.DescriptorValidations;
        WordValidations += other.WordValidations;
        FieldExtractions += other.FieldExtractions;
        ExtractedTrits += other.ExtractedTrits;
        FieldInsertions += other.FieldInsertions;
        InsertedTrits += other.InsertedTrits;
        LimbEncodes += other.LimbEncodes;
        EncodedTrits += other.EncodedTrits;
        LimbDecodes += other.LimbDecodes;
        DecodedTrits += other.DecodedTrits;
        ReferenceArithmetic += other.ReferenceArithmetic;
        GenerationArithmetic += other.GenerationArithmetic;
        CounterArithmetic += other.CounterArithmetic;
    }
}
