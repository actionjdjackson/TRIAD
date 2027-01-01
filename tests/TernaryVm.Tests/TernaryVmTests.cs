using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains ternary vm behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TernaryVmTests
{
    /// <summary>Verifies instruction codec round trips every format behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void InstructionCodec_RoundTripsEveryFormat()
    {
        TernaryVmInstruction[] instructions =
        [
            new(TernaryVmOpcode.Halt),
            new(TernaryVmOpcode.LoadImmediate, 8, Immediate: -12345),
            new(TernaryVmOpcode.Move, 0, 8),
            new(TernaryVmOpcode.Add, 1, 2, 3),
            new(TernaryVmOpcode.AddImmediate, 4, 5, Immediate: -19),
            new(TernaryVmOpcode.Subtract, 1, 2, 3),
            new(TernaryVmOpcode.Negate, 4, 5),
            new(TernaryVmOpcode.Multiply, 1, 2, 3),
            new(TernaryVmOpcode.Divide, 1, 2, 3),
            new(TernaryVmOpcode.Remainder, 1, 2, 3),
            new(TernaryVmOpcode.MultiplyByThree, 4, 5),
            new(TernaryVmOpcode.Compare, 1, 2, 3),
            new(TernaryVmOpcode.Branch, Immediate: -23),
            new(TernaryVmOpcode.BranchZero, SourceA: 8, Immediate: 22),
            new(TernaryVmOpcode.BranchNegative, SourceA: 3, Immediate: -22),
            new(TernaryVmOpcode.BranchPositive, SourceA: 1, Immediate: 12),
            new(TernaryVmOpcode.Load, 4, 5, Immediate: -10),
            new(TernaryVmOpcode.Store, 4, 5, Immediate: 10),
            new(TernaryVmOpcode.CheckWidth, 8, Immediate: 27),
            new(TernaryVmOpcode.AdjustStack, Immediate: -15),
            new(TernaryVmOpcode.LoadStack, 0, Immediate: -1),
            new(TernaryVmOpcode.StoreStack, 8, Immediate: 0),
            new(TernaryVmOpcode.SystemCall, Immediate: 3),
            new(TernaryVmOpcode.Trap, Immediate: 2)
        ];

        foreach (TernaryVmInstruction instruction in instructions)
        {
            TritNumber word = TernaryVmInstructionCodec.Encode(instruction);
            Assert.AreEqual(27, word.Width);
            Assert.AreEqual(instruction, TernaryVmInstructionCodec.Decode(word));
        }
    }
    /// <summary>Verifies instruction codec rejects invalid opcode and reserved bits behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void InstructionCodec_RejectsInvalidOpcodeAndReservedBits()
    {
        var invalidOpcode = TritNumber.Parse(new string('0', 27));
        var opcodeError = Assert.ThrowsExactly<TernaryVmDecodeException>(
            () => TernaryVmInstructionCodec.Decode(invalidOpcode));
        Assert.AreEqual(TernaryVmTrap.InvalidOpcode, opcodeError.Trap);

        char[] digits = TernaryVmInstructionCodec.Encode(new(TernaryVmOpcode.Halt)).ToString().ToCharArray();
        digits[^1] = '+';
        var encodingError = Assert.ThrowsExactly<TernaryVmDecodeException>(
            () => TernaryVmInstructionCodec.Decode(TritNumber.Parse(new string(digits))));
        Assert.AreEqual(TernaryVmTrap.InvalidEncoding, encodingError.Trap);
    }
    /// <summary>Verifies assembler and image codec expand large immediate and round trip behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void AssemblerAndImageCodec_ExpandLargeImmediateAndRoundTrip()
    {
        const long value = 1_000_000_000_000;
        var assembler = new TernaryVmAssembler();
        TernaryVmImage image = assembler.Assemble(
            """
            LI r0, 1000000000000
            BR finish
            LI r0, 7
            finish:
            HALT
            """);

        Assert.IsGreaterThan(4, image.Words.Count);
        TernaryVmImage loaded = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(image));
        CollectionAssert.AreEqual(image.Words.ToArray(), loaded.Words.ToArray());

        var machine = new TernaryVmMachine(loaded);
        TernaryVmRunResult result = machine.Run(100);
        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        Assert.AreEqual(value, ToInt64(result.Result));
    }
    /// <summary>Verifies assembler rejects branch target outside image behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void Assembler_RejectsBranchTargetOutsideImage()
    {
        Assert.ThrowsExactly<FormatException>(() => new TernaryVmAssembler().Assemble("BR 0"));
        Assert.ThrowsExactly<FormatException>(() => TernaryVmImageCodec.Parse(
            TernaryVmImageCodec.Serialize(
                new TernaryVmImage([TernaryVmInstructionCodec.Encode(new(TernaryVmOpcode.Branch, Immediate: 0))]))));
    }
    /// <summary>Verifies machine executes branch and checked arithmetic behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void Machine_ExecutesBranchAndCheckedArithmetic()
    {
        TernaryVmImage image = new TernaryVmAssembler().Assemble(
            """
            LI r0, 0
            BRZ r0, target
            LI r0, 99
            target:
            LI r0, 40
            LI r1, 2
            ADD r2, r0, r1
            MOV r0, r2
            HALT
            """);

        TernaryVmRunResult result = new TernaryVmMachine(image).Run(20);

        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        Assert.AreEqual(42, ToInt64(result.Result));
        Assert.AreEqual(7, result.Snapshot.MachineSteps);
    }
    /// <summary>Verifies machine arithmetic overflow traps without writing destination behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void Machine_ArithmeticOverflowTrapsWithoutWritingDestination()
    {
        long maximum = (PowerOfThree(27) - 1) / 2;
        TernaryVmImage image = new TernaryVmAssembler().Assemble(
            $"""
            LI r0, {maximum}
            LI r1, 1
            LI r2, 9
            ADD r2, r0, r1
            HALT
            """);
        int addAddress = image.Words
            .Select((word, address) => (word, address))
            .Single(pair => TernaryVmInstructionCodec.Decode(pair.word).Opcode == TernaryVmOpcode.Add)
            .address;

        TernaryVmRunResult result = new TernaryVmMachine(image).Run(100);

        Assert.AreEqual(TernaryVmStopReason.Trapped, result.StopReason);
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, result.Snapshot.Trap);
        Assert.AreEqual(addAddress, result.Snapshot.ProgramCounter);
        Assert.AreEqual(9, ToInt64(result.Snapshot.Registers[2]));
    }
    /// <summary>Verifies machine checks narrow width and division by zero behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void Machine_ChecksNarrowWidthAndDivisionByZero()
    {
        TernaryVmImage widthImage = new TernaryVmAssembler().Assemble(
            """
            LI r0, 2
            CHK r0, 1
            HALT
            """);
        TernaryVmRunResult widthResult = new TernaryVmMachine(widthImage).Run(10);
        Assert.AreEqual(TernaryVmTrap.ArithmeticOverflow, widthResult.Snapshot.Trap);
        Assert.AreEqual(1, widthResult.Snapshot.ProgramCounter);

        TernaryVmImage divisionImage = new TernaryVmAssembler().Assemble(
            """
            LI r0, 1
            LI r1, 0
            DIV r2, r0, r1
            HALT
            """);
        TernaryVmRunResult divisionResult = new TernaryVmMachine(divisionImage).Run(10);
        Assert.AreEqual(TernaryVmTrap.DivideByZero, divisionResult.Snapshot.Trap);
        Assert.AreEqual(2, divisionResult.Snapshot.ProgramCounter);
    }
    /// <summary>Verifies machine loads and stores memory and stack words behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void Machine_LoadsAndStoresMemoryAndStackWords()
    {
        TernaryVmImage image = new TernaryVmAssembler().Assemble(
            """
            LI r0, 42
            LI r1, 100
            ST r0, r1, 0
            LD r2, r1, 0
            ADJSP -1
            STSP r2, 0
            LDSP r3, 0
            MOV r0, r3
            HALT
            """);

        var machine = new TernaryVmMachine(image);
        TernaryVmRunResult result = machine.Run(20);

        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        Assert.AreEqual(42, ToInt64(result.Result));
        Assert.AreEqual(42, ToInt64(machine.Snapshot(includeMemory: true).Memory[100]));
    }
    /// <summary>Verifies machine reports bounds traps behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void Machine_ReportsBoundsTraps()
    {
        TernaryVmImage memoryImage = new TernaryVmAssembler().Assemble(
            """
            LI r0, -1
            LD r1, r0, 0
            HALT
            """);
        TernaryVmRunResult memoryResult = new TernaryVmMachine(memoryImage).Run(10);
        Assert.AreEqual(TernaryVmTrap.MemoryBounds, memoryResult.Snapshot.Trap);

        TernaryVmImage stackImage = new TernaryVmAssembler().Assemble(
            """
            ADJSP -4096
            HALT
            """);
        TernaryVmRunResult stackResult = new TernaryVmMachine(stackImage).Run(10);
        Assert.AreEqual(TernaryVmTrap.StackBounds, stackResult.Snapshot.Trap);
    }
    /// <summary>Verifies machine monitor input output and exit use decimal abi behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void Machine_MonitorInputOutputAndExitUseDecimalAbi()
    {
        TernaryVmImage image = new TernaryVmAssembler().Assemble(
            """
            SYS 1
            SYS 2
            LI r0, 0
            SYS 3
            HALT
            """);
        using var input = new StringReader("-12\n");
        using var output = new StringWriter();

        TernaryVmRunResult result = new TernaryVmMachine(image, input, output).Run(10);

        Assert.AreEqual(TernaryVmStopReason.Exited, result.StopReason);
        Assert.AreEqual(0, result.Snapshot.ExitCode);
        Assert.AreEqual($"-12{Environment.NewLine}", output.ToString());
    }
    /// <summary>Verifies machine invalid decimal input sets status without changing value behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void Machine_InvalidDecimalInputSetsStatusWithoutChangingValue()
    {
        TernaryVmImage image = new TernaryVmAssembler().Assemble(
            """
            LI r0, 5
            SYS 1
            HALT
            """);
        using var input = new StringReader(" 12\n");

        TernaryVmRunResult result = new TernaryVmMachine(image, input, TextWriter.Null).Run(10);

        Assert.AreEqual(TernaryVmStopReason.Halted, result.StopReason);
        Assert.AreEqual(5, ToInt64(result.Snapshot.Registers[0]));
        Assert.AreEqual(2, ToInt64(result.Snapshot.Registers[1]));
    }
    /// <summary>Verifies machine monitor io failures trap at the system call behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void Machine_MonitorIoFailuresTrapAtTheSystemCall()
    {
        TernaryVmImage readImage = new TernaryVmAssembler().Assemble(
            """
            SYS 1
            HALT
            """);
        TernaryVmRunResult readResult = new TernaryVmMachine(readImage, new ThrowingReader()).Run(10);
        Assert.AreEqual(TernaryVmTrap.MonitorIoError, readResult.Snapshot.Trap);
        Assert.AreEqual(0, readResult.Snapshot.ProgramCounter);

        TernaryVmImage writeImage = new TernaryVmAssembler().Assemble(
            """
            SYS 2
            HALT
            """);
        TernaryVmRunResult writeResult = new TernaryVmMachine(writeImage, output: new ThrowingWriter()).Run(10);
        Assert.AreEqual(TernaryVmTrap.MonitorIoError, writeResult.Snapshot.Trap);
        Assert.AreEqual(0, writeResult.Snapshot.ProgramCounter);
    }
    /// <summary>Verifies machine instruction limit can resume behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MachineInstructionLimitCanResume()
    {
        TernaryVmImage image = new TernaryVmAssembler().Assemble(
            """
            loop:
            BR loop
            """);
        var machine = new TernaryVmMachine(image);

        TernaryVmRunResult first = machine.Run(3);
        TernaryVmRunResult second = machine.Run(2);

        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, first.StopReason);
        Assert.AreEqual(3, first.StepsExecuted);
        Assert.AreEqual(TernaryVmStopReason.VmInstructionLimit, second.StopReason);
        Assert.AreEqual(2, second.StepsExecuted);
        Assert.AreEqual(5, second.Snapshot.MachineSteps);
    }
    /// <summary>Verifies to int64 behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="number">The number the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long ToInt64(TritNumber number)
    {
        long result = 0;
        for (int position = number.Width - 1; position >= 0; position--)
            result = result * 3 + number.GetDigit(position);
        return result;
    }
    /// <summary>Verifies power of three behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="power">The power the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    private static long PowerOfThree(int power)
    {
        long result = 1;
        for (int i = 0; i < power; i++)
            result *= 3;
        return result;
    }
    /// <summary>Contains throwing reader behavior and validates the documented test or verification contract.</summary>
    
    private sealed class ThrowingReader : TextReader
    {
        /// <summary>Verifies read line behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
                public override string? ReadLine() => throw new IOException("Test input failure.");
    }
    /// <summary>Contains throwing writer behavior and validates the documented test or verification contract.</summary>
    
    private sealed class ThrowingWriter : TextWriter
    {
        /// <summary>Gets or sets the encoding value used by the surrounding test scenario.</summary>
                public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;
        /// <summary>Verifies write line behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        /// <param name="value">The value the scenario value supplied by this test or contract helper.</param>
                public override void WriteLine(string? value) => throw new IOException("Test output failure.");
    }
}
