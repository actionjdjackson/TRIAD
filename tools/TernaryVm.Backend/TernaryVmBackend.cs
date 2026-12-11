using System.Globalization;
using System.Text;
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
            if (!type.IsScalar || type.Width > 27)
                throw new NotSupportedException($"Ternary VM requires bool, trit or ti<1..27>, not {type}.");
        }
        if (program.ReturnType != TirType.Void) CheckType(program.ReturnType);
        var slots = new Dictionary<string, int>(StringComparer.Ordinal);
        void Define(string name, TirType type)
        {
            CheckType(type);
            slots.Add(name, slots.Count);
        }
        foreach (var block in program.Blocks.Values)
        {
            foreach (var parameter in block.Parameters) Define(parameter.Name, parameter.Type);
            foreach (var instruction in block.Instructions)
            {
                TirType type = instruction switch
                {
                    ConstOp a => a.Value.Type,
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

        Line("; TRIAD scalar VM backend; r8 = TIR budget");
        Line($"LI r8, {maxInstructions.ToString(CultureInfo.InvariantCulture)}");
        if (frame != 0) Line($"ADJSP -{frame}");
        Line($"BR {labels[program.Entry]}");
        foreach (var (name, block) in program.Blocks)
        {
            Line(labels[name] + ":");
            foreach (var instruction in block.Instructions)
            {
                Step();
                switch (instruction)
                {
                    case ConstOp a: Line($"LI r0, {a.Value.Number.ToString(CultureInfo.InvariantCulture)}"); break;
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
                Store(instruction.Dest!);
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
        string assembly = text.ToString();
        TernaryVmImage image;
        try { image = new TernaryVmAssembler().Assemble(assembly); }
        catch (FormatException e) { throw new NotSupportedException("VM image cannot be encoded within the 4096-word envelope.", e); }
        if (image.Words.Count + frame > TernaryVmMachine.RamWordCount)
            throw new NotSupportedException("VM code and spill frame exceed 4096 RAM words.");
        return new(assembly, image, frame);
    }
}
