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
    TirValue Execute(FloatBinaryOp instruction, TirValue left, TirValue right);
}
