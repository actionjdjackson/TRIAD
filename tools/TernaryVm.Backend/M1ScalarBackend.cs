using System.Text;
using Triad.Tir;

namespace Triad.TernaryVm;

/// <summary>Compile scalar programs and bounded local buffers into an isolated M1 image.</summary>
public static class M1ScalarBackend
{
    /// <summary>
    /// Validate the isolated M1 scalar or bounded local-buffer subset, lower through shared
    /// VM emission and revalidate the encoded instruction allowlist before writing a
    /// profile-M1 image.
    /// </summary>
    /// <param name="validated">Validated input program in the supported scalar or bounded numeric-buffer subset.</param>
    /// <param name="maxInstructions">Positive maximum TIR instruction count emitted into guest budget checks.</param>
    /// <param name="lastUse">Enable the block-local lifetime and reusable owner-home profile instead of the single-block M2B1 restriction.</param>
    /// <returns>Strict TRIADVM 5 profile M1 textual image with validated encoded instructions; no program execution.</returns>
    /// <exception cref="NotSupportedException">A program operation, type, buffer lifetime or generated instruction is outside the supported M1 subset.</exception>
    public static string Compile(ValidatedProgram validated, long maxInstructions = 100_000, bool lastUse = false)
    {
        ArgumentNullException.ThrowIfNull(validated);
        var program = validated.Program;
        var allocations = program.Blocks.Values.SelectMany(b => b.Instructions).OfType<AllocOp>().ToArray();
        bool buffer = allocations.Length != 0;
        if (buffer)
        {
            if (!lastUse && (allocations.Length != 1 || program.Blocks.Count != 1 ||
                program.Blocks.Values.Single().Instructions.OfType<BufferCopyOp>().Count() > 1 ||
                program.Blocks.Values.Single().Terminator is not (Return or ReturnVoid) ||
                program.ReturnType.Kind == "buf"))
                throw new NotSupportedException("M2B1 requires one allocation and at most one copy in a single returning block.");
            foreach (var allocation in allocations)
            {
                var element = allocation.ResultType.ElementType!;
                if (!(element.IsScalar && element.Width <= 27 || element.IsFloat))
                    throw new NotSupportedException("M1 buffers require a one-word numeric element.");
            }
        }
        foreach (var block in program.Blocks.Values)
        {
            foreach (var parameter in block.Parameters)
                if (!parameter.Type.IsScalar && !parameter.Type.IsFloat)
                    throw new NotSupportedException($"M1 scalar backend cannot pass {parameter.Type}.");
            foreach (var op in block.Instructions)
            {
                if (buffer && op is (AllocOp or BufferCopyOp or LoadOp or StoreOp or LengthOp)) continue;
                if (op is Select3Op select && select.ResultType.Kind == "buf")
                    throw new NotSupportedException("M2B1 does not support selecting buffer references.");
                if (op is not (ConstOp or AddOp or SubOp or MulOp or DivOp or RemOp or NegOp
                    or ConvertOp or Cmp3Op or Select3Op or FloatConstOp or FloatSpecialOp
                    or FloatBinaryOp or FloatConvertOp or FloatCompareOp or FloatClassOp))
                    throw new NotSupportedException($"M1 scalar backend does not support {op.GetType().Name}.");
            }
        }

        // Share stack slots, edge copies and TIR budget accounting. Never invoke a VM.
        var image = (buffer ? TernaryVmBackend.CompileM1Buffer(validated, maxInstructions, lastUse)
                            : TernaryVmBackend.Compile(validated, maxInstructions)).Image;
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
        TernaryVmInstruction previous = default;
        foreach (var word in image.Words)
        {
            // Guard against future emitter changes introducing legacy services or absolute RAM.
            var op = TernaryVmInstructionCodec.Decode(word, image.Version);
            if (op.Opcode is TernaryVmOpcode.Load or TernaryVmOpcode.Store ||
                op.Opcode == TernaryVmOpcode.SystemCall && (!buffer || op.Immediate != 13 ||
                    previous is not { Opcode: TernaryVmOpcode.LoadImmediate, Destination: 5,
                        Immediate: 4378 or 4380 or 4381 or 4382 or 4383 or 4394 or 4395 or 4396 }) ||
                op.Opcode == TernaryVmOpcode.Trap && op.Immediate != 2 &&
                    (!buffer || op.Immediate is not (10 or 11 or 12)))
                throw new NotSupportedException($"Unexpected M1 scalar instruction {op.Opcode}.");
            previous = op;
            text.Append(word.ToString()).Append('\n');
        }
        return text.ToString();
    }
}
