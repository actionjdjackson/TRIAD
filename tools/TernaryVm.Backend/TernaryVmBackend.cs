using System.Globalization;
using System.Text;
using System.Numerics;
using Triad.Float;
using Triad.Tir;

namespace Triad.TernaryVm;

public sealed record TernaryVmArtifact(string Assembly, TernaryVmImage Image, int StackWords);

/// <summary>Scalar TIR emission only: never executes the reference program.</summary>
public static class TernaryVmBackend
{
    public const long MaximumTirBudget = 3_812_798_742_493;

    public static TernaryVmArtifact Compile(TirProgram program, long maxInstructions = 100_000) =>
        Compile(TirValidator.Validate(program), maxInstructions);

    public static TernaryVmArtifact Compile(ValidatedProgram validated, long maxInstructions = 100_000)
    {
        ArgumentNullException.ThrowIfNull(validated);
        if (maxInstructions < 1 || maxInstructions > MaximumTirBudget)
            throw new ArgumentOutOfRangeException(nameof(maxInstructions));
        var program = validated.Program;
        static void CheckType(TirType type)
        {
            if (type.IsFloat && type.FloatFormat == new FloatFormat(21, 6)) return;
            if (!type.IsScalar || type.Width > 27)
                throw new NotSupportedException($"Ternary VM requires bool, trit, ti<1..27> or tf<21,6>, not {type}.");
        }
        if (program.ReturnType != TirType.Void) CheckType(program.ReturnType);
        bool usesFloat = program.ReturnType.IsFloat;
        bool usesBuffers = false;
        var types = new Dictionary<string, TirType>(StringComparer.Ordinal);
        var slots = new Dictionary<string, int>(StringComparer.Ordinal);
        void Define(string name, TirType type)
        {
            if (type.Kind == "buf") { CheckType(type.ElementType!); usesBuffers = true; }
            else CheckType(type);
            usesFloat |= type.IsFloat || type.ElementType?.IsFloat == true;
            types.Add(name, type);
            slots.Add(name, slots.Count);
        }
        foreach (var block in program.Blocks.Values)
        {
            foreach (var parameter in block.Parameters) Define(parameter.Name, parameter.Type);
            foreach (var instruction in block.Instructions)
            {
                if (instruction is StoreOp or PrintOp) continue;
                TirType type = instruction switch
                {
                    AllocOp a => a.ResultType, LengthOp a => a.ResultType, LoadOp a => a.ResultType,
                    ConstOp a => a.Value.Type,
                    FloatConstOp a => a.ResultType, FloatSpecialOp a => a.ResultType,
                    FloatBinaryOp a => a.ResultType, FloatConvertOp a => a.ResultType,
                    FloatCompareOp or FloatClassOp => TirType.Bool,
                    AddOp a => a.ResultType, SubOp a => a.ResultType,
                    MulOp a => a.ResultType, DivOp a => a.ResultType, RemOp a => a.ResultType,
                    NegOp a => a.ResultType, ConvertOp a => a.ResultType,
                    Cmp3Op => TirType.Trit, Select3Op a => a.ResultType,
                    _ => throw new NotSupportedException($"Ternary VM does not support {instruction.GetType().Name}.")
                };
                Define(instruction.Dest!, type);
            }
            if (block.Terminator is not (Branch or Switch3 or Return or ReturnVoid))
                throw new NotSupportedException("Unsupported Ternary VM terminator.");
        }

        // Conservative baseline: each SSA value has a permanent spill home.
        // Edge staging implements simultaneous copies even on cyclic backedges.
        int staging = program.Blocks.Values.Max(b => b.Parameters.Count);
        int frame = checked(slots.Count + staging);
        if (frame >= TernaryVmMachine.RamWordCount)
            throw new NotSupportedException("Ternary VM spill frame leaves no room for code.");
        var labels = program.Blocks.Keys.Select((n, i) => (n, label: "block" + i))
            .ToDictionary(p => p.n, p => p.label, StringComparer.Ordinal);
        var text = new StringBuilder();
        void Line(string line) => text.AppendLine(line);
        void Load(string name, int register) => Line($"LDSP r{register}, {slots[name]}");
        void Store(string name) => Line($"STSP r0, {slots[name]}");
        int serial = 0;
        string Fresh() => "local" + serial++;
        void Step()
        {
            string ready = Fresh();
            Line($"BRP r8, {ready}");
            Line("TRAP 2");
            Line(ready + ":");
            Line("ADDI r8, r8, -1");
        }
        void Edge(BranchTarget edge)
        {
            for (int i = 0; i < edge.Arguments.Count; i++)
            {
                Load(edge.Arguments[i], 0);
                Line($"STSP r0, {slots.Count + i}");
            }
            var parameters = program.Blocks[edge.Block].Parameters;
            for (int i = 0; i < parameters.Count; i++)
            {
                Line($"LDSP r0, {slots.Count + i}");
                Store(parameters[i].Name);
            }
            Line($"BR {labels[edge.Block]}");
        }
        void Binary(string opcode, string left, string right, TirType? type)
        {
            Load(left, 0); Load(right, 1);
            Line($"{opcode} r0, r0, r1");
            if (type is not null) Line($"CHK r0, {type.Width}");
        }

        void FloatConstant(TernaryFloat value)
        {
            // Pack the already rounded reference value exactly; never round via decimal text.
            var packed = value.Exponent * BigInteger.Pow(3, 21) + value.Significand;
            Line($"LI r0, {packed.ToString(CultureInfo.InvariantCulture)}");
        }

        static int ElementTag(TirType type) => type.Kind switch
        {
            "bool" => 1, "trit" => 2, "ti" => 100 + type.Width,
            "tf" => 10000 + 256 * type.Width + type.ExponentWidth,
            _ => throw new NotSupportedException($"Unsupported buffer element {type}.")
        };
        void BufferHeader(string name)
        {
            Load(name, 0);
            Line("LD r2, r0, 1");
            Line($"LI r3, {ElementTag(types[name].ElementType!)}");
            Line("CMP r2, r2, r3");
            string valid = Fresh(); Line($"BRZ r2, {valid}"); Line("TRAP 13"); Line(valid + ":");
        }
        void BufferAddress(string buffer, string index)
        {
            BufferHeader(buffer); Load(index, 1);
            Line("BRN r1, buffer_index_error");
            Line("LD r2, r0, 0"); Line("CMP r2, r1, r2");
            string valid = Fresh(); Line($"BRN r2, {valid}"); Line("BR buffer_index_error");
            Line(valid + ":"); Line("ADD r0, r0, r1"); Line("ADDI r0, r0, 2");
        }
        void Allocate(AllocOp a)
        {
            Load(a.Count, 1);
            Line("BRN r1, buffer_size_error");
            Line("SUB r2, r6, r7"); Line("ADDI r2, r2, -2");
            Line("CMP r2, r1, r2"); Line("BRP r2, buffer_memory_error");
            // Capacity checks precede every write and all count/address additions.
            Line("MOV r4, r7"); Line("ST r1, r4, 0");
            Line($"LI r2, {ElementTag(a.ResultType.ElementType!)}"); Line("ST r2, r4, 1");
            Line("ADDI r3, r4, 2"); Line("ADD r7, r3, r1");
            if (a.ResultType.ElementType!.IsFloat)
                FloatConstant(TernaryFloat.Finite(new FloatFormat(21, 6), 0, -364));
            else Line("LI r0, 0");
            string loop = Fresh(), done = Fresh();
            Line(loop + ":"); Line($"BRZ r1, {done}");
            Line("ST r0, r3, 0"); Line("ADDI r3, r3, 1"); Line("ADDI r1, r1, -1");
            Line($"BR {loop}"); Line(done + ":"); Line("MOV r0, r4");
        }

        Line("; TRIAD scalar VM backend; r8 = TIR budget");
        Line($"LI r8, {maxInstructions.ToString(CultureInfo.InvariantCulture)}");
        if (frame != 0) Line($"ADJSP -{frame}");
        if (usesBuffers)
        {
            Line("LI r7, 0 ; heap-start relocation");
            Line($"LI r6, {TernaryVmMachine.RamWordCount - frame}");
        }
        Line($"BR {labels[program.Entry]}");
        foreach (var (name, block) in program.Blocks)
        {
            Line(labels[name] + ":");
            foreach (var instruction in block.Instructions)
            {
                Step();
                switch (instruction)
                {
                    case AllocOp a: Allocate(a); break;
                    case LengthOp a:
                        BufferHeader(a.Buffer); Line("LD r0, r0, 0"); Line($"CHK r0, {a.ResultType.Width}"); break;
                    case LoadOp a:
                        BufferAddress(a.Buffer, a.Index); Line("LD r0, r0, 0"); break;
                    case StoreOp a:
                        BufferAddress(a.Buffer, a.Index); Load(a.Value, 1); Line("ST r1, r0, 0"); break;
                    case PrintOp a:
                        if (types[a.Value].Kind is not ("ti" or "trit") && !types[a.Value].IsFloat)
                            throw new NotSupportedException($"Ternary VM print supports numerical integers, trits and F27, not {types[a.Value]}.");
                        Load(a.Value, 0); Line(types[a.Value].IsFloat ? "SYS 4" : "SYS 2"); break;
                    case ConstOp a: Line($"LI r0, {a.Value.Number.ToString(CultureInfo.InvariantCulture)}"); break;
                    case FloatConstOp a:
                        FloatConstant(FloatRounder.Round(a.Value, a.ResultType.FloatFormat, a.Rounding)); break;
                    case FloatSpecialOp a:
                        FloatConstant(a.Kind switch
                        {
                            FloatKind.NaN => TernaryFloat.NaN(a.ResultType.FloatFormat),
                            FloatKind.PositiveInfinity => TernaryFloat.PositiveInfinity(a.ResultType.FloatFormat),
                            _ => TernaryFloat.NegativeInfinity(a.ResultType.FloatFormat)
                        }); break;
                    case FloatBinaryOp a:
                        Load(a.Left, 0); Load(a.Right, 1);
                        string opcode = a.Operation switch
                        {
                            FloatBinaryKind.Add => "FADD", FloatBinaryKind.Subtract => "FSUB",
                            FloatBinaryKind.Multiply => "FMUL", _ => "FDIV"
                        };
                        Line($"{opcode} r0, r0, r1, {a.Rounding}"); break;
                    case FloatCompareOp a:
                        Load(a.Left, 0); Load(a.Right, 1);
                        Line($"FCMP r0, r0, r1, {a.Predicate}"); break;
                    case FloatClassOp a:
                        Load(a.Operand, 0); Line($"FCLASS r0, r0, {a.Class}"); break;
                    case FloatConvertOp a:
                        Load(a.Operand, 0);
                        if (a.Conversion == FloatConversion.FromInteger)
                            Line($"ITOF r0, r0, {a.Rounding}");
                        else if (a.Conversion == FloatConversion.ToInteger)
                        {
                            Line("FTOI r0, r0"); Line($"CHK r0, {a.ResultType.Width}");
                        }
                        // The sole supported format converts to itself without changing its bits.
                        break;
                    case AddOp a: Binary("ADD", a.Left, a.Right, a.ResultType); break;
                    case SubOp a: Binary("SUB", a.Left, a.Right, a.ResultType); break;
                    case MulOp a: Binary("MUL", a.Left, a.Right, a.ResultType); break;
                    case DivOp a: Binary("DIV", a.Left, a.Right, a.ResultType); break;
                    case RemOp a: Binary("REM", a.Left, a.Right, a.ResultType); break;
                    case NegOp a:
                        Load(a.Operand, 0); Line("NEG r0, r0"); Line($"CHK r0, {a.ResultType.Width}"); break;
                    case ConvertOp a:
                        Load(a.Operand, 0); Line($"CHK r0, {a.ResultType.Width}"); break;
                    case Cmp3Op a: Binary("CMP", a.Left, a.Right, null); break;
                    case Select3Op a:
                        string negative = Fresh(), zero = Fresh(), done = Fresh();
                        Load(a.Condition, 0);
                        Line($"BRN r0, {negative}"); Line($"BRZ r0, {zero}");
                        Load(a.Positive, 0); Line($"BR {done}");
                        Line(negative + ":"); Load(a.Negative, 0); Line($"BR {done}");
                        Line(zero + ":"); Load(a.Zero, 0); Line(done + ":");
                        break;
                }
                if (instruction.Dest is { } dest) Store(dest);
            }
            Step();
            switch (block.Terminator)
            {
                case Return a: Load(a.Value, 0); Line("BR finish"); break;
                case ReturnVoid: Line("LI r0, 0"); Line("BR finish"); break;
                case Branch a: Edge(a.Target); break;
                case Switch3 a:
                    string negative = Fresh(), zero = Fresh();
                    Load(a.Condition, 0);
                    Line($"BRN r0, {negative}"); Line($"BRZ r0, {zero}");
                    Edge(a.Greater); Line(negative + ":"); Edge(a.Less);
                    Line(zero + ":"); Edge(a.Equal); break;
            }
        }
        Line("finish:");
        if (frame != 0) Line($"ADJSP {frame}");
        Line("HALT");
        if (usesBuffers)
        {
            Line("buffer_size_error:"); Line("TRAP 10");
            Line("buffer_memory_error:"); Line("TRAP 11");
            Line("buffer_index_error:"); Line("TRAP 12");
        }
        string assembly = text.ToString();
        TernaryVmImage image;
        try
        {
            image = new TernaryVmAssembler().Assemble(assembly, usesFloat ? 2 : 1);
            if (usesBuffers)
            {
                // RAM addresses <=4096 always fit a single LI; relocation cannot change code size.
                assembly = assembly.Replace("LI r7, 0 ; heap-start relocation",
                    $"LI r7, {image.Words.Count} ; heap start", StringComparison.Ordinal);
                image = new TernaryVmAssembler().Assemble(assembly, usesFloat ? 2 : 1);
            }
        }
        catch (FormatException e) { throw new NotSupportedException("VM image cannot be encoded within the 4096-word envelope.", e); }
        if (image.Words.Count + frame > TernaryVmMachine.RamWordCount)
            throw new NotSupportedException("VM code and spill frame exceed 4096 RAM words.");
        if (program.ReturnType.IsFloat)
            image = new TernaryVmImage(image.Words, image.EntryPoint, image.Version, TernaryVmResultFormat.F27);
        return new(assembly, image, frame);
    }
}
