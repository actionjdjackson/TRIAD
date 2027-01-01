using System.Numerics;

namespace Triad.Tir;

/// <summary>
/// Runtime membership trap raised when a raw integer does not denote a declared nominal enum
/// member.
/// </summary>
/// <param name="value">Raw integer value that failed the admitted enum membership check.</param>
public sealed class InvalidEnumValueException(BigInteger value)
    : Exception($"Invalid enum raw value {value}: no declared member has that value.")
{
    /// <summary>
    /// Rejected mathematical integer value for diagnostic inspection.
    /// </summary>
    public BigInteger Value { get; } = value;
}

/// <summary>
/// Reference implementation of the explicit enum.checked TIR membership operation.
/// </summary>
public static class EnumRuntime
{
    /// <summary>
    /// Verify a raw integer against the allowed member values and return it in the declared
    /// backing type; reject an unlisted value rather than inventing a member.
    /// </summary>
    /// <param name="raw">Typed raw integer to test.</param>
    /// <param name="resultType">Required exact ti representation type.</param>
    /// <param name="allowed">Admitted raw integer member values.</param>
    /// <returns>Original typed raw value if it matches a member.</returns>
    /// <exception cref="ArgumentException">The operand and declared ti result types do not match.</exception>
    /// <exception cref="InvalidEnumValueException">The raw value is absent from the allowed values.</exception>
    public static TirValue Check(TirValue raw, TirType resultType, IReadOnlyList<BigInteger> allowed)
    {
        if (raw.Type != resultType || resultType.Kind != "ti")
            throw new ArgumentException("enum.checked requires an exact ti<N> input and result.");
        if (!allowed.Contains(raw.Number)) throw new InvalidEnumValueException(raw.Number);
        return raw;
    }
}
