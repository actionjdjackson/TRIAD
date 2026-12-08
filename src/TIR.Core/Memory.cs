using System.Numerics;
using Triad.Float;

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

internal sealed class RuntimeBuffer
{
    internal TirType ElementType { get; }
    internal TirValue[] Cells { get; }
    internal RuntimeBuffer(TirType elementType, int length)
    {
        ElementType=elementType;
        Cells=new TirValue[length];
        // Values and TernaryFloat payloads are immutable. Sharing the initial zero
        // is safe; a store replaces just one cell and never rounds its value.
        var zero=elementType.IsText?TirValue.FromText(elementType,elementType==TirType.Char?"\0":""):elementType.IsFloat
            ? TirValue.FromFloat(elementType,TernaryFloat.Finite(elementType.FloatFormat,0,elementType.FloatFormat.Emin))
            : TirValue.Create(elementType,0);
        Array.Fill(Cells,zero);
    }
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

    internal RuntimeValue Copy(RuntimeValue value)=>Slice(value,0,value.Buffer!.Cells.Length);
    internal RuntimeValue Slice(RuntimeValue value,BigInteger start,BigInteger count)
    {
        var source=value.Buffer!;
        if(start.Sign<0||count.Sign<0||start>source.Cells.Length||count>source.Cells.Length-start)
            throw new MemoryTrapException("IndexOutOfBounds","Array slice/pop range is outside the array.");
        var result=Allocate(TirType.Buffer(source.ElementType),count);
        Array.Copy(source.Cells,(int)start,result.Buffer!.Cells,0,(int)count);
        return result;
    }
    internal RuntimeValue Concat(RuntimeValue left,RuntimeValue right)
    {
        var a=left.Buffer!;var b=right.Buffer!;
        var result=Allocate(TirType.Buffer(a.ElementType),(BigInteger)a.Cells.Length+b.Cells.Length);
        Array.Copy(a.Cells,0,result.Buffer!.Cells,0,a.Cells.Length);
        Array.Copy(b.Cells,0,result.Buffer.Cells,a.Cells.Length,b.Cells.Length);
        return result;
    }
    internal static void Print(RuntimeValue value,TextWriter output,bool exact=false)
    {
        if(value.Buffer is not { } buffer){output.WriteLine(value.Scalar.DisplayValue(exact));return;}
        output.Write('[');
        for(int i=0;i<buffer.Cells.Length;i++){if(i!=0)output.Write(", ");var cell=buffer.Cells[i];output.Write(cell.Text is null?cell.DisplayValue(exact):TextLiterals.Quote(cell.Text,cell.Type==TirType.Char));}
        output.WriteLine(']');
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
        return buffer.Cells[Index(buffer, index)];
    }
    internal static void Store(RuntimeValue value, BigInteger index, TirValue element)
    {
        var buffer = value.Buffer!;
        buffer.Cells[Index(buffer, index)] = element;
    }
    internal static TirValue Length(RuntimeValue value, TirType resultType) =>
        TirValue.Create(resultType, value.Buffer!.Cells.Length);
}
