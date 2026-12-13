namespace Triad.TernaryVm;

/// <summary>Logical codec and counter work, not host instructions or physical ALU cycles.</summary>
public sealed record PackedHeapAluWork(long DescriptorEncodes, long DescriptorDecodes, long DescriptorValidations, long WordValidations, long FieldExtractions, long ExtractedTrits, long FieldInsertions, long InsertedTrits, long LimbEncodes, long EncodedTrits, long LimbDecodes, long DecodedTrits, long ReferenceArithmetic, long GenerationArithmetic, long CounterArithmetic);
public sealed record PackedHeapAluOperationProfile(string Name, PackedHeapAluWork Work);
public sealed record PackedHeapAluProfile(PackedHeapAluWork Total, IReadOnlyList<PackedHeapAluOperationProfile> Operations);

internal sealed class PackedHeapAluCounters
{
    public long DescriptorEncodes, DescriptorDecodes, DescriptorValidations, WordValidations, FieldExtractions, ExtractedTrits, FieldInsertions, InsertedTrits, LimbEncodes, EncodedTrits, LimbDecodes, DecodedTrits, ReferenceArithmetic, GenerationArithmetic, CounterArithmetic;
    public PackedHeapAluWork Snapshot() => new(DescriptorEncodes, DescriptorDecodes, DescriptorValidations, WordValidations, FieldExtractions, ExtractedTrits, FieldInsertions, InsertedTrits, LimbEncodes, EncodedTrits, LimbDecodes, DecodedTrits, ReferenceArithmetic, GenerationArithmetic, CounterArithmetic);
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
