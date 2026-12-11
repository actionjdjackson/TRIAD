namespace Triad.Tir;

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

public interface ITirArithmeticBackend
{
    TirValue Execute(
        TirArithmeticOperation operation,
        TirType resultType,
        TirValue left,
        TirValue? right);
}

public interface ITirFloatArithmeticBackend
{
    TirValue Execute(FloatBinaryOp instruction, TirValue left, TirValue right);
}
