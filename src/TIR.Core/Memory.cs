using System.Numerics;

namespace Triad.Tir;

public sealed class MemoryTrapException(string code, string message) : Exception($"{code}: {message}")
{
    public string Code { get; } = code;
}

// Handles are runtime-only and cannot be fabricated with a numeric IR constant.
internal sealed record RuntimeValue(TirValue Scalar, RuntimeBuffer? Buffer = null)
{
    internal BigInteger Number => Scalar.Number;
    public static implicit operator RuntimeValue(TirValue value) => new(value);
}

internal sealed class RuntimeBuffer(TirType elementType, int length)
{
    internal TirType ElementType { get; } = elementType;
    internal BigInteger[] Cells { get; } = new BigInteger[length];
}

internal sealed class MemoryState(long maxCells, long maxAllocations)
{
    private long cells;
    private readonly List<RuntimeBuffer> allocations = [];

    internal RuntimeValue Allocate(TirType bufferType, BigInteger count)
    {
        if (count.Sign < 0) throw new MemoryTrapException("InvalidAllocationSize", "Allocation count must be nonnegative.");
        if (allocations.Count >= maxAllocations || count > maxCells - cells)
            throw new MemoryTrapException("MemoryLimitExceeded", "Allocation exceeds the run's cell or allocation budget.");
        if (count > Array.MaxLength)
            throw new MemoryTrapException("InvalidAllocationSize", "Allocation exceeds the host array length limit.");
        // No narrowing conversion occurs until mathematical bounds are checked.
        var buffer = new RuntimeBuffer(bufferType.ElementType!, (int)count);
        allocations.Add(buffer); // Retain every allocation until the run ends.
        cells += (long)count;
        return new(default, buffer);
    }

    private static int Index(RuntimeBuffer buffer, BigInteger index)
    {
        if (index.Sign < 0 || index >= buffer.Cells.Length)
            throw new MemoryTrapException("IndexOutOfBounds", $"Index {index} is outside buffer length {buffer.Cells.Length}.");
        return (int)index;
    }

    internal static TirValue Load(RuntimeValue value, BigInteger index)
    {
        var buffer = value.Buffer!;
        return TirValue.Create(buffer.ElementType, buffer.Cells[Index(buffer, index)]);
    }
    internal static void Store(RuntimeValue value, BigInteger index, TirValue element)
    {
        var buffer = value.Buffer!;
        buffer.Cells[Index(buffer, index)] = element.Number;
    }
    internal static TirValue Length(RuntimeValue value, TirType resultType) =>
        TirValue.Create(resultType, value.Buffer!.Cells.Length);
}
