namespace Triad.TernaryVm;

/// <summary>
/// Records calls and metadata-word traffic for one named packed allocator operation.
/// </summary>
public sealed record PackedHeapOperationProfile(string Name, long Calls, long Reads, long Writes);

/// <summary>Detached cumulative algorithm work and exclusive public-operation traffic.</summary>
public sealed record PackedHeapAlgorithmProfile(long FirstFitIterations, long HandleLookupIterations,
    long LiveWordIterations, long LiveSpanIterations, long DiagnosticIterations, long SnapshotIterations,
    long ValidationIterations, long GenerationComparisons, long Splits, long MergeLeft, long MergeRight,
    long ReferenceUpdates, long ShiftedDescriptors, IReadOnlyList<PackedHeapOperationProfile> Operations);
