namespace Triad.TernaryVm;

/// <summary>Logical codec and counter work, not host instructions or physical ALU cycles.</summary>
public sealed record PackedHeapAluWork(long DescriptorEncodes, long DescriptorDecodes, long DescriptorValidations, long WordValidations, long FieldExtractions, long ExtractedTrits, long FieldInsertions, long InsertedTrits, long LimbEncodes, long EncodedTrits, long LimbDecodes, long DecodedTrits, long ReferenceArithmetic, long GenerationArithmetic, long CounterArithmetic);
/// <summary>
/// Associates modeled ALU work with a named allocator operation.
/// </summary>
public sealed record PackedHeapAluOperationProfile(string Name, PackedHeapAluWork Work);
/// <summary>
/// Collects overall modeled metadata ALU work and its per-operation breakdown.
/// </summary>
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
    public PackedHeapAluWork Snapshot() => new(DescriptorEncodes, DescriptorDecodes, DescriptorValidations, WordValidations, FieldExtractions, ExtractedTrits, FieldInsertions, InsertedTrits, LimbEncodes, EncodedTrits, LimbDecodes, DecodedTrits, ReferenceArithmetic, GenerationArithmetic, CounterArithmetic);
    /// <summary>
    /// Accumulate another counter set into this total.
    /// </summary>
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
