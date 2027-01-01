using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Triad.TernaryAlu;
using Triad.Tir;

namespace Triad.TernaryAlu.PackedResearch;

/// <summary>
/// Compares host storage encodings using codec round trips and the same unpacked digit ALU
/// checked against TIR. It does not implement packed arithmetic or measure physical hardware.
/// </summary>
public static class PackedRepresentationEvaluation
{
    private const uint GeneratedSeed = 0x5041434b;
    private const int ConversionWarmupIterations = 2_000;
    private const int ConversionIterations = 20_000;
    private const int ConversionSamples = 5;
    private static readonly IRepresentationCodec[] Codecs = [new UnpackedByteCodec(), new TwoBitCodec()];
    private static readonly AluOperation[] BinaryOperations =
    [
        AluOperation.Add,
        AluOperation.Subtract,
        AluOperation.Multiply,
        AluOperation.Divide,
        AluOperation.Remainder,
        AluOperation.Compare
    ];
    private static readonly BooleanComparison[] BooleanComparisons =
    [
        BooleanComparison.LessThan,
        BooleanComparison.LessThanOrEqual,
        BooleanComparison.GreaterThan,
        BooleanComparison.GreaterThanOrEqual,
        BooleanComparison.Equal,
        BooleanComparison.NotEqual
    ];
    private static readonly int[] GeneratedWidths = [8, 19, 32, 33, 64, 127, 128, 256];
    private static readonly int[] ReportWidths = [1, 2, 3, 4, 5, 7, 8, 15, 16, 31, 32, 33, 64, 127, 128, 255, 256];
    private static readonly int[] TimedWidths = [1, 3, 4, 5, 16, 32, 64, 128, 256];

    /// <summary>
    /// Validate both representations, collect payload-byte counts, algorithm counters and
    /// conversion timings, and write a JSON report with source hashes, Git revision and
    /// environment provenance.
    /// </summary>
    /// <param name="outputPath">Destination JSON report path.</param>
    /// <returns>Path to the written research report.</returns>
    public static string WriteReport(string outputPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        string repositoryRoot = FindRepositoryRoot();
        var validation = ValidateRepresentations();
        var storage = CreateStorageMeasurements();
        var operationCounts = CreateOperationCounts();
        var conversionTimings = MeasureConversions();
        var report = new
        {
            schemaVersion = 1,
            issue = 16,
            triadRevision = Git(repositoryRoot, "rev-parse", "HEAD"),
            triadWorkingTreeClean = string.IsNullOrWhiteSpace(Git(repositoryRoot, "status", "--porcelain")),
            sourceSha256 = new
            {
                codecs = HashFile(Path.Combine(repositoryRoot, "tools/TernaryAlu.PackedResearch/RepresentationCodecs.cs")),
                evaluator = HashFile(Path.Combine(repositoryRoot, "tools/TernaryAlu.PackedResearch/PackedRepresentationEvaluation.cs")),
                alu = HashFile(Path.Combine(repositoryRoot, "tools/TernaryAlu/BalancedTernaryAlu.cs")),
                tritNumber = HashFile(Path.Combine(repositoryRoot, "tools/TernaryAlu/TritNumber.cs")),
                interpreter = HashFile(Path.Combine(repositoryRoot, "src/TIR.Core/Interpreter.cs")),
                tir = HashFile(Path.Combine(repositoryRoot, "src/TIR.Core/Ir.cs"))
            },
            environment = new
            {
                runtime = RuntimeInformation.FrameworkDescription,
                operatingSystem = RuntimeInformation.OSDescription,
                architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                stopwatchFrequency = Stopwatch.Frequency,
                stopwatchIsHighResolution = Stopwatch.IsHighResolution
            },
            measurementDefinitions = new
            {
                storageBytes = "Payload bytes only; excludes object headers, allocator metadata, and alignment.",
                unpackedByte = "One byte per trit: 0xff encodes -1, 0x00 encodes 0, and 0x01 encodes +1.",
                twoBit = "Each trit occupies a low-to-high two-bit lane in least-significant-trit-first order: -1=10, 0=00, +1=01, 11 is reserved. Unused lanes in the final byte must be zero.",
                conversionVisits = "One visit per trit read or written during conversion; does not claim machine instructions.",
                operationCounts = "Digit/carry algorithm counters from the unpacked BalancedTernaryAlu. Packed arithmetic is not implemented; both representations decode to the same simulator before execution.",
                timing = "Encode/decode round-trip only, over an already encoded value. Includes byte-array and TritNumber allocations; excludes ALU execution and initial input encoding. Wall-clock values are host- and runtime-dependent.",
                machineCodeSizeBytes = "Unavailable: this experiment emits no packed-operation machine code."
            },
            validation,
            storage,
            operationCounts,
            conversionTimings,
            machineCodeSizeBytes = (long?)null
        };

        string fullOutputPath = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullOutputPath)!);
        File.WriteAllText(fullOutputPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }) + Environment.NewLine);
        return fullOutputPath;
    }

    /// <summary>
    /// Exercise exhaustive small-width values and operation pairs plus deterministic wider
    /// boundary and generated cases, reporting case counts for each codec.
    /// </summary>
    /// <returns>Structured representation validation results and case counts.</returns>
    private static object ValidateRepresentations()
    {
        var casesPerCodec = Codecs.ToDictionary(codec => codec.Name, _ => 0, StringComparer.Ordinal);
        int exhaustiveInputValues = 0;
        uint state = GeneratedSeed;

        for (int width = 1; width <= 4; width++)
        {
            var values = AllValues(width);
            exhaustiveInputValues += values.Length;
            foreach (var left in values)
            {
                ValidateOperation(AluOperation.Negate, left, null, null, casesPerCodec);
                foreach (var right in values)
                {
                    foreach (var operation in BinaryOperations)
                        ValidateOperation(operation, left, right, null, casesPerCodec);
                    foreach (var comparison in BooleanComparisons)
                        ValidateOperation(null, left, right, comparison, casesPerCodec);
                }
            }
        }

        foreach (int width in GeneratedWidths)
        {
            var maximum = TritNumber.Parse(new string('+', width));
            var minimum = TritNumber.Parse(new string('-', width));
            var zero = TritNumber.Parse(new string('0', width));
            var pairs = new (TritNumber Left, TritNumber Right)[]
            {
                (maximum, maximum),
                (minimum, minimum),
                (maximum, minimum),
                (minimum, maximum),
                (RandomValue(width, ref state), zero),
                (RandomValue(width, ref state), RandomValue(width, ref state)),
                (zero, RandomValue(width, ref state))
            };

            foreach (var (left, right) in pairs)
            {
                ValidateOperation(AluOperation.Negate, left, null, null, casesPerCodec);
                foreach (var operation in BinaryOperations)
                    ValidateOperation(operation, left, right, null, casesPerCodec);
                foreach (var comparison in BooleanComparisons)
                    ValidateOperation(null, left, right, comparison, casesPerCodec);
            }
        }

        return new
        {
            exhaustiveWidths = "1..4",
            exhaustiveInputValues,
            generatedSeed = $"0x{GeneratedSeed:x8}",
            generatedWidths = GeneratedWidths,
            generatedPairsPerWidth = 7,
            operationsPerPair = BinaryOperations.Length + BooleanComparisons.Length + 1,
            casesPerRepresentation = casesPerCodec
        };
    }

    /// <summary>
    /// Obtain the independent interpreter outcome, round-trip operands through each codec,
    /// run the shared ALU, verify outcomes and round-trip successful integer or trit results.
    /// </summary>
    /// <param name="operation">Optional arithmetic operation under test.</param>
    /// <param name="left">Left fixed-width operand.</param>
    /// <param name="right">Right operand, or null for unary operation.</param>
    /// <param name="booleanComparison">Optional Boolean predicate for a comparison.</param>
    /// <param name="casesPerCodec">Per-codec validation counters to increment.</param>
    private static void ValidateOperation(
        AluOperation? operation,
        TritNumber left,
        TritNumber? right,
        BooleanComparison? booleanComparison,
        Dictionary<string, int> casesPerCodec)
    {
        var expected = RunInterpreter(operation, left, right, booleanComparison);
        foreach (var codec in Codecs)
        {
            TritNumber decodedLeft = codec.Decode(codec.Encode(left), left.Width);
            if (!decodedLeft.Equals(left))
                throw new InvalidOperationException($"{codec.Name}: left input round-trip mismatch at width {left.Width}.");

            TritNumber? decodedRight = right is null ? null : codec.Decode(codec.Encode(right), right.Width);
            if (right is not null && !decodedRight!.Equals(right))
                throw new InvalidOperationException($"{codec.Name}: right input round-trip mismatch at width {right.Width}.");

            AluOutcome actual = booleanComparison is { } comparison
                ? BalancedTernaryAlu.CompareBoolean(decodedLeft, decodedRight!, comparison)
                : BalancedTernaryAlu.Run(operation!.Value, decodedLeft, decodedRight);
            AssertOutcome(actual, expected, codec.Name, operation, booleanComparison, left, right);

            TritNumber? result = actual switch
            {
                IntegerOutcome integer => integer.Value,
                TritOutcome trit => TritNumber.Parse(trit.Value switch
                {
                    -1 => "-",
                    0 => "0",
                    1 => "+",
                    _ => throw new InvalidOperationException("The ALU returned an invalid trit.")
                }),
                _ => null
            };
            if (result is not null && !codec.Decode(codec.Encode(result), result.Width).Equals(result))
                throw new InvalidOperationException($"{codec.Name}: result round-trip mismatch for {operation} at width {left.Width}.");

            casesPerCodec[codec.Name]++;
        }
    }

    /// <summary>
    /// Check the ALU result or trap against the oracle, identifying the codec and operands on
    /// failure.
    /// </summary>
    /// <param name="actual">Observed ALU result and work metrics.</param>
    /// <param name="expected">Expected interpreter value or trap.</param>
    /// <param name="codecName">Codec label for diagnostics.</param>
    /// <param name="operation">Optional arithmetic operation label.</param>
    /// <param name="booleanComparison">Optional Boolean comparison label.</param>
    /// <param name="left">Left operand for diagnostics.</param>
    /// <param name="right">Right operand, if any, for diagnostics.</param>
    private static void AssertOutcome(
        AluOutcome actual,
        ExpectedOutcome expected,
        string codecName,
        AluOperation? operation,
        BooleanComparison? booleanComparison,
        TritNumber left,
        TritNumber? right)
    {
        string label = $"{codecName}, operation={operation?.ToString() ?? booleanComparison!.ToString()}, left={left}, right={right}";
        switch (actual)
        {
            case TrapOutcome trap:
                if (expected.Trap != trap.Trap)
                    throw new InvalidOperationException($"{label}: got trap {trap.Trap}, expected {expected.Trap?.ToString() ?? expected.Value?.ToString() ?? "a value"}.");
                break;
            case IntegerOutcome integer:
                AssertValue(ToBigInteger(integer.Value), expected, label);
                break;
            case TritOutcome trit:
                AssertValue(new BigInteger(trit.Value), expected, label);
                break;
            case BooleanOutcome boolean:
                AssertValue(boolean.Value ? BigInteger.One : BigInteger.Zero, expected, label);
                break;
            default:
                throw new InvalidOperationException($"{label}: unsupported ALU outcome {actual.GetType().Name}.");
        }
    }

    /// <summary>
    /// Require an exact numerical value equal to the oracle's result with no expected trap.
    /// </summary>
    /// <param name="actual">Observed exact numeric result.</param>
    /// <param name="expected">Expected value or trap from the interpreter.</param>
    /// <param name="label">Case label for mismatch diagnostics.</param>
    private static void AssertValue(BigInteger actual, ExpectedOutcome expected, string label)
    {
        if (expected.Trap is not null || expected.Value != actual)
            throw new InvalidOperationException($"{label}: got {actual}, expected {expected.Trap?.ToString() ?? expected.Value?.ToString() ?? "a value"}.");
    }

    /// <summary>
    /// Construct and execute a minimal typed TIR program for an operation or
    /// three-way-derived Boolean predicate, converting arithmetic exceptions into expected
    /// trap outcomes.
    /// </summary>
    /// <param name="operation">Optional arithmetic operation to execute.</param>
    /// <param name="left">Left fixed-width input.</param>
    /// <param name="right">Right input, if required.</param>
    /// <param name="booleanComparison">Optional Boolean comparison predicate.</param>
    /// <returns>Interpreter result or classified trap for comparison.</returns>
    private static ExpectedOutcome RunInterpreter(
        AluOperation? operation,
        TritNumber left,
        TritNumber? right,
        BooleanComparison? booleanComparison)
    {
        TirType inputType = TirType.Ti(left.Width);
        TirType resultType = booleanComparison is not null
            ? TirType.Bool
            : operation == AluOperation.Compare ? TirType.Trit : inputType;
        var instructions = new List<TirInstruction>
        {
            new ConstOp("%a", TirValue.Create(inputType, ToBigInteger(left)))
        };
        if (right is not null)
            instructions.Add(new ConstOp("%b", TirValue.Create(inputType, ToBigInteger(right))));

        if (booleanComparison is { } comparison)
        {
            instructions.Add(new Cmp3Op("%cmp", "%a", "%b"));
            instructions.Add(new ConstOp("%negative", TirValue.Create(TirType.Bool, BooleanNumber(comparison, -1))));
            instructions.Add(new ConstOp("%zero", TirValue.Create(TirType.Bool, BooleanNumber(comparison, 0))));
            instructions.Add(new ConstOp("%positive", TirValue.Create(TirType.Bool, BooleanNumber(comparison, 1))));
            instructions.Add(new Select3Op("%r", TirType.Bool, "%cmp", "%negative", "%zero", "%positive"));
        }
        else
        {
            TirInstruction instruction = operation switch
            {
                AluOperation.Add => new AddOp("%r", inputType, "%a", "%b"),
                AluOperation.Subtract => new SubOp("%r", inputType, "%a", "%b"),
                AluOperation.Multiply => new MulOp("%r", inputType, "%a", "%b"),
                AluOperation.Divide => new DivOp("%r", inputType, "%a", "%b"),
                AluOperation.Remainder => new RemOp("%r", inputType, "%a", "%b"),
                AluOperation.Negate => new NegOp("%r", inputType, "%a"),
                AluOperation.Compare => new Cmp3Op("%r", "%a", "%b"),
                _ => throw new ArgumentOutOfRangeException(nameof(operation))
            };
            instructions.Add(instruction);
        }

        var program = new TirProgram("entry", resultType, new Dictionary<string, TirBlock>
        {
            ["entry"] = new([], instructions, new Return("%r"))
        });
        try
        {
            return new ExpectedOutcome(new TirInterpreter().Run(program).Number, null);
        }
        catch (OverflowException)
        {
            return new ExpectedOutcome(null, AluTrap.Overflow);
        }
        catch (DivideByZeroException)
        {
            return new ExpectedOutcome(null, AluTrap.DivideByZero);
        }
    }

    /// <summary>
    /// Evaluate a Boolean comparison from numerical ordering for the oracle's constant
    /// alternatives.
    /// </summary>
    /// <param name="comparison">Boolean comparison predicate.</param>
    /// <param name="ordering">Signed ordering of the operands.</param>
    /// <returns>Truth value for that predicate.</returns>
    private static bool BooleanValue(BooleanComparison comparison, int ordering) => comparison switch
    {
        BooleanComparison.LessThan => ordering < 0,
        BooleanComparison.LessThanOrEqual => ordering <= 0,
        BooleanComparison.GreaterThan => ordering > 0,
        BooleanComparison.GreaterThanOrEqual => ordering >= 0,
        BooleanComparison.Equal => ordering == 0,
        BooleanComparison.NotEqual => ordering != 0,
        _ => throw new ArgumentOutOfRangeException(nameof(comparison))
    };

    /// <summary>
    /// Convert an expected Boolean to the numeric TIR bool representation of one or zero.
    /// </summary>
    /// <param name="comparison">Boolean comparison predicate.</param>
    /// <param name="ordering">Signed ordering of the operands.</param>
    /// <returns>Exact integer one for true, zero for false.</returns>
    private static BigInteger BooleanNumber(BooleanComparison comparison, int ordering) =>
        BooleanValue(comparison, ordering) ? BigInteger.One : BigInteger.Zero;

    /// <summary>
    /// Enumerate encoded payload byte requirements by width and codec, excluding host object
    /// or allocator overhead.
    /// </summary>
    /// <returns>Storage costs of each codec at the report widths.</returns>
    private static object CreateStorageMeasurements() =>
        ReportWidths.Select(width => new
        {
            width,
            bytesPerRepresentation = Codecs.ToDictionary(codec => codec.Name, codec => codec.StorageBytes(width), StringComparer.Ordinal)
        }).ToArray();

    /// <summary>
    /// Collect deterministic unpacked ALU work and representation-dependent payload sizes and
    /// estimated conversion visits; neither codec executes packed arithmetic.
    /// </summary>
    /// <returns>Structured operation-count measurements for the chosen representative operands.</returns>
    private static object CreateOperationCounts()
    {
        var rows = new List<object>();
        foreach (int width in ReportWidths)
        {
            uint state = GeneratedSeed ^ (uint)width;
            var left = RandomValue(width, ref state);
            var right = TritNumber.Parse(new string('0', width - 1) + "+");
            foreach (var codec in Codecs)
            {
                foreach (var operation in Enum.GetValues<AluOperation>())
                {
                    var result = BalancedTernaryAlu.Run(operation, left, operation == AluOperation.Negate ? null : right);
                    int outputWidth = result switch
                    {
                        IntegerOutcome integer => integer.Value.Width,
                        TritOutcome => 1,
                        _ => 0
                    };
                    rows.Add(new
                    {
                        codec = codec.Name,
                        width,
                        operation = operation.ToString(),
                        inputPayloadBytes = codec.StorageBytes(width) * (operation == AluOperation.Negate ? 1 : 2),
                        inputDecodeTritVisits = width * (operation == AluOperation.Negate ? 1 : 2),
                        outputPayloadBytes = outputWidth == 0 ? 0 : codec.StorageBytes(outputWidth),
                        outputEncodeTritVisits = outputWidth,
                        outcome = OutcomeName(result),
                        simulatorOperationMetrics = result.Metrics
                    });
                }

                foreach (var comparison in BooleanComparisons)
                {
                    var result = BalancedTernaryAlu.CompareBoolean(left, right, comparison);
                    rows.Add(new
                    {
                        codec = codec.Name,
                        width,
                        operation = comparison.ToString(),
                        inputPayloadBytes = codec.StorageBytes(width) * 2,
                        inputDecodeTritVisits = width * 2,
                        outputPayloadBytes = 0,
                        outputEncodeTritVisits = 0,
                        outcome = result.Value ? "true" : "false",
                        simulatorOperationMetrics = result.Metrics
                    });
                }
            }
        }
        return rows;
    }

    /// <summary>
    /// Warm up, then time repeated decode-encode round trips for each width and codec,
    /// retaining sorted samples, the median and a consumption checksum. No ALU execution is
    /// timed.
    /// </summary>
    /// <returns>Structured codec conversion timing measurements.</returns>
    private static object MeasureConversions()
    {
        var rows = new List<object>();
        foreach (int width in TimedWidths)
        {
            uint state = GeneratedSeed + (uint)width;
            var value = RandomValue(width, ref state);
            foreach (var codec in Codecs)
            {
                byte[] encoded = codec.Encode(value);
                long checksum = 0;
                for (int i = 0; i < ConversionWarmupIterations; i++)
                {
                    var decoded = codec.Decode(encoded, width);
                    var roundTrip = codec.Encode(decoded);
                    checksum += decoded.GetDigit(i % width) + roundTrip[i % roundTrip.Length];
                }

                var elapsedNanoseconds = new double[ConversionSamples];
                for (int sample = 0; sample < ConversionSamples; sample++)
                {
                    var stopwatch = Stopwatch.StartNew();
                    for (int i = 0; i < ConversionIterations; i++)
                    {
                        var decoded = codec.Decode(encoded, width);
                        var roundTrip = codec.Encode(decoded);
                        checksum += decoded.GetDigit(i % width) + roundTrip[i % roundTrip.Length];
                    }
                    stopwatch.Stop();
                    elapsedNanoseconds[sample] = stopwatch.Elapsed.TotalNanoseconds / ConversionIterations;
                }
                Array.Sort(elapsedNanoseconds);
                rows.Add(new
                {
                    codec = codec.Name,
                    width,
                    payloadBytes = encoded.Length,
                    warmupIterations = ConversionWarmupIterations,
                    measuredIterations = ConversionIterations,
                    samples = ConversionSamples,
                    encodeDecodeDigitVisitsPerIteration = width * 2,
                    sampleNanosecondsPerRoundTrip = elapsedNanoseconds,
                    medianNanosecondsPerRoundTrip = elapsedNanoseconds[ConversionSamples / 2],
                    checksum
                });
            }
        }
        return rows;
    }

    /// <summary>
    /// Describe the result category or arithmetic trap for reporting.
    /// </summary>
    /// <param name="outcome">ALU outcome to classify.</param>
    /// <returns>Report label identifying the outcome category.</returns>
    private static string OutcomeName(AluOutcome outcome) => outcome switch
    {
        IntegerOutcome => "value",
        TritOutcome => "trit",
        BooleanOutcome boolean => boolean.Value ? "true" : "false",
        TrapOutcome trap => trap.Trap.ToString(),
        _ => throw new ArgumentOutOfRangeException(nameof(outcome))
    };

    /// <summary>
    /// Enumerate all exact-width balanced digit patterns using a host radix-three counter for
    /// the small exhaustive corpus.
    /// </summary>
    /// <param name="width">Small trit width to enumerate.</param>
    /// <returns>All fixed-width balanced ternary values at that width.</returns>
    private static TritNumber[] AllValues(int width)
    {
        int count = 1;
        for (int i = 0; i < width; i++)
            count = checked(count * 3);
        var values = new TritNumber[count];
        for (int value = 0; value < count; value++)
        {
            int remaining = value;
            var digits = new char[width];
            for (int position = 0; position < width; position++)
            {
                digits[width - position - 1] = (remaining % 3) switch
                {
                    0 => '-',
                    1 => '0',
                    _ => '+'
                };
                remaining /= 3;
            }
            values[value] = TritNumber.Parse(new string(digits));
        }
        return values;
    }

    /// <summary>
    /// Generate reproducible digit vectors from an explicitly advanced xorshift state.
    /// </summary>
    /// <param name="width">Number of trits to generate.</param>
    /// <param name="state">Mutable deterministic xorshift state.</param>
    /// <returns>Pseudo-random fixed-width balanced ternary value.</returns>
    private static TritNumber RandomValue(int width, ref uint state)
    {
        var digits = new char[width];
        for (int i = 0; i < digits.Length; i++)
        {
            unchecked
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
            }
            digits[i] = (state % 3) switch
            {
                0 => '-',
                1 => '0',
                _ => '+'
            };
        }
        return TritNumber.Parse(new string(digits));
    }

    /// <summary>
    /// Evaluate a digit vector as an exact host BigInteger solely for oracle comparison.
    /// </summary>
    /// <param name="value">Fixed-width balanced ternary number.</param>
    /// <returns>Exact signed integer decoded from its digits.</returns>
    private static BigInteger ToBigInteger(TritNumber value)
    {
        BigInteger number = BigInteger.Zero;
        for (int i = value.Width - 1; i >= 0; i--)
            number = number * 3 + value.GetDigit(i);
        return number;
    }

    /// <summary>
    /// Walk parent directories from the current directory to find the TRIAD solution root.
    /// </summary>
    /// <returns>Root directory of the TRIAD repository.</returns>
    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(Environment.CurrentDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "TRIAD.slnx")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Run the packed representation evaluator from within the TRIAD repository.");
    }

    /// <summary>
    /// Run Git with explicit arguments in the repository root and require a successful exit
    /// before using its output.
    /// </summary>
    /// <param name="repositoryRoot">Git working directory.</param>
    /// <param name="arguments">Git argument tokens.</param>
    /// <returns>Captured command output.</returns>
    private static string Git(string repositoryRoot, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = repositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument);
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start git.");
        string output = process.StandardOutput.ReadToEnd();
        string error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {error}");
        return output.Trim();
    }

    /// <summary>
    /// Compute a lowercase SHA-256 digest of the file's exact bytes for report provenance.
    /// </summary>
    /// <param name="path">Path to the file to hash.</param>
    /// <returns>Lowercase hexadecimal SHA-256 content digest.</returns>
    private static string HashFile(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();

    /// <summary>
    /// Represents the interpreter's expected numerical result or arithmetic trap.
    /// </summary>
    /// <param name="Value">Expected numeric result when successful.</param>
    /// <param name="Trap">Expected trap category when unsuccessful.</param>
    private sealed record ExpectedOutcome(BigInteger? Value, AluTrap? Trap);
}
