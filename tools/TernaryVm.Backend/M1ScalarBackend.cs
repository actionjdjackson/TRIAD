using System.Text;
using Triad.Tir;

namespace Triad.TernaryVm;

/// <summary>Compile the common scalar instruction subset into an isolated M1 image.</summary>
public static class M1ScalarBackend
{
    public static string Compile(ValidatedProgram validated, long maxInstructions = 100_000)
    {
        ArgumentNullException.ThrowIfNull(validated);
        var program = validated.Program;
        foreach (var block in program.Blocks.Values)
        {
            foreach (var parameter in block.Parameters)
                if (!parameter.Type.IsScalar && !parameter.Type.IsFloat)
                    throw new NotSupportedException($"M1 scalar backend cannot pass {parameter.Type}.");
            foreach (var op in block.Instructions)
                if (op is not (ConstOp or AddOp or SubOp or MulOp or DivOp or RemOp or NegOp
                    or ConvertOp or Cmp3Op or Select3Op or FloatConstOp or FloatSpecialOp
                    or FloatBinaryOp or FloatConvertOp or FloatCompareOp or FloatClassOp))
                    throw new NotSupportedException($"M1 scalar backend does not support {op.GetType().Name}.");
        }

        // Share stack slots, edge copies and TIR budget accounting. Never invoke a VM.
        var image = TernaryVmBackend.Compile(validated, maxInstructions).Image;
        var text = new StringBuilder("TRIADVM 5\nprofile M1\n");
        text.Append(FormattableString.Invariant($"entry {image.EntryPoint}\n"));
        text.Append(image.ResultFormat switch
        {
            TernaryVmResultFormat.Raw => "",
            TernaryVmResultFormat.F27 => "result tf<21,6>\n",
            TernaryVmResultFormat.F27Range => "result tf<18,9>\n",
            _ => throw new NotSupportedException("Unsupported M1 scalar result.")
        });
        text.Append(FormattableString.Invariant($"words {image.Words.Count}\n"));
        foreach (var word in image.Words)
        {
            // Guard against future emitter changes introducing legacy services or absolute RAM.
            var op = TernaryVmInstructionCodec.Decode(word, image.Version);
            if (op.Opcode is TernaryVmOpcode.SystemCall or TernaryVmOpcode.Load or TernaryVmOpcode.Store ||
                op.Opcode == TernaryVmOpcode.Trap && op.Immediate != 2)
                throw new NotSupportedException($"Unexpected M1 scalar instruction {op.Opcode}.");
            text.Append(word.ToString()).Append('\n');
        }
        return text.ToString();
    }
}
