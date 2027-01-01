namespace Triad.TernaryVm;

/// <summary>
/// Records calls and metadata-word traffic for one named packed allocator operation.
/// </summary>
/// <param name="Name">Lowercase operation name identifying the nonnested profiling boundary.</param>
/// <param name="Calls">Attempted calls, including rejected calls.</param>
/// <param name="Reads">Logical protected metadata words read during those calls.</param>
/// <param name="Writes">Logical protected metadata words written during those calls.</param>
public sealed record PackedHeapOperationProfile(string Name, long Calls, long Reads, long Writes);

/// <summary>Detached cumulative algorithm work and exclusive public-operation traffic.</summary>
/// <param name="FirstFitIterations">Descriptors examined during first-fit searches.</param>
/// <param name="HandleLookupIterations">Descriptors examined during live handle lookup.</param>
/// <param name="LiveWordIterations">Descriptors examined for single-word access checks.</param>
/// <param name="LiveSpanIterations">Descriptors examined for live-span checks.</param>
/// <param name="DiagnosticIterations">Descriptors examined for diagnostic statistics.</param>
/// <param name="SnapshotIterations">Active descriptors decoded for logical snapshots.</param>
/// <param name="ValidationIterations">Active descriptors examined in invariant checks, excluding inactive slots.</param>
/// <param name="GenerationComparisons">Actual generation comparisons after live-address matching.</param>
/// <param name="Splits">Completed free extent splits.</param>
/// <param name="MergeLeft">Completed coalescences with a left free neighbor.</param>
/// <param name="MergeRight">Completed coalescences with a right free neighbor.</param>
/// <param name="ReferenceUpdates">Successful managed retains and nonfinal releases, excluding initial ownership and final reclamation.</param>
/// <param name="ShiftedDescriptors">Three-word descriptor movements, counting repeated shifts separately.</param>
/// <param name="Operations">Detached per-operation call and traffic rows, including operations with no calls.</param>
public sealed record PackedHeapAlgorithmProfile(long FirstFitIterations, long HandleLookupIterations,
    long LiveWordIterations, long LiveSpanIterations, long DiagnosticIterations, long SnapshotIterations,
    long ValidationIterations, long GenerationComparisons, long Splits, long MergeLeft, long MergeRight,
    long ReferenceUpdates, long ShiftedDescriptors, IReadOnlyList<PackedHeapOperationProfile> Operations);
