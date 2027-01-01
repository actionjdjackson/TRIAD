namespace Triad.TernaryVm.M1;

/// <summary>
/// Fetch/decode execution paths for the M1 processor, including ordinary arithmetic, data
/// access, branches and SYS dispatch.
/// </summary>
internal sealed partial class M1Processor
{
    // Execute exactly the fetched word. The trusted scheduler, not the guest,
    // chooses the context and controls recovery.
    /// <summary>
    /// Admit and charge a scheduled instruction attempt, fetch and decode its word, then
    /// execute or stop at the appropriate fault; scheduling and recovery remain trusted
    /// controls.
    /// </summary>
    /// <returns>Execution status for the attempt, including success, fetch/decode rejection or operation trap.</returns>
    internal M1ExecutionStatus TryStep()
    {
        var status = BeginAttempt(out var caller, out long word);
        if (status != M1ExecutionStatus.Success) return status;
        var c = caller!;
        status = M1Instruction.Decode(word, out var op);
        if (status != M1ExecutionStatus.Success) return FinishAttempt(c, status);
        switch (op.Opcode)
        {
            case M1Opcode.Halt:
                c.Halted = true;
                return M1ExecutionStatus.Success;
            case M1Opcode.Branch:
            case M1Opcode.BranchZero:
            case M1Opcode.BranchNegative:
            case M1Opcode.BranchPositive:
                return Branch(c, op);
            case M1Opcode.SystemCall:
                return ExecuteSystemCall(c, op.Immediate);
            default:
                return FinishAttempt(c, Execute(c, op));
        }
    }

    // Trusted single-context run loop. No automatic recovery or scheduling.
    /// <summary>
    /// Run the currently scheduled context until halt or a non-successful step; never
    /// automatically switch contexts or recover faults.
    /// </summary>
    /// <returns>Success on halt, or the first guest-state or execution rejection.</returns>
    internal M1ExecutionStatus TryRun()
    {
        var status = Guest(out var c);
        if (status != M1ExecutionStatus.Success) return status;
        do
        {
            status = TryStep();
            if (status != M1ExecutionStatus.Success) return status;
        } while (!c!.Halted);
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Read a numeric register operand, denying owning tokens; borrowed encodings grant no
    /// additional raw-memory authority.
    /// </summary>
    /// <param name="c">Scheduled context containing the register bank.</param>
    /// <param name="register">Decoded register index.</param>
    /// <param name="word">Receives numeric word on success; zero if an owning token prohibits numeric use.</param>
    /// <returns>Success or AccessDenied.</returns>
    private static M1ExecutionStatus ReadNumeric(Context c, int register, out long word)
    {
        word = 0;
        var r = c.Registers[register];
        if (r.Owner is not null) return M1ExecutionStatus.AccessDenied;
        // A borrowed integer encoding confers no authority to raw operations.
        word = r.Word;
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Test the branch condition and validate an executable taken target before updating PC;
    /// otherwise advance normally.
    /// </summary>
    /// <param name="c">Scheduled caller executing the branch.</param>
    /// <param name="op">Decoded branch opcode, condition register and signed relative displacement.</param>
    /// <returns>Status of the branch condition read or target fetch; success selects the taken or next PC.</returns>
    private static M1ExecutionStatus Branch(Context c, M1Instruction op)
    {
        if (op.Opcode != M1Opcode.Branch)
        {
            var status = ReadNumeric(c, op.A, out long value);
            if (status != M1ExecutionStatus.Success) return FinishAttempt(c, status);
            bool taken = op.Opcode switch
            {
                M1Opcode.BranchZero => value == 0,
                M1Opcode.BranchNegative => value < 0,
                _ => value > 0
            };
            if (!taken) return FinishAttempt(c, M1ExecutionStatus.Success);
        }
        long target = c.Pc + 1 + op.Immediate;
        var check = FromMemory(c.Memory.TryFetch(target, out _));
        if (check != M1ExecutionStatus.Success) return FinishAttempt(c, check);
        c.Pc = target;
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Dispatch non-control instructions to checked scalar, stack, memory, field, float and
    /// explicit-trap handlers.
    /// </summary>
    /// <param name="c">Scheduled context executing an admitted instruction.</param>
    /// <param name="op">Decoded non-branch, non-SYS instruction.</param>
    /// <returns>Operation status before the common attempt completion.</returns>
    private static M1ExecutionStatus Execute(Context c, M1Instruction op)
    {
        switch (op.Opcode)
        {
            case M1Opcode.LoadImmediate:
                return WriteNumeric(c, op.D, op.Immediate);
            case M1Opcode.Move:
                return MoveRegister(c, op.A, op.D);
            case M1Opcode.Load:
            case M1Opcode.Store:
            case M1Opcode.LoadStack:
            case M1Opcode.StoreStack:
                return AccessMemory(c, op);
            case M1Opcode.AdjustStack:
                return FromMemory(c.Memory.TryResizeStack(c.Memory.StackPointer + op.Immediate));
            case M1Opcode.CheckWidth:
                if (op.Immediate is < 1 or > 27) return M1ExecutionStatus.InvalidEncoding;
                var check = ReadNumeric(c, op.D, out long value);
                if (check != M1ExecutionStatus.Success) return check;
                return Math.Abs(value) <= M1Instruction.Maximum((int)op.Immediate)
                    ? M1ExecutionStatus.Success : M1ExecutionStatus.ArithmeticOverflow;
            case M1Opcode.Float:
                return ExecuteFloat(c, op);
            case M1Opcode.Trap:
                return op.Immediate switch
                {
                    1 => M1ExecutionStatus.ExplicitTrap,
                    2 => M1ExecutionStatus.TirInstructionLimit,
                    10 => M1ExecutionStatus.InvalidAllocationSize,
                    11 => M1ExecutionStatus.MemoryLimitExceeded,
                    12 => M1ExecutionStatus.IndexOutOfBounds,
                    13 => M1ExecutionStatus.BufferTypeMismatch,
                    _ => M1ExecutionStatus.InvalidEncoding
                };
            default:
                return Arithmetic(c, op);
        }
    }

    // Author-approved M1 family 6, operations 1–10.
    internal const long CopyWordsSelector = 4375;

    /// <summary>
    /// Dispatch SYS 13 family-six selectors, reject the old raw bridge and validate positive
    /// copy request operands before protected entry.
    /// </summary>
    /// <param name="c">Scheduled caller of the SYS instruction.</param>
    /// <param name="service">Decoded immediate system-call number; family 6 uses SYS 13 with selector in r5.</param>
    /// <returns>Status of selector/operand checks or protected service completion.</returns>
    private M1ExecutionStatus ExecuteSystemCall(Context c, long service)
    {
        if (service != 13) return FinishAttempt(c, M1ExecutionStatus.InvalidSystemCall);
        if (c.Registers[5].Word == 2203) return FinishAttempt(c, M1ExecutionStatus.PrivilegeViolation);
        var status = ReadNumeric(c, 5, out long selector);
        if (status != M1ExecutionStatus.Success) return FinishAttempt(c, status);
        if (selector is >= CreateSharedSelector and <= AcquireSelector)
            return ExecuteShared(c, selector);
        if (selector is PlacePagesSelector or CollectPlacementSelector) return ExecutePlacement(c, selector);
        if (selector == AssignQuotaSelector) return ExecuteAssignQuota(c);
        if (selector != CopyWordsSelector) return ExecuteOwnershipService(c, selector);
        // Count shape is a request-stage check; zero-span extent receipts
        // have no guest representation yet. Raw owning inputs are forbidden.
        status = ReadNumeric(c, 3, out long count);
        if (status != M1ExecutionStatus.Success) return FinishAttempt(c, status);
        if (count <= 0) return FinishAttempt(c, M1ExecutionStatus.InvalidSystemCall);
        status = ReadNumeric(c, 0, out long source);
        if (status != M1ExecutionStatus.Success) return FinishAttempt(c, status);
        status = ReadNumeric(c, 2, out long destination);
        if (status != M1ExecutionStatus.Success) return FinishAttempt(c, status);
        status = EnterAfterAttempt(c, new(M1HostService.Copy, source, destination, count), out var ticket);
        return status == M1ExecutionStatus.Success ? TryCompleteService(ticket, []) : status;
    }

    /// <summary>
    /// Resolve stack-relative or base-plus-displacement memory operands, preflight
    /// reads/stores and publish a numeric load only after successful access.
    /// </summary>
    /// <param name="c">Scheduled context with private root and register bank.</param>
    /// <param name="op">Decoded load or store with register or SP-relative displacement.</param>
    /// <returns>Status of operand authority, address translation and memory access or numeric destination write.</returns>
    private static M1ExecutionStatus AccessMemory(Context c, M1Instruction op)
    {
        bool stack = op.Opcode is M1Opcode.LoadStack or M1Opcode.StoreStack;
        bool store = op.Opcode is M1Opcode.Store or M1Opcode.StoreStack;
        long address = op.Immediate, word = 0;
        if (store)
        {
            var status = ReadNumeric(c, op.D, out word);
            if (status != M1ExecutionStatus.Success) return status;
        }
        if (!stack)
        {
            var status = ReadNumeric(c, op.A, out long basis);
            if (status != M1ExecutionStatus.Success) return status;
            if (!M1ContextMemory.TryAddress(basis, op.Immediate, out int absolute))
                return M1ExecutionStatus.MemoryBounds;
            address = absolute;
        }
        if (store)
            return FromMemory(stack ? c.Memory.TryWriteStack(address, word) : c.Memory.TryWrite(address, word));

        // Source read is nonmaterializing. Only after it succeeds may a numeric
        // destination overwrite be attempted.
        var read = FromMemory(stack ? c.Memory.TryReadStack(address, out word) : c.Memory.TryRead(address, out word));
        return read != M1ExecutionStatus.Success ? read : WriteNumeric(c, op.D, word);
    }

    /// <summary>
    /// Compute exact checked host-reference integer or field operations, validating operand
    /// authority and signed word range before destination overwrite.
    /// </summary>
    /// <param name="c">Scheduled caller supplying scalar registers.</param>
    /// <param name="op">Decoded integer or trit-field operation with width or displacement fields as applicable.</param>
    /// <returns>Success or numeric authority, arithmetic overflow, zero-divisor or destination ownership status.</returns>
    private static M1ExecutionStatus Arithmetic(Context c, M1Instruction op)
    {
        var status = ReadNumeric(c, op.A, out long a);
        if (status != M1ExecutionStatus.Success) return status;
        long b = op.Immediate;
        if (op.Opcode is M1Opcode.Add or M1Opcode.Subtract or M1Opcode.Multiply or M1Opcode.Divide or
            M1Opcode.Remainder or M1Opcode.Compare)
        {
            status = ReadNumeric(c, op.B, out b);
            if (status != M1ExecutionStatus.Success) return status;
        }
        if (op.Opcode == M1Opcode.Field)
        {
            Span<sbyte> source = stackalloc sbyte[27];
            M1Instruction.Digits(a, source);
            int start = 27 - op.Start - op.Width;
            if (op.FieldFunction == -1)
                return WriteNumeric(c, op.D, M1Instruction.Value(source.Slice(start, op.Width)));
            if (Math.Abs(a) > M1Instruction.Maximum(op.Width)) return M1ExecutionStatus.ArithmeticOverflow;
            status = ReadNumeric(c, op.D, out long before);
            if (status != M1ExecutionStatus.Success) return status;
            Span<sbyte> destination = stackalloc sbyte[27];
            M1Instruction.Digits(before, destination);
            source[(27 - op.Width)..].CopyTo(destination.Slice(start, op.Width));
            return WriteNumeric(c, op.D, M1Instruction.Value(destination));
        }

        if (b == 0 && op.Opcode is M1Opcode.Divide or M1Opcode.Remainder)
            return M1ExecutionStatus.DivideByZero;
        // Exact host integer reference arithmetic, not modeled ALU latency.
        Int128 result = op.Opcode switch
        {
            M1Opcode.Add or M1Opcode.AddImmediate => (Int128)a + b,
            M1Opcode.Subtract => (Int128)a - b,
            M1Opcode.Negate => -(Int128)a,
            M1Opcode.Multiply => (Int128)a * b,
            M1Opcode.Divide => a / b,
            M1Opcode.Remainder => a % b,
            M1Opcode.MultiplyByThree => (Int128)a * 3,
            M1Opcode.Compare => a.CompareTo(b),
            _ => throw new InvalidOperationException("Unreachable decoded integer opcode.")
        };
        if (result < -M1LocalHandle.MaximumWord || result > M1LocalHandle.MaximumWord)
            return M1ExecutionStatus.ArithmeticOverflow;
        return WriteNumeric(c, op.D, (long)result);
    }
}
