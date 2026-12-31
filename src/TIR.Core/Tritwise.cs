using System.Numerics;
namespace Triad.Tir;

/// <summary>
/// Trap for invalid mathematical trit shift counts or digit indices, categorized by a stable
/// code.
/// </summary>
public sealed class DigitTrapException(string code, string message) : Exception($"{code}: {message}")
{
    public string Code { get; } = code;
}

/// <summary>
/// Reference fixed-width digit operations over balanced ternary, represented by exact
/// BigInteger values rather than binary bitwise operators.
/// </summary>
internal static class Tritwise
{
    /// <summary>
    /// Extract corresponding low-to-high digits, apply the selected no-carry truth table and
    /// reconstruct the fixed-width result.
    /// </summary>
    internal static TirValue Apply(TritwiseKind operation, TirType type, BigInteger left, BigInteger right)
    {
        BigInteger result = 0, place = 1;
        for (int i = 0; i < type.Width; i++)
        {
            int a = Digit(ref left), b = Digit(ref right);
            int value = operation switch
            {
                TritwiseKind.Min => Math.Min(a,b),
                TritwiseKind.Max => Math.Max(a,b),
                TritwiseKind.Xor => -a*b,
                TritwiseKind.Consensus => a == b ? a : 0,
                TritwiseKind.Sum => a+b == 2 ? -1 : a+b == -2 ? 1 : a+b,
                TritwiseKind.Multiply => a*b,
                TritwiseKind.Implication => Math.Max(-a,b),
                _ => throw new InvalidOperationException("Unknown validated tritwise operation.")
            };
            result += value * place;
            place *= 3;
        }
        return TirValue.Create(type, result);
    }
    /// <summary>
    /// Reject negative shift counts, check left-shift representability, zero-fill right
    /// shifts and reduce rotations modulo width before narrowing the host index.
    /// </summary>
    internal static TirValue Shift(TritShiftKind operation, TirType type, BigInteger value, BigInteger count)
    {
        if (count.Sign < 0) throw new DigitTrapException("InvalidDigitCount", "Shift/rotation counts must be nonnegative.");
        int width = type.Width;
        if (operation == TritShiftKind.LeftChecked)
        {
            if (count >= width)
            {
                if (!value.IsZero) throw new OverflowException("Checked trit left shift discards nonzero high digits.");
                return TirValue.Create(type, 0);
            }
            return TirValue.Create(type, value * BigInteger.Pow(3, (int)count));
        }
        if (operation == TritShiftKind.Right && count >= width) return TirValue.Create(type, 0);
        // Rotations reduce the mathematical count before converting to a host index.
        int shift = (int)(count % width);
        var digits = new int[width];
        for (int i = 0; i < width; i++) digits[i] = Digit(ref value);
        BigInteger result = 0, place = 1;
        for (int i = 0; i < width; i++)
        {
            int digit = operation switch
            {
                TritShiftKind.Right => i + shift < width ? digits[i + shift] : 0,
                TritShiftKind.RotateLeft => digits[(i - shift + width) % width],
                TritShiftKind.RotateRight => digits[(i + shift) % width],
                _ => throw new InvalidOperationException("Unknown validated shift operation.")
            };
            result += digit * place;
            place *= 3;
        }
        return TirValue.Create(type, result);
    }
    /// <summary>
    /// Validate a mathematical digit index against the operand's trit width before narrowing.
    /// </summary>
    private static int CheckedIndex(TirValue value, BigInteger index)
    {
        if (index.Sign < 0 || index >= value.Type.Width)
            throw new DigitTrapException("DigitIndexOutOfBounds", $"Digit index {index} is outside width {value.Type.Width}.");
        return (int)index;
    }
    /// <summary>
    /// Return the digit at a checked least-significant-first position by successively
    /// removing lower balanced digits.
    /// </summary>
    internal static TirValue Extract(TirValue value, BigInteger index)
    {
        int position = CheckedIndex(value, index);
        var number = value.Number;
        for (int i = 0; i < position; i++) Digit(ref number);
        return TirValue.Create(TirType.Trit, Digit(ref number));
    }
    /// <summary>
    /// Replace the old digit by adjusting the exact integer with the changed coefficient
    /// times its place value.
    /// </summary>
    internal static TirValue Insert(TirValue value, BigInteger index, BigInteger digit)
    {
        int position = CheckedIndex(value, index);
        var old = Extract(value, index).Number;
        return TirValue.Create(value.Type, value.Number + (digit - old) * BigInteger.Pow(3, position));
    }
    /// <summary>
    /// Remove the least significant balanced trit from a signed integer, carrying or
    /// borrowing into the remaining quotient to keep the digit in [-1,1].
    /// </summary>
    private static int Digit(ref BigInteger value)
    {
        int digit = (int)(value % 3);
        value /= 3;
        if (digit > 1) { digit -= 3; value++; }
        else if (digit < -1) { digit += 3; value--; }
        return digit;
    }
}
