namespace Triad.Tir;

/// <summary>
/// Reference execution trap raised when the configured instruction/terminator count would be
/// exceeded.
/// </summary>
/// <param name="limit">Configured instruction and terminator budget that was exceeded.</param>
public sealed class ExecutionLimitExceededException(long limit)
    : Exception($"Execution limit of {limit} instructions/terminators exceeded.");

/// <summary>
/// Reference comparison trap for a negative absolute tolerance in a band comparison.
/// </summary>
public sealed class InvalidToleranceException()
    : Exception("tcmp.band requires a nonnegative tolerance.");

/// <summary>
/// Reference range comparison trap for an inverted minimum/maximum pair.
/// </summary>
public sealed class InvalidRangeException() : Exception("tcmp.range requires minimum <= maximum.");

