using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;
using Triad.Tir.Text;

namespace Tir.Tests;
/// <summary>Contains void enum integration behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class VoidEnumIntegrationTests
{
    private const string Library="""
        public enum Direction: ti<12> { reverse = -1, stable = 0, forward = 5 }
        func display(value: Direction) -> void {
            if value == Direction.stable { return }
            print(value.rawValue)
        }
        public func Show(value: Direction) -> void { display(value) }
        public func Check(raw: ti<12>) -> void {
            Direction.fromRaw(raw)
        }
        public func Decode(raw: ti<12>) -> Direction {
            Check(raw)
            return Direction.fromRaw(raw)
        }
        """;
    /// <summary>Verifies compile imported behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="raw">The raw the scenario value supplied by this test or contract helper.</param>
    /// <returns>The observed result, status or converted value for the exercised scenario.</returns>
        internal static Compilation CompileImported(int raw)=>TriadCompiler.Compile($$"""
        import Signals
        func main() -> void {
            Signals.Show(Signals.Decode({{raw}}))
            print("done")
        }
        ""","Main.triad",_=>Library);
    /// <summary>Verifies imported void calls preserve nominal parameters and bare return behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="raw">The raw the scenario value supplied by this test or contract helper.</param>
    /// <param name="expected">The expected the scenario value supplied by this test or contract helper.</param>
    
    [TestMethod]
    [DataRow(-1,"-1\ndone\n")]
    [DataRow(0,"done\n")]
    [DataRow(5,"5\ndone\n")]
    public void ImportedVoidCallsPreserveNominalParametersAndBareReturn(int raw,string expected)
    {
        var c=CompileImported(raw);
        foreach(var program in new[]{c.Validated,TirParser.ParseAndValidate(c.TirText)})
        {
            using var output=new StringWriter();
            Assert.AreEqual(TirValue.Void,new TirInterpreter().Run(program,output:output));
            Assert.AreEqual(expected,output.ToString().Replace("\r\n","\n"));
        }
    }
    /// <summary>Verifies discarded enum conversion still traps before later effects behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void DiscardedEnumConversionStillTrapsBeforeLaterEffects()
    {
        using var output=new StringWriter();
        var error=Assert.ThrowsExactly<InvalidEnumValueException>(()=>new TirInterpreter().Run(CompileImported(3).Validated,output:output));
        Assert.AreEqual(3,(int)error.Value);
        Assert.AreEqual("",output.ToString());
    }
    /// <summary>Verifies void calls cannot bypass nominal typing behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    /// <param name="statement">The statement the scenario value supplied by this test or contract helper.</param>
        [TestMethod]
    [DataRow("Signals.Show(5)")]
    [DataRow("Signals.Show(Other.forward)")]
    [DataRow("let x: Signals.Direction = Signals.Check(5)")]
    [DataRow("Signals.Show(Signals.Check(5))")]
    public void VoidCallsCannotBypassNominalTyping(string statement)
    {
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile("import Signals\nenum Other: ti<12> { forward = 5 }\nfunc main() -> void {\n"+statement+"\n}","Main.triad",_=>Library));
    }
    /// <summary>Verifies enum return context is restored after calling void helper behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void EnumReturnContextIsRestoredAfterCallingVoidHelper()
    {
        var c=TriadCompiler.Compile("import Signals\nfunc main() -> Signals.Direction { Signals.Check(5); return Signals.Decode(5) }","Main.triad",_=>Library);
        Assert.AreEqual(5,(int)new TirInterpreter().Run(c.Validated,output:TextWriter.Null).Number);
    }
}
