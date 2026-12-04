namespace Triad.Tir;

public sealed class ExecutionLimitExceededException(long limit)
    : Exception($"Execution limit of {limit} instructions/terminators exceeded.");

public sealed class InvalidToleranceException()
    : Exception("tcmp.band requires a nonnegative tolerance.");

public sealed class InvalidRangeException() : Exception("tcmp.range requires minimum <= maximum.");

