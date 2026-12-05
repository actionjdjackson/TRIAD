using System.Numerics;

namespace Triad.Tir;

public sealed class InvalidEnumValueException(BigInteger value)
    : Exception($"Invalid enum raw value {value}: no declared member has that value.")
{
    public BigInteger Value { get; } = value;
}

public static class EnumRuntime
{
    public static TirValue Check(TirValue raw, TirType resultType, IReadOnlyList<BigInteger> allowed)
    {
        if (raw.Type != resultType || resultType.Kind != "ti")
            throw new ArgumentException("enum.checked requires an exact ti<N> input and result.");
        if (!allowed.Contains(raw.Number)) throw new InvalidEnumValueException(raw.Number);
        return raw;
    }
}
