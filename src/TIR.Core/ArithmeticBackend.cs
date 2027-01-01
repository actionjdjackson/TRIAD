namespace Triad.Tir;

/// <summary>
/// Reference integer arithmetic operations that the interpreter can optionally route to an
/// external arithmetic implementation.
/// </summary>
public enum TirArithmeticOperation
{
    Add,
    Subtract,
    Multiply,
    Divide,
    Remainder,
    Negate,
    Compare
}

/// <summary>
/// Extension boundary for checked integer arithmetic; control flow, memory, validation and
/// instruction accounting remain with the TIR interpreter.
/// </summary>
public interface ITirArithmeticBackend
{
    /// <summary>
    /// Execute the selected arithmetic operation for the validated type and operands. Unary
    /// operations have no right operand; the backend must preserve reference overflow and
    /// trap semantics.
    /// </summary>
    /// <param name="operation">Requested checked integer operation.</param>
    /// <param name="resultType">Validated declared TIR result type.</param>
    /// <param name="left">First typed operand.</param>
    /// <param name="right">Second typed operand, or null for unary arithmetic.</param>
    /// <returns>The operation's typed result with reference arithmetic and comparison semantics.</returns>
    TirValue Execute(
        TirArithmeticOperation operation,
        TirType resultType,
        TirValue left,
        TirValue? right);
}

/// <summary>
/// Optional reference-execution adapter for typed floating-point binary operations,
/// independent of integer arithmetic delegation.
/// </summary>
public interface ITirFloatArithmeticBackend
{
    /// <summary>
    /// Evaluate a validated float binary instruction with its declared format and rounding
    /// policy, returning a typed TIR value.
    /// </summary>
    /// <param name="instruction">Validated binary float instruction carrying operation, format and rounding policy.</param>
    /// <param name="left">First typed floating operand.</param>
    /// <param name="right">Second typed floating operand.</param>
    /// <returns>The typed result of the instruction.</returns>
    TirValue Execute(FloatBinaryOp instruction, TirValue left, TirValue right);
}
