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
    internal TirValue[] Cells { get; private set; }
    internal int Length { get; private set; }
    internal bool FixedCapacity { get; }
    internal bool FixedLength { get; init; }
    internal TirValue ZeroValue { get; }
    internal RuntimeBuffer(TirType elementType, int length, int capacity, bool fixedCapacity)
    {
        ElementType=elementType;
        Length = length;
        FixedCapacity = fixedCapacity;
        Cells = new TirValue[capacity];
        ZeroValue=elementType.IsComplex
            ? ComplexZero(elementType)
            : elementType.IsText?TirValue.FromText(elementType,elementType==TirType.Char?"\0":""):elementType.IsFloat
            ? TirValue.FromFloat(elementType,TernaryFloat.Finite(elementType.FloatFormat,0,elementType.FloatFormat.Emin))
            : TirValue.Create(elementType,0);
        Array.Fill(Cells,ZeroValue);
    }

    private static TirValue ComplexZero(TirType type)
    {
        var format = type.Component.FloatFormat;
        var zero = TernaryFloat.Finite(format, 0, format.Emin);
        return TirValue.FromComplex(type, new TernaryComplex(zero, zero));
    }

    internal void Grow(int capacity)
    {
        var replacement = new RuntimeBuffer(ElementType, Length, capacity, FixedCapacity);
        Array.Copy(Cells, replacement.Cells, Length);
        Cells = replacement.Cells;
    }

    internal void PushInPlace(TirValue value)
    {
        if (Length == Cells.Length)
            throw new MemoryTrapException("IndexOutOfBounds", "No spare capacity for in-place push.");
        Cells[Length] = value;
        Length++;
    }

    internal void PushMany(RuntimeBuffer incoming)
    {
        int count = incoming.Length; // self-append captures pre-mutation length
        if (count > Cells.Length - Length)
            throw new MemoryTrapException("IndexOutOfBounds", "No spare capacity for bulk push.");
        Array.Copy(incoming.Cells, 0, Cells, Length, count);
        Length += count;
    }

    internal void MoveSuffix(RuntimeBuffer target)
    {
        int count = target.Length;
        int start = Length - count;
        Array.Copy(Cells, start, target.Cells, 0, count);
        Array.Fill(Cells, ZeroValue, start, count);
        Length = start;
    }

    internal TirValue Pop()
    {
        if (FixedLength) throw new MemoryTrapException("IndexOutOfBounds", "Cannot shorten a fixed-length array.");
        if (Length == 0)
            throw new MemoryTrapException("IndexOutOfBounds", "Cannot pop an empty buffer.");
        var result = Cells[Length - 1];
        Length--;
        // Drop references in inactive string or complex slots. Existing
        // one-word scalar buffer behavior is unchanged.
        if (ElementType == TirType.String || ElementType.IsComplex)
            Cells[Length] = ZeroValue;
        return result;
    }
}

internal sealed class MemoryState(long maxCells, long maxAllocations)
{
    private long cells;
    private readonly List<RuntimeBuffer> allocations = [];

    internal RuntimeValue Allocate(TirType bufferType, BigInteger count) =>
        Allocate(bufferType, count, count, false);

    internal RuntimeValue Allocate(TirType bufferType, BigInteger length, BigInteger count, bool fixedCapacity, bool fixedLength = false)
    {
        if (length.Sign < 0 || length > count)
            throw new MemoryTrapException("InvalidAllocationSize", "Expected 0 <= length <= capacity.");
        if (allocations.Count >= maxAllocations || count > maxCells - cells)
            throw new MemoryTrapException("MemoryLimitExceeded", "Allocation exceeds the run's cell or allocation budget.");
        if (count > Array.MaxLength)
            throw new MemoryTrapException("InvalidAllocationSize", "Allocation exceeds the host array length limit.");
        // No narrowing conversion occurs until mathematical bounds are checked.
        var buffer = new RuntimeBuffer(bufferType.ElementType!, (int)(fixedLength ? count : length), (int)count, fixedCapacity) { FixedLength = fixedLength };
        allocations.Add(buffer); // Retain every allocation until the run ends.
        cells += (long)count;
        return new(default, buffer);
    }

    internal bool CanStageReplacement(BigInteger capacity) =>
        capacity <= maxCells - cells && capacity <= Array.MaxLength;

    internal void Reserve(RuntimeValue value, BigInteger minimum)
    {
        var buffer = value.Buffer!;
        if (minimum.Sign < 0)
            throw new MemoryTrapException("InvalidAllocationSize", "Negative reserve minimum.");
        int oldCapacity = buffer.Cells.Length;
        if (minimum <= oldCapacity) return;
        if (buffer.FixedCapacity)
            throw new MemoryTrapException("IndexOutOfBounds", "Cannot grow a fixed buffer.");
        if (!CanStageReplacement(minimum))
            throw new MemoryTrapException("MemoryLimitExceeded", "Reserve exceeds replacement storage budget.");
        buffer.Grow((int)minimum);
        cells += (long)minimum - oldCapacity;
    }

    internal void PushAdaptive(RuntimeValue receiver, TirValue element)
    {
        var buffer = receiver.Buffer!;
        if (buffer.Length < buffer.Cells.Length || buffer.FixedCapacity)
        {
            buffer.PushInPlace(element);
            return;
        }

        int maximum = MaximumGrowthCapacity(buffer.ElementType);
        int previous = -1;
        foreach (var candidate in Triad.Architecture.AdaptiveArrayGrowth.Candidates(buffer.Cells.Length))
        {
            int capacity = Math.Min(candidate.Capacity, maximum);
            if (capacity <= buffer.Cells.Length || capacity == previous) continue;
            previous = capacity;
            if (!CanStageReplacement(capacity)) continue;
            Reserve(receiver, capacity);
            buffer.PushInPlace(element);
            return;
        }
        throw new MemoryTrapException("MemoryLimitExceeded", "No adaptive replacement fits.");
    }

    // Host budgets count logical cells, not physical guest words. Growth
    // candidate clamping still uses the corresponding protected geometry.
    internal static int MaximumGrowthCapacity(TirType element) =>
        element.IsComplex ? (Triad.Architecture.ExpandedMemoryGeometry.LogicalWords - 6) / 2
            : Triad.Architecture.ExpandedMemoryGeometry.MaximumSingleWordArrayCapacity - (element == TirType.String ? 1 : 0);

    internal void PushMany(RuntimeValue receiver, RuntimeValue source, int policy) =>
        PushMany(receiver, source, policy, MaximumGrowthCapacity(receiver.Buffer!.ElementType));

    internal void PushMany(RuntimeValue receiver, RuntimeValue source, int policy, int maximum)
    {
        var destination = receiver.Buffer!;
        var incoming = source.Buffer!;
        if (incoming.Length == 0) return;
        long required = (long)destination.Length + incoming.Length;
        int oldCapacity = destination.Cells.Length;
        if (required > oldCapacity && (destination.FixedCapacity || policy == 0))
            throw new MemoryTrapException("IndexOutOfBounds", "Bulk push exceeds fixed or spare capacity.");
        if (required > maximum)
            throw new MemoryTrapException("MemoryLimitExceeded", "Managed bulk length exceeds target geometry.");
        if (required > oldCapacity)
        {
            // Independently express the approved policy; the interpreter
            // stages against host-cell budgets, not guest extents or frames.
            int previous = -1;
            bool grown = false;
            foreach (int factor in policy == -1 ? new[] { 3, 2, 1 } : new[] { policy })
            {
                long geometric = factor == 1 ? (3L * oldCapacity + 1) / 2 : (long)factor * oldCapacity;
                int candidate = (int)Math.Min(maximum, Math.Max(required, geometric));
                if (candidate == previous) continue;
                previous = candidate;
                if (!CanStageReplacement(candidate)) continue;
                Reserve(receiver, candidate);
                grown = true;
                break;
            }
            if (!grown) throw new MemoryTrapException("MemoryLimitExceeded", "No bulk replacement fits.");
        }
        destination.PushMany(incoming);
    }

    internal RuntimeValue PopMany(RuntimeValue value, BigInteger count)
    {
        var source = value.Buffer!;
        if (source.FixedLength && !count.IsZero)
            throw new MemoryTrapException("IndexOutOfBounds", "Cannot shorten a fixed-length array.");
        if (count.Sign < 0 || count > source.Length)
            throw new MemoryTrapException("IndexOutOfBounds", "Bulk pop count exceeds source length.");
        var target = Allocate(TirType.Buffer(source.ElementType), count);
        source.MoveSuffix(target.Buffer!);
        return target;
    }

    internal RuntimeValue DeepCopy(RuntimeValue value)
    {
        var source = value.Buffer!;
        var result = Allocate(TirType.Buffer(TirType.String), source.Length, source.Cells.Length, source.FixedCapacity, source.FixedLength);
        // Preserve repeated edges without merging equal but independently allocated strings.
        var clones = new Dictionary<string, TirValue>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < source.Length; i++)
        {
            string text = source.Cells[i].Text!;
            if (text.Length == 0) continue; // Already initialized to canonical empty.
            if (!clones.TryGetValue(text, out var clone))
            {
                clone = TextOperations.Copy(source.Cells[i]);
                clones.Add(text, clone);
            }
            result.Buffer!.Cells[i] = clone;
        }
        return result;
    }

    internal RuntimeValue Copy(RuntimeValue value)
    {
        var source = value.Buffer!;
        var result = Allocate(TirType.Buffer(source.ElementType), source.Length, source.Cells.Length, source.FixedCapacity, source.FixedLength);
        Array.Copy(source.Cells, result.Buffer!.Cells, source.Length);
        return result;
    }
    internal RuntimeValue Slice(RuntimeValue value,BigInteger start,BigInteger count)
    {
        var source=value.Buffer!;
        if(start.Sign<0||count.Sign<0||start>source.Length||count>source.Length-start)
            throw new MemoryTrapException("IndexOutOfBounds","Array slice/pop range is outside the array.");
        var result=Allocate(TirType.Buffer(source.ElementType),count);
        Array.Copy(source.Cells,(int)start,result.Buffer!.Cells,0,(int)count);
        return result;
    }
    internal RuntimeValue Concat(RuntimeValue left,RuntimeValue right)
    {
        var a=left.Buffer!;var b=right.Buffer!;
        var result=Allocate(TirType.Buffer(a.ElementType),(BigInteger)a.Length+b.Length);
        Array.Copy(a.Cells,0,result.Buffer!.Cells,0,a.Length);
        Array.Copy(b.Cells,0,result.Buffer.Cells,a.Length,b.Length);
        return result;
    }
    internal static void Print(RuntimeValue value,TextWriter output,bool exact=false)
    {
        if(value.Buffer is not { } buffer){output.WriteLine(value.Scalar.DisplayValue(exact));return;}
        output.Write('[');
        for(int i=0;i<buffer.Length;i++){if(i!=0)output.Write(", ");var cell=buffer.Cells[i];output.Write(cell.Text is null?cell.DisplayValue(exact):TextLiterals.Quote(cell.Text,cell.Type==TirType.Char));}
        output.WriteLine(']');
    }

    private static int Index(RuntimeBuffer buffer, BigInteger index)
    {
        if (index.Sign < 0 || index >= buffer.Length)
            throw new MemoryTrapException("IndexOutOfBounds", $"Index {index} is outside buffer length {buffer.Length}.");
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
        TirValue.Create(resultType, value.Buffer!.Length);
}
