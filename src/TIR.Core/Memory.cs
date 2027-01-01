using System.Numerics;
using Triad.Float;

namespace Triad.Tir;

/// <summary>
/// Reference memory trap with a stable code distinguishing bounds, invalid sizes and
/// exhausted budgets.
/// </summary>
/// <param name="code">Stable runtime trap code.</param>
/// <param name="message">Diagnostic details of the failed memory operation.</param>
public sealed class MemoryTrapException(string code, string message) : Exception($"{code}: {message}")
{
    /// <summary>
    /// Stable machine-readable classification of the memory trap.
    /// </summary>
    public string Code { get; } = code;
}

// Handles are runtime-only and cannot be fabricated with a numeric IR constant.
/// <summary>
/// Interpreter-only value carrier separating typed scalar data from actual managed buffer
/// references; no numeric constant can mint a buffer handle.
/// </summary>
/// <param name="Scalar">Typed scalar payload, unused for a buffer handle.</param>
/// <param name="Buffer">Optional live runtime buffer identity.</param>
internal sealed record RuntimeValue(TirValue Scalar, RuntimeBuffer? Buffer = null)
{
    /// <summary>
    /// Numeric payload of the scalar carrier, using TirValue's numeric-access checks.
    /// </summary>
    internal BigInteger Number => Scalar.Number;
    /// <summary>
    /// Wrap a typed scalar in a runtime value without creating a buffer handle.
    /// </summary>
    /// <param name="value">Typed scalar value to wrap.</param>
    /// <returns>Runtime carrier containing the scalar and no buffer handle.</returns>
    public static implicit operator RuntimeValue(TirValue value) => new(value);
}

/// <summary>
/// Host-side mutable homogeneous buffer with logical length, allocated capacity and fixed
/// policy. An alias refers to the same object even if backing storage is replaced.
/// </summary>
internal sealed class RuntimeBuffer
{
    /// <summary>
    /// Static homogeneous element type carried by every live cell.
    /// </summary>
    internal TirType ElementType { get; }
    /// <summary>
    /// Current backing array including live and spare capacity slots; replacement retains the
    /// buffer identity.
    /// </summary>
    internal TirValue[] Cells { get; private set; }
    /// <summary>
    /// Number of live elements, distinct from the backing array length.
    /// </summary>
    internal int Length { get; private set; }
    /// <summary>
    /// Whether the backing storage is prohibited from growing.
    /// </summary>
    internal bool FixedCapacity { get; }
    /// <summary>
    /// Whether the logical length must remain fixed under the validated memory contract.
    /// </summary>
    internal bool FixedLength { get; init; }
    /// <summary>
    /// Canonical default element used for fresh and cleared inactive slots.
    /// </summary>
    internal TirValue ZeroValue { get; }
    /// <summary>
    /// Allocate host cells and initialize every slot to the canonical element default,
    /// including complex zero and empty text; the caller has already checked capacity and
    /// budgets.
    /// </summary>
    /// <param name="elementType">Admitted homogeneous element type.</param>
    /// <param name="length">Initial number of live elements, already checked against capacity.</param>
    /// <param name="capacity">Allocated number of host cells.</param>
    /// <param name="fixedCapacity">Whether future capacity growth is prohibited.</param>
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

    /// <summary>
    /// Construct the canonical zero complex pair in the element's component format.
    /// </summary>
    /// <param name="type">Admitted complex array element type.</param>
    /// <returns>Typed complex pair with both components set to canonical zero.</returns>
    private static TirValue ComplexZero(TirType type)
    {
        var format = type.Component.FloatFormat;
        var zero = TernaryFloat.Finite(format, 0, format.Emin);
        return TirValue.FromComplex(type, new TernaryComplex(zero, zero));
    }

    /// <summary>
    /// Replace backing storage with a larger default-initialized array and copy the live
    /// prefix, preserving the RuntimeBuffer identity.
    /// </summary>
    /// <param name="capacity">New capacity in host elements, checked by the memory manager before replacement.</param>
    internal void Grow(int capacity)
    {
        var replacement = new RuntimeBuffer(ElementType, Length, capacity, FixedCapacity);
        Array.Copy(Cells, replacement.Cells, Length);
        Cells = replacement.Cells;
    }

    /// <summary>
    /// Append one value to unused capacity; reject a full buffer before writing or
    /// incrementing length.
    /// </summary>
    /// <param name="value">Already validated element to write into spare capacity.</param>
    /// <exception cref="MemoryTrapException">No spare capacity remains.</exception>
    internal void PushInPlace(TirValue value)
    {
        if (Length == Cells.Length)
            throw new MemoryTrapException("IndexOutOfBounds", "No spare capacity for in-place push.");
        Cells[Length] = value;
        Length++;
    }

    /// <summary>
    /// Copy the incoming pre-mutation prefix into spare capacity, including self-append, then
    /// increase logical length once.
    /// </summary>
    /// <param name="incoming">Incoming homogeneous buffer, possibly the same object; its initial length is captured before copying.</param>
    /// <exception cref="MemoryTrapException">Incoming elements do not fit in spare capacity.</exception>
    internal void PushMany(RuntimeBuffer incoming)
    {
        int count = incoming.Length; // self-append captures pre-mutation length
        if (count > Cells.Length - Length)
            throw new MemoryTrapException("IndexOutOfBounds", "No spare capacity for bulk push.");
        Array.Copy(incoming.Cells, 0, Cells, Length, count);
        Length += count;
    }

    /// <summary>
    /// Move the suffix matching the target length into a preallocated result buffer, clear
    /// vacated slots and shorten the source.
    /// </summary>
    /// <param name="target">Preallocated result buffer whose length specifies the suffix to remove; caller already checked the range and policy.</param>
    internal void MoveSuffix(RuntimeBuffer target)
    {
        int count = target.Length;
        int start = Length - count;
        Array.Copy(Cells, start, target.Cells, 0, count);
        Array.Fill(Cells, ZeroValue, start, count);
        Length = start;
    }

    /// <summary>
    /// Remove the last live element, rejecting fixed-length or empty buffers before mutation
    /// and clearing inactive reference-bearing slots.
    /// </summary>
    /// <returns>Last live element before shortening the receiver.</returns>
    /// <exception cref="MemoryTrapException">Receiver has fixed length or is empty.</exception>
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

/// <summary>
/// Reference interpreter's per-run memory manager. Retains allocations until completion and
/// accounts for host logical cells, not physical guest word usage or VM metadata.
/// </summary>
/// <param name="maxCells">Maximum retained host logical cells, including any temporary replacement staging.</param>
/// <param name="maxAllocations">Maximum number of buffer allocations permitted per run.</param>
internal sealed class MemoryState(long maxCells, long maxAllocations)
{
    private long cells;
    private readonly List<RuntimeBuffer> allocations = [];

    /// <summary>
    /// Allocate a growable buffer whose initial length and capacity are the same.
    /// </summary>
    /// <param name="bufferType">Homogeneous buffer result type.</param>
    /// <param name="count">Initial mathematical element count and capacity.</param>
    /// <returns>Runtime value referencing the newly allocated default-filled buffer.</returns>
    internal RuntimeValue Allocate(TirType bufferType, BigInteger count) =>
        Allocate(bufferType, count, count, false);

    /// <summary>
    /// Check mathematical length/capacity and per-run resource bounds before host narrowing.
    /// Allocate default-filled storage, with fixed-length arrays exposing the entire
    /// capacity, and account for the allocation.
    /// </summary>
    /// <param name="bufferType">Homogeneous buffer result type.</param>
    /// <param name="length">Initial mathematical initializer length.</param>
    /// <param name="count">Requested capacity in elements.</param>
    /// <param name="fixedCapacity">Whether capacity growth is prohibited.</param>
    /// <param name="fixedLength">Whether the exposed logical length equals capacity and must remain fixed.</param>
    /// <returns>Runtime handle to the new zero/default-initialized buffer.</returns>
    /// <exception cref="MemoryTrapException">Length/capacity, host array limit or run budget checks fail.</exception>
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

    /// <summary>
    /// Check whether a replacement capacity fits the remaining cell budget and host array
    /// limit while the current storage still exists.
    /// </summary>
    /// <param name="capacity">Candidate replacement capacity in host logical cells.</param>
    /// <returns>True if capacity is no greater than both remaining cell budget and host array limit; callers supply nonnegative sizes.</returns>
    internal bool CanStageReplacement(BigInteger capacity) =>
        capacity <= maxCells - cells && capacity <= Array.MaxLength;

    /// <summary>
    /// Ensure at least the requested total capacity on the same buffer object, rejecting
    /// negative sizes, fixed-capacity growth and insufficient staging budget before replacing
    /// backing storage.
    /// </summary>
    /// <param name="value">Runtime value containing the buffer to grow.</param>
    /// <param name="minimum">Minimum requested total capacity in elements.</param>
    /// <exception cref="MemoryTrapException">Negative minimum, disallowed growth or insufficient staging capacity.</exception>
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

    /// <summary>
    /// Append one element using spare capacity or the ordered adaptive growth candidates.
    /// Clamp and deduplicate candidates and reserve only when the staging budget permits.
    /// </summary>
    /// <param name="receiver">Runtime value containing the append destination buffer.</param>
    /// <param name="element">Validated element to append.</param>
    /// <exception cref="MemoryTrapException">No admissible growth candidate or spare capacity is available.</exception>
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
    /// <summary>
    /// Return the experimental growth ceiling derived from protected VM array geometry for the
    /// admitted element layout.
    /// </summary>
    /// <param name="element">Array element type, distinguishing complex pairs and managed string parents.</param>
    /// <returns>Maximum logical element capacity used to clamp growth, not a physical host memory limit.</returns>
    internal static int MaximumGrowthCapacity(TirType element) =>
        element.IsComplex ? (Triad.Architecture.ExpandedMemoryGeometry.LogicalWords - 6) / 2
            : Triad.Architecture.ExpandedMemoryGeometry.MaximumSingleWordArrayCapacity - (element == TirType.String ? 1 : 0);

    /// <summary>
    /// Append a bulk array using the default protected-growth maximum for its element format.
    /// </summary>
    /// <param name="receiver">Runtime value containing the append destination.</param>
    /// <param name="source">Runtime value containing the incoming buffer, possibly the same object.</param>
    /// <param name="policy">Validated growth policy selector, including spare-only or adaptive mode.</param>
    internal void PushMany(RuntimeValue receiver, RuntimeValue source, int policy) =>
        PushMany(receiver, source, policy, MaximumGrowthCapacity(receiver.Buffer!.ElementType));

    /// <summary>
    /// Append the incoming array atomically with respect to checked growth: validate total
    /// size and fixed/spare policy, select an admissible capacity and then copy the original
    /// incoming prefix.
    /// </summary>
    /// <param name="receiver">Runtime value containing the append destination.</param>
    /// <param name="source">Runtime value containing matching incoming elements.</param>
    /// <param name="policy">Validated growth policy selector (zero for spare only, minus one for adaptive, one for three-halves, two/three for fixed factors).</param>
    /// <param name="maximum">Maximum allowed logical element count for this operation.</param>
    /// <exception cref="MemoryTrapException">The combined size, capacity policy or replacement staging budget rejects the append.</exception>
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

    /// <summary>
    /// Validate a bulk pop count and fixed-length policy, allocate the result first, then
    /// move the checked suffix out of the receiver.
    /// </summary>
    /// <param name="value">Runtime value referencing the buffer to shorten.</param>
    /// <param name="count">Mathematical count of trailing elements to remove.</param>
    /// <returns>Fresh buffer with the removed elements in original order.</returns>
    /// <exception cref="MemoryTrapException">The count/length policy is invalid or the result allocation exceeds resource limits.</exception>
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

    /// <summary>
    /// Deep-copy a string array while retaining its length/capacity/policy and cloning each
    /// distinct nonempty child by reference identity; repeated source edges remain repeated
    /// in the copy.
    /// </summary>
    /// <param name="value">Runtime value referencing an admitted string array.</param>
    /// <returns>New buffer retaining capacity metadata and repeated child reference topology.</returns>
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

    /// <summary>
    /// Copy a buffer's live prefix into a fresh allocation while preserving its capacity and
    /// fixed policy; contained string values are immutable leaves.
    /// </summary>
    /// <param name="value">Runtime value referencing the source buffer.</param>
    /// <returns>Fresh shallow buffer with the same capacity, policy and live elements.</returns>
    internal RuntimeValue Copy(RuntimeValue value)
    {
        var source = value.Buffer!;
        var result = Allocate(TirType.Buffer(source.ElementType), source.Length, source.Cells.Length, source.FixedCapacity, source.FixedLength);
        Array.Copy(source.Cells, result.Buffer!.Cells, source.Length);
        return result;
    }
    /// <summary>
    /// Validate a slice using mathematical bounds before narrowing, allocate exactly the
    /// requested length and copy the live range.
    /// </summary>
    /// <param name="value">Runtime value referencing the source buffer.</param>
    /// <param name="start">Mathematical zero-based start element index.</param>
    /// <param name="count">Number of live elements to copy.</param>
    /// <returns>Fresh exactly sized buffer containing the selected range.</returns>
    /// <exception cref="MemoryTrapException">The range is invalid or the result allocation cannot be admitted.</exception>
    internal RuntimeValue Slice(RuntimeValue value,BigInteger start,BigInteger count)
    {
        var source=value.Buffer!;
        if(start.Sign<0||count.Sign<0||start>source.Length||count>source.Length-start)
            throw new MemoryTrapException("IndexOutOfBounds","Array slice/pop range is outside the array.");
        var result=Allocate(TirType.Buffer(source.ElementType),count);
        Array.Copy(source.Cells,(int)start,result.Buffer!.Cells,0,(int)count);
        return result;
    }
    /// <summary>
    /// Allocate the checked combined length and copy both live prefixes in order without
    /// mutating either input.
    /// </summary>
    /// <param name="left">Runtime value referencing the first buffer.</param>
    /// <param name="right">Runtime value referencing a matching second buffer.</param>
    /// <returns>Fresh buffer with the combined live elements in order.</returns>
    internal RuntimeValue Concat(RuntimeValue left,RuntimeValue right)
    {
        var a=left.Buffer!;var b=right.Buffer!;
        var result=Allocate(TirType.Buffer(a.ElementType),(BigInteger)a.Length+b.Length);
        Array.Copy(a.Cells,0,result.Buffer!.Cells,0,a.Length);
        Array.Copy(b.Cells,0,result.Buffer.Cells,a.Length,b.Length);
        return result;
    }
    /// <summary>
    /// Write a scalar or bracketed buffer to the supplied text stream, quoting text elements
    /// and formatting numeric values with the selected display policy.
    /// </summary>
    /// <param name="value">Runtime scalar or buffer handle to format.</param>
    /// <param name="output">Text destination receiving the rendered value followed by a newline.</param>
    /// <param name="exact">Whether numeric formatting requests exact finite float rationals.</param>
    internal static void Print(RuntimeValue value,TextWriter output,bool exact=false)
    {
        if(value.Buffer is not { } buffer){output.WriteLine(value.Scalar.DisplayValue(exact));return;}
        output.Write('[');
        for(int i=0;i<buffer.Length;i++){if(i!=0)output.Write(", ");var cell=buffer.Cells[i];output.Write(cell.Text is null?cell.DisplayValue(exact):TextLiterals.Quote(cell.Text,cell.Type==TirType.Char));}
        output.WriteLine(']');
    }

    /// <summary>
    /// Check a mathematical index against the logical length before converting to a host
    /// array index.
    /// </summary>
    /// <param name="buffer">Buffer whose current logical length bounds access.</param>
    /// <param name="index">Mathematical zero-based element index.</param>
    /// <returns>Checked host array index.</returns>
    /// <exception cref="MemoryTrapException">The index lies outside the live element range.</exception>
    private static int Index(RuntimeBuffer buffer, BigInteger index)
    {
        if (index.Sign < 0 || index >= buffer.Length)
            throw new MemoryTrapException("IndexOutOfBounds", $"Index {index} is outside buffer length {buffer.Length}.");
        return (int)index;
    }

    /// <summary>
    /// Load one live cell through the shared bounds check.
    /// </summary>
    /// <param name="value">Runtime value referencing the source buffer.</param>
    /// <param name="index">Mathematical zero-based element index.</param>
    /// <returns>Typed element at the checked live index.</returns>
    internal static TirValue Load(RuntimeValue value, BigInteger index)
    {
        var buffer = value.Buffer!;
        return buffer.Cells[Index(buffer, index)];
    }
    /// <summary>
    /// Store the validated typed element through the shared logical bounds check.
    /// </summary>
    /// <param name="value">Runtime value referencing the destination buffer.</param>
    /// <param name="index">Mathematical zero-based element index.</param>
    /// <param name="element">Already validated replacement element.</param>
    internal static void Store(RuntimeValue value, BigInteger index, TirValue element)
    {
        var buffer = value.Buffer!;
        buffer.Cells[Index(buffer, index)] = element;
    }
    /// <summary>
    /// Return the buffer's logical length in a checked destination integer type.
    /// </summary>
    /// <param name="value">Runtime value referencing a buffer.</param>
    /// <param name="resultType">Checked integer destination type.</param>
    /// <returns>Typed integer containing the current logical length.</returns>
    /// <exception cref="OverflowException">The length does not fit the destination type.</exception>
    internal static TirValue Length(RuntimeValue value, TirType resultType) =>
        TirValue.Create(resultType, value.Buffer!.Length);
}
