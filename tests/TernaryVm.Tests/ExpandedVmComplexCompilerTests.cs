using System.Globalization;
using System.Numerics;
using Triad.Float;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;
using Triad.TernaryAlu;
using Triad.TernaryVm;

namespace TernaryVm.Tests;
/// <summary>Contains expanded vm complex compiler behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ExpandedVmComplexCompilerTests
{
    /// <summary>Verifies compare behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="program">The program the scenario value supplied by this test or contract helper.</param>
    /// <param name="budget">The budget the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        private static (TernaryVmArtifact Artifact, ExpandedVmMachine Machine, ExpandedVmSnapshot Snapshot)
        Compare(ValidatedProgram program, long budget = 100_000)
    {
        var expected = new TirInterpreter().Run(program, budget);
        var artifact = TernaryVmBackend.Compile(program, budget, expandedV6: true);
        var image = TernaryVmImageCodec.Parse(TernaryVmImageCodec.Serialize(artifact.Image));
        Assert.AreEqual(6, image.Version);
        var machine = new ExpandedVmMachine(image);
        Assert.AreEqual(TernaryVmStopReason.Halted, machine.Run(1_000_000));
        var snapshot = machine.Snapshot();
        Assert.IsNull(snapshot.Trap);
        Assert.IsNull(snapshot.AccessFault);
        CheckResult(expected, image, snapshot);
        Assert.AreEqual(snapshot.Layout.StackBase, snapshot.StackPointer);
        Assert.AreEqual(0, snapshot.StackPages);
        Assert.AreEqual(0, snapshot.StackFrames);
        Assert.AreEqual(0, snapshot.HeapFrames);
        return (artifact, machine, snapshot);
    }
    /// <summary>Verifies check result behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    /// <param name="image">The image the scenario value supplied by this test or contract helper.</param>
    /// <param name="snapshot">The snapshot the scenario value supplied by this test or contract helper.</param>
    
    private static void CheckResult(TirValue expected, TernaryVmImage image, ExpandedVmSnapshot snapshot)
    {
        if (expected.Complex is { } pair)
        {
            Assert.AreEqual(expected.Type == TirType.Complex ? TernaryVmResultFormat.Complex : TernaryVmResultFormat.ComplexP, image.ResultFormat);
            Assert.AreEqual(TernaryVmFloatCodec.EncodeReference(pair.Real).ToString(), snapshot.Registers[0].ToString());
            Assert.AreEqual(TernaryVmFloatCodec.EncodeReference(pair.Imaginary).ToString(), snapshot.Registers[1].ToString());
        }
        else if (expected.Float is { } scalar)
        {
            Assert.AreEqual(expected.Type == TirType.Tf(18, 9) ? TernaryVmResultFormat.F27Range : TernaryVmResultFormat.F27, image.ResultFormat);
            Assert.AreEqual(TernaryVmFloatCodec.EncodeReference(scalar).ToString(), snapshot.Registers[0].ToString());
        }
        else
        {
            Assert.AreEqual(TernaryVmResultFormat.Raw, image.ResultFormat);
            Assert.AreEqual(expected.Type == TirType.Void ? BigInteger.Zero : expected.Number,
                new BigInteger(TernaryVmInteger.ToInt64(snapshot.Registers[0])));
        }
    }
    /// <summary>Verifies source operations and loops execute both formats behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void SourceOperationsAndLoopsExecuteBothFormats()
    {
        foreach (string type in new[] { "complex", "complexp" })
        {
            foreach (string body in new[]
            {
                $"return {type}(3,4) + {type}(1,-2)",
                $"return {type}(3,4) - {type}(1,-2)",
                $"return {type}(3,4) * {type}(1,-2)",
                $"return {type}(3,4) / {type}(1,-2)",
                $"return -{type}(3,4)",
                $"return {type}(3,4).conjugate()",
                $"var z: {type} = {type}(1,2); for i in 1...5 {{ z = z * {type}(1,1) + {type}(2,-1) }} return z"
            })
            {
                var p = TriadCompiler.Compile($"func main() -> {type} {{ {body} }}").Validated;
                Compare(p);
            }
            foreach (string source in new[] {
                $"return {type}(3,4).real", $"return {type}(3,4).imag",
                $"return {type}(3,4).absSquared()",
                $"return {type}(3,4) == {type}(3,4)", $"return {type}(3,4) != {type}(3,-4)",
                $"return {type}(3,4) == {type}(3,-4)",
                $"return ({type}(3,4) / {type}(0,0)).real"
            }) Compare(TriadCompiler.Compile(source).Validated);
        }
        Compare(TriadCompiler.Compile("return complex(float.nan, 2) == complex(float.nan, 2)").Validated);
        Compare(TriadCompiler.Compile("return complex(float.nan, 2) != complex(float.nan, 2)").Validated);
        Compare(TriadCompiler.Compile("return complex(float.infinity, 2) + complex(1, 3)").Validated);
    }
    /// <summary>Verifies typed oracle returns every independent packed result behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void TypedOracleReturnsEveryIndependentPackedResult()
    {
        var rows = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "complex-oracle.tsv"));
        Assert.HasCount(172, rows);
        int checks = 0;
        foreach (string row in rows)
        {
            string[] f = row.Split('\t');
            var type = f[0] == "18" ? TirType.Complex : TirType.ComplexP;
            var mode = Enum.Parse<TieMode>(f[1]);
            var ops = new List<TirInstruction>();
            for (int i = 0; i < 4; i++)
            {
                string token = f[2 + i];
                FloatKind? special = token switch
                {
                    "nan" => FloatKind.NaN, "+inf" => FloatKind.PositiveInfinity,
                    "-inf" => FloatKind.NegativeInfinity, _ => null
                };
                if (special.HasValue) ops.Add(new FloatSpecialOp($"v{i}", type.Component, special.Value));
                else
                {
                    string[] pair = token.Split(':');
                    var value = TernaryFloat.Finite(type.Component.FloatFormat,
                        BigInteger.Parse(pair[0], CultureInfo.InvariantCulture), int.Parse(pair[1], CultureInfo.InvariantCulture));
                    ops.Add(new FloatConstOp($"v{i}", type.Component, value.ToExactRational(), mode));
                }
            }
            ops.Add(new ComplexOp("z", type, ComplexKind.Make, "v0", "v1"));
            ops.Add(new ComplexOp("w", type, ComplexKind.Make, "v2", "v3"));
            int index = 6;
            foreach (var kind in new[] { ComplexKind.Add, ComplexKind.Sub, ComplexKind.Mul,
                ComplexKind.Div, ComplexKind.Abs2, ComplexKind.Conj })
            {
                var result = kind == ComplexKind.Abs2 ? type.Component : type;
                var op = new ComplexOp("r", result, kind, "z",
                    kind is ComplexKind.Conj or ComplexKind.Abs2 ? null : "w",
                    kind == ComplexKind.Conj ? TieMode.EvenRank : mode);
                var program = TirValidator.Validate(new TirProgram("entry", result,
                    new Dictionary<string, TirBlock> { ["entry"] = new([], [..ops, op], new Return("r")) }));
                var (artifact, machine, snapshot) = Compare(program, 8);
                Assert.AreEqual(0L, TernaryVmInteger.ToInt64(snapshot.Registers[8]));
                Assert.IsGreaterThan(0, machine.ComplexMetrics.LargestVectorTrits);
                Assert.AreEqual(default(TernaryFloatAluMetrics), machine.FloatMetrics);
                int words = result.IsComplex ? 2 : 1;
                for (int word = 0; word < words; word++)
                {
                    Assert.AreEqual(Packed(f[index++], type.Component.FloatFormat),
                        new BigInteger(TernaryVmInteger.ToInt64(snapshot.Registers[word])), row);
                    checks++;
                }
                Assert.AreEqual(6, artifact.Image.Version);
            }
            Assert.AreEqual(f.Length, index);
        }
        Assert.AreEqual(1892, checks);
    }
    /// <summary>Verifies packed behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="token">The token the scenario value supplied by this test or contract helper.</param>
    /// <param name="format">The format the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
    
    // The independent oracle's exact significand/exponent tuples are packed
    // without evaluating a complex operation in either implementation.
    private static BigInteger Packed(string token, FloatFormat format)
    {
        BigInteger scale = BigInteger.Pow(3, format.P);
        BigInteger limit = (scale - 1) / 2;
        BigInteger special = (format.Emax + 1) * scale;
        if (token == "nan") return special;
        if (token == "+inf") return special + limit;
        if (token == "-inf") return special - limit;
        string[] pair = token.Split(':');
        return BigInteger.Parse(pair[0], CultureInfo.InvariantCulture) +
            BigInteger.Parse(pair[1], CultureInfo.InvariantCulture) * scale;
    }
    /// <summary>Verifies mixed width cycles duplicate arguments and all select arms behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MixedWidthCyclesDuplicateArgumentsAndAllSelectArms()
    {
        foreach (string type in new[] { "complex", "complexp" })
        {
            string component = type == "complex" ? "tf<18,9>" : "tf<21,6>";
            foreach (int condition in new[] { -1, 0, 1 })
            {
                var p = TirParser.ParseAndValidate($$"""
                    func @f() -> {{type}} {
                      entry:
                        %one: {{component}} = fconst 1,1,evenrank
                        %two: {{component}} = fconst 2,1,evenrank
                        %three: {{component}} = fconst 3,1,evenrank
                        %x: {{type}} = cx.make %one,%two
                        %y: {{type}} = cx.make %three,%one
                        %a: ti<12> = const 5
                        %b: ti<12> = const 9
                        %zero: ti<12> = const 0
                        %dec: ti<12> = const 1
                        %threeVisits: ti<12> = const 3
                        %pick: trit = const {{condition}}
                        br loop(%x,%a,%y,%b,%threeVisits)
                      loop(%p: {{type}},%i: ti<12>,%q: {{type}},%j: ti<12>,%n: ti<12>):
                        %c: trit = tcmp3 %n,%zero
                        switch3 %c,done,done,body
                      body:
                        %next: ti<12> = tsub.checked %n,%dec
                        br loop(%q,%j,%p,%i,%next)
                      done:
                        br choose(%p,%j,%q,%p,%i)
                      choose(%u: {{type}},%k: ti<12>,%v: {{type}},%w: {{type}},%l: ti<12>):
                        %z: {{type}} = tselect3 %pick,%u,%v,%w
                        %int: ti<12> = tsub.checked %l,%k
                        %f: {{component}} = itof %int,evenrank
                        %tail: {{type}} = cx.make %f,%f
                        %r: {{type}} = cx.add %z,%tail,evenrank
                        ret %r
                    }
                    """);
                var (artifact, _, _) = Compare(p);
                // There are 8 words on the largest edge, not five parameters.
                Assert.AreEqual(46, artifact.StackWords);
                StringAssert.Contains(artifact.Assembly, "CADD");
            }
        }
    }
    /// <summary>Verifies distinct select arms and mixed format edges behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void DistinctSelectArmsAndMixedFormatEdges()
    {
        foreach (int condition in new[] { -1, 0, 1 })
        {
            var p = TirParser.ParseAndValidate($$"""
                func @f() -> complexp {
                  entry:
                    %a: tf<21,6> = fconst 1,1,evenrank
                    %b: tf<21,6> = fconst 2,1,evenrank
                    %c: tf<21,6> = fconst 3,1,evenrank
                    %rp: tf<18,9> = fconst 7,1,evenrank
                    %x: complexp = cx.make %a,%b
                    %y: complexp = cx.make %b,%c
                    %z: complexp = cx.make %c,%a
                    %other: complex = cx.make %rp,%rp
                    %pick: trit = const {{condition}}
                    br mix(%x,%pick,%other,%y,%a,%z)
                  mix(%u: complexp,%p: trit,%o: complex,%v: complexp,%s: tf<21,6>,%w: complexp):
                    %chosen: complexp = tselect3 %p,%u,%v,%w
                    %real: tf<18,9> = cx.real %o
                    %converted: tf<21,6> = fconvert %real,evenrank
                    %tail: complexp = cx.make %converted,%s
                    %total: complexp = cx.add %chosen,%tail,evenrank
                    ret %total
                }
                """);
            Compare(p);
        }
        Compare(TriadCompiler.Compile("""
            func scale(z: complex, factor: float) -> complex { return factor * z }
            func main() -> bool {
                var z: complex = 0
                for i in 1...3 { z = z + complex(float(i), 1) }
                return scale(z, 2) == 12 + 6i
            }
            """).Validated);
    }
    /// <summary>Verifies multi page pair rotation resumes and releases its stack behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MultiPagePairRotationResumesAndReleasesItsStack()
    {
        const int count = 260;
        string defs = string.Join(" ", Enumerable.Range(0, count).Select(i =>
            $"%f{i}: tf<18,9> = fconst {i+1},1,evenrank %z{i}: complex = cx.make %f{i},%f{i}"));
        string args = string.Join(",", Enumerable.Range(0,count).Select(i => $"%z{i}"));
        string pars = string.Join(",", Enumerable.Range(0,count).Select(i => $"%p{i}: complex"));
        string rotated = string.Join(",", Enumerable.Range(0,count).Select(i => $"%p{(i+1)%count}"));
        var p = TirParser.ParseAndValidate($"func @f() -> complex {{ entry: {defs} " +
            $"%n: ti<12> = const 3 %one: ti<12> = const 1 %zero: ti<12> = const 0 br loop({args},%n) " +
            $"loop({pars},%left: ti<12>): %c: trit = tcmp3 %left,%zero switch3 %c,done,done,body " +
            $"body: %next: ti<12> = tsub.checked %left,%one br loop({rotated},%next) done: ret %p{count-2} }}");
        var (artifact, _, _) = Compare(p);
        Assert.AreEqual(count * 7 + 7, artifact.StackWords);
        var machine = new ExpandedVmMachine(artifact.Image);
        int peak = 0;
        for (int i = 0; i < 10_000 && machine.State != TernaryVmState.Halted; i++)
        {
            machine.Run(37);
            var snap = machine.Snapshot();
            Assert.IsNull(snap.Trap);
            peak = Math.Max(peak, snap.StackFrames);
        }
        Assert.AreEqual(TernaryVmState.Halted, machine.State);
        Assert.IsGreaterThan(1, peak);
        CheckResult(new TirInterpreter().Run(p), artifact.Image, machine.Snapshot());
        Assert.AreEqual(0, machine.Snapshot().StackFrames);
        Assert.AreEqual(machine.Layout.StackBase, machine.StackPointer);
    }
    /// <summary>Verifies exact tir budget and single instruction vm resumption behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ExactTirBudgetAndSingleInstructionVmResumption()
    {
        var p = TirParser.ParseAndValidate("""
            func @f() -> complex {
              entry: %x: tf<18,9> = fconst 1,1,evenrank
                %z: complex = cx.make %x,%x
                %r: complex = cx.mul %z,%z,evenrank
                ret %r
            }
            """);
        foreach (long budget in new long[] { 1, 2, 3, 4, 5 })
        {
            var artifact = TernaryVmBackend.Compile(p, budget, expandedV6: true);
            var whole = new ExpandedVmMachine(artifact.Image);
            var stop = whole.Run(10_000);
            var resumed = new ExpandedVmMachine(artifact.Image);
            for (int i = 0; i < 1000 && resumed.Run(1) == TernaryVmStopReason.VmInstructionLimit; i++) { }
            var a = whole.Snapshot(); var b = resumed.Snapshot();
            Assert.AreEqual(a.State, b.State);
            Assert.AreEqual(a.Trap, b.Trap);
            Assert.AreEqual(a.ProgramCounter, b.ProgramCounter);
            Assert.AreEqual(a.StackPointer, b.StackPointer);
            Assert.AreEqual(a.MachineSteps, b.MachineSteps);
            CollectionAssert.AreEqual(a.Registers.Select(r => r.ToString()).ToArray(), b.Registers.Select(r => r.ToString()).ToArray());
            Assert.AreEqual(whole.ComplexMetrics, resumed.ComplexMetrics);
            if (budget < 4)
            {
                Assert.ThrowsExactly<ExecutionLimitExceededException>(() => new TirInterpreter().Run(p, budget));
                Assert.AreEqual(TernaryVmStopReason.Trapped, stop);
                Assert.AreEqual(TernaryVmTrap.TirInstructionLimit, a.Trap);
            }
            else
            {
                Assert.AreEqual(TernaryVmStopReason.Halted, stop);
                CheckResult(new TirInterpreter().Run(p, budget), artifact.Image, a);
                Assert.AreEqual(budget - 4, TernaryVmInteger.ToInt64(a.Registers[8]));
            }
        }
    }
    /// <summary>Verifies pair crossing page boundary honors physical frame budget behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void PairCrossingPageBoundaryHonorsPhysicalFrameBudget()
    {
        const int page = ExpandedVmMemoryProfile.PageWords;
        const int frames = ExpandedVmMemoryProfile.FrameCount;
        // The pair begins one word before a page boundary: two input homes,
        // two pair words, then page-1 scalar homes; no branch staging.
        string defs = string.Join(" ", Enumerable.Range(0, page-1).Select(i => $"%v{i}: ti<2> = const 1"));
        var p = TirParser.ParseAndValidate("func @f() -> complex { entry: %a: tf<18,9> = fconst 2,1,evenrank " +
            "%b: tf<18,9> = fconst 3,1,evenrank %z: complex = cx.make %a,%b " + defs + " ret %z }");
        var artifact = TernaryVmBackend.Compile(p, expandedV6: true);
        Assert.AreEqual(page + 3, artifact.StackWords);
        // Executes a local helper step used by the surrounding test scenario.
                TernaryVmImage Pad(int imageFrames)
        {
            int count = imageFrames * page;
            Assert.IsGreaterThanOrEqualTo(artifact.Image.Words.Count, count);
            var halt = new TernaryVmAssembler().Assemble("HALT", 6).Words[0];
            return new TernaryVmImage(artifact.Image.Words.Concat(Enumerable.Repeat(halt, count - artifact.Image.Words.Count)),
                artifact.Image.EntryPoint, 6, artifact.Image.ResultFormat);
        }
        var exact = new ExpandedVmMachine(Pad(frames - 2));
        Assert.AreEqual(TernaryVmStopReason.Halted, exact.Run(100_000));
        var done = exact.Snapshot();
        CheckResult(new TirInterpreter().Run(p), artifact.Image, done);
        Assert.AreEqual(2, done.FreeFrames);
        Assert.AreEqual(0, done.StackFrames);

        var shortVm = new ExpandedVmMachine(Pad(frames - 1));
        ExpandedVmSnapshot before;
        do { before = shortVm.Snapshot(); shortVm.Step(); }
        while (shortVm.State == TernaryVmState.Running);
        var failed = shortVm.Snapshot();
        Assert.AreEqual(TernaryVmState.Trapped, failed.State);
        Assert.AreEqual(TernaryVmTrap.MemoryLimitExceeded, failed.Trap);
        Assert.AreEqual(ExpandedVmAccessFailure.FrameExhaustion, failed.AccessFault!.Value.Reason);
        Assert.AreEqual(failed.Layout.StackBase - page, failed.AccessFault!.Value.Address);
        Assert.AreEqual(TernaryVmOpcode.StoreStack, failed.AccessFault!.Value.Opcode);
        Assert.AreEqual(before.ProgramCounter, failed.ProgramCounter);
        Assert.AreEqual(before.StackPointer, failed.StackPointer);
        Assert.AreEqual(before.MachineSteps + 1, failed.MachineSteps);
        Assert.AreEqual(before.FreeFrames, failed.FreeFrames);
        CollectionAssert.AreEqual(before.Registers.Select(r => r.ToString()).ToArray(), failed.Registers.Select(r => r.ToString()).ToArray());
        // The preceding real-word store completed: this is not a pair-atomic
        // memory transaction. The faulting imaginary-word store publishes nothing.
        var previous = TernaryVmInstructionCodec.Decode(artifact.Image.Words[failed.ProgramCounter - 1], 6);
        Assert.AreEqual(TernaryVmOpcode.StoreStack, previous.Opcode);
        Assert.AreEqual(2L, previous.Immediate);
        Assert.AreEqual(0, failed.HeapFrames);
    }
    /// <summary>Verifies scalar capability remains explicit without identity profile behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ScalarCapabilityRemainsExplicitWithoutIdentityProfile()
    {
        var p = TriadCompiler.Compile("return complex(3,4)").Validated;
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p, expandedV5: true));
        Assert.ThrowsExactly<ArgumentException>(() => TernaryVmBackend.Compile(p, expandedV5: true, expandedV6: true));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p, expandedV6: true, reuseScalarSlots: true));
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(p, expandedV6: true, enableStringServices: true));
        var typed = TriadCompiler.Compile("func main(x: float) -> complex { return complex(x,2) }").Validated;
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(typed, expandedV6: true));
        var array = TriadCompiler.Compile("var a: [ti<12>] = [1,2]; return a[0]").Validated;
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(array, expandedV6: true));
        var print = TriadCompiler.Compile("print(complex(1,2)); return 0").Validated;
        Assert.ThrowsExactly<NotSupportedException>(() => TernaryVmBackend.Compile(print, expandedV6: true));
        var scalar = TriadCompiler.Compile("var s: ti<12> = 0; for i in 1...5 { s += i } return s").Validated;
        var v5 = TernaryVmBackend.Compile(scalar, expandedV5: true);
        var v6 = Compare(scalar).Artifact;
        CollectionAssert.AreEqual(v5.Image.Words.Select(w => w.ToString()).ToArray(), v6.Image.Words.Select(w => w.ToString()).ToArray());
        Assert.AreEqual(v5.StackWords, v6.StackWords);
    }
}
