using System.Numerics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains rebel6 compat register behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class Rebel6CompatRegisterTests
{
    /// <summary>Verifies pressure behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="count">The count the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static ValidatedProgram Pressure(int count)
    {
        string constants=string.Join(" ",Enumerable.Range(0,count).Select(i=>$"%v{i}: ti<12> = const {i+1}"));
        string sums=string.Join(" ",Enumerable.Range(1,count-1).Select(i=>$"%s{i}: ti<12> = tadd.checked %{(i==1?"v0":"s"+(i-1))},%v{i}"));
        return TirParser.ParseAndValidate($"func @f() -> ti<12> {{ entry: {constants} {sums} ret %s{count-1} }}");
    }
    /// <summary>Verifies cases behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static IEnumerable<(ValidatedProgram Program,BigInteger Expected)> Cases()
    {
        foreach(string source in TriadStructTests.NativePrograms().Take(4).Concat(TriadMethodTests.NativePrograms().Take(6)).Concat(TriadStructMemberTests.NativePrograms().Take(5)))
        {
            var program=Triad.Language.TriadCompiler.Compile(source).Validated;
            yield return (program,new TirInterpreter().Run(program).Number);
        }
        yield return (Pressure(20),210);
        string chain=string.Join(" ",Enumerable.Range(1,100).Select(i=>$"%v{i}: ti<12> = tadd.checked %v{i-1},%one"));
        yield return (TirParser.ParseAndValidate($"func @f() -> ti<12> {{ entry: %one: ti<12> = const 1 %v0: ti<12> = const 0 {chain} ret %v100 }}"),100);
        string dead=string.Join(" ",Enumerable.Range(0,50).Select(i=>$"%dead{i}: ti<12> = const {i}"));
        yield return (TirParser.ParseAndValidate($"func @f() -> ti<12> {{ entry: %keep: ti<12> = const 77 {dead} ret %keep }}"),77);
        // Three-register cycles, duplicate sources, and a value live across the backedge.
        foreach(int count in new[]{1,2,3,4})
            yield return (TirParser.ParseAndValidate($$"""
                func @rotate() -> ti<12> {
                entry: %a: ti<12> = const 1 %b: ti<12> = const 2 %c: ti<12> = const 3
                    %one: ti<12> = const 1 %z: ti<12> = const 0 %n: ti<12> = const {{count}}
                    br loop(%a,%b,%c,%n)
                loop(%x: ti<12>,%y: ti<12>,%w: ti<12>,%left: ti<12>):
                    %cmp: trit = tcmp3 %left,%z switch3 %cmp,exit,exit,body
                body: %next: ti<12> = tsub.checked %left,%one br loop(%y,%w,%x,%next)
                exit: br result(%x,%x)
                result(%p: ti<12>,%q: ti<12>): %sum: ti<12> = tadd.checked %p,%q ret %sum
                }
                """),2*(count%3+1));
    }
    /// <summary>Verifies reused registers preserve reference results and deterministic emission behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ReusedRegistersPreserveReferenceResultsAndDeterministicEmission()
    {
        foreach(var (program,expected) in Cases())
        {
            var artifact=Rebel6Rv32CompatBackend.Compile(program);
            Assert.AreEqual(expected,artifact.ExpectedValue!.Value.Number);
            Assert.AreEqual(artifact.Assembly,Rebel6Rv32CompatBackend.Emit(program));
        }
    }
}
