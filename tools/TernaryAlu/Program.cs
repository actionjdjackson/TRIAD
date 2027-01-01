using Triad.TernaryAlu;

// Standalone integer ALU CLI: parse balanced-digit operands, run a digit
// operation, and distinguish successful results, arithmetic traps and input errors.
// Report algorithm work separately from the result.
if (args.Length < 2)
{
    PrintUsage();
    return 2;
}

if (!TryOperation(args[0], out var operation, out var predicate))
{
    Console.Error.WriteLine($"Unknown operation '{args[0]}'.");
    PrintUsage();
    return 2;
}

bool unary = operation == AluOperation.Negate;
if (args.Length != (unary ? 2 : 3))
{
    PrintUsage();
    return 2;
}

try
{
    var left = TritNumber.Parse(args[1]);
    var outcome = predicate is { } booleanPredicate
        ? BalancedTernaryAlu.CompareBoolean(left, TritNumber.Parse(args[2]), booleanPredicate)
        : BalancedTernaryAlu.Run(operation, left, unary ? null : TritNumber.Parse(args[2]));

    switch (outcome)
    {
        case IntegerOutcome result:
            Console.WriteLine($"result: ti<{result.Value.Width}> {result.Value}");
            break;
        case TritOutcome result:
            Console.WriteLine($"result: trit {result.Value}");
            break;
        case BooleanOutcome result:
            Console.WriteLine($"result: bool {result.Value.ToString().ToLowerInvariant()}");
            break;
        case TrapOutcome result:
            Console.WriteLine($"trap: {result.Trap switch
            {
                AluTrap.Overflow => "overflow",
                AluTrap.DivideByZero => "division-by-zero",
                _ => throw new InvalidOperationException("Unknown ALU trap.")
            }}");
            PrintMetrics(result.Metrics);
            return 1;
        default:
            throw new InvalidOperationException("Unknown ALU outcome.");
    }

    PrintMetrics(outcome.Metrics);
    return 0;
}
catch (Exception error) when (error is ArgumentException or FormatException)
{
    Console.Error.WriteLine(error.Message);
    return 2;
}

// Resolve CLI arithmetic mnemonics or Boolean predicates to the corresponding ALU operation.
static bool TryOperation(string name, out AluOperation operation, out BooleanComparison? predicate)
{
    predicate = name switch
    {
        "lt" => BooleanComparison.LessThan,
        "le" => BooleanComparison.LessThanOrEqual,
        "gt" => BooleanComparison.GreaterThan,
        "ge" => BooleanComparison.GreaterThanOrEqual,
        "eq" => BooleanComparison.Equal,
        "ne" => BooleanComparison.NotEqual,
        _ => null
    };
    if (predicate is not null)
    {
        operation = AluOperation.Compare;
        return true;
    }

    operation = name switch
    {
        "add" => AluOperation.Add,
        "sub" => AluOperation.Subtract,
        "mul" => AluOperation.Multiply,
        "div" => AluOperation.Divide,
        "rem" => AluOperation.Remainder,
        "neg" => AluOperation.Negate,
        "cmp" => AluOperation.Compare,
        _ => (AluOperation)(-1)
    };
    return Enum.IsDefined(operation);
}

// Print accepted operation spellings and operand syntax to standard error.
static void PrintUsage() =>
    Console.Error.WriteLine("Usage: TernaryAlu <add|sub|mul|div|rem|neg|cmp|lt|le|gt|ge|eq|ne> <digits> [digits]");

// Print per-call digit-work counters separately from the arithmetic outcome.
static void PrintMetrics(AluMetrics metrics) =>
    Console.WriteLine($"steps: full-adder={metrics.FullAdderSteps}, trit-products={metrics.SingleTritProducts}, compare-digits={metrics.ComparisonDigitChecks}, sign-digits={metrics.SignDigitChecks}, digit-negations={metrics.DigitwiseNegations}, division-subtractions={metrics.DivisionSubtractions}");
