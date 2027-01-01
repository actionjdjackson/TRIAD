using Microsoft.VisualStudio.TestTools.UnitTesting;
using Triad.Language;
using Triad.Tir;

namespace Tir.Tests;
/// <summary>Contains triad protocol behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class TriadProtocolTests
{
    /// <summary>Verifies constrained functions statically specialize for different structs behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        [TestMethod]
    public void ConstrainedFunctionsStaticallySpecializeForDifferentStructs()
    {
        const string source="""
            public protocol Reading {
                func read() -> ti<12>
            }
            struct First: Reading {
                public let value: ti<12>;
                public func read() -> ti<12> { return self.value; }
            }
            struct Second: Reading {
                public let value: ti<12>;
                public func read() -> ti<12> { return self.value + 1; }
            }
            func readValue<T: Reading>(item: T) -> ti<12> {
                let copy: T = item;
                return copy.read();
            }
            func identity<T: Reading>(item: T) -> T { return item; }
            func main() -> ti<12> {
                let first: First = identity(First(value: 4));
                return readValue(first) + readValue(identity(Second(value: 5)));
            }
            """;
        var compilation=TriadCompiler.Compile(source);
        Assert.AreEqual(10,(int)new TirInterpreter().Run(compilation.Validated).Number);
        Assert.DoesNotContain("call ",compilation.TirText);
    }
    /// <summary>Verifies protocol default methods dispatch through required methods behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ProtocolDefaultMethodsDispatchThroughRequiredMethods()
    {
        const string source="""
            public protocol Labelled {
                func value() -> ti<12>
                func label() -> string { return "item:{self.value()}"; }
            }
            struct Item: Labelled {
                public let amount: ti<12>;
                public func value() -> ti<12> { return self.amount; }
            }
            func render<T: Labelled>(item: T) -> string {
                return item.label();
            }
            func main() -> string {
                return render(Item(amount: 9));
            }
            """;
        var compilation=TriadCompiler.Compile(source);
        Assert.AreEqual("item:9",new TirInterpreter().Run(compilation.Validated).Text);
    }
    /// <summary>Verifies protocol default method can be overridden behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ProtocolDefaultMethodCanBeOverridden()
    {
        const string source="""
            protocol Greeting {
                func greeting() -> string { return "default"; }
            }
            struct Custom: Greeting {
                public let value: ti<12> = 1;
                public func greeting() -> string { return "custom"; }
            }
            func greet<T: Greeting>(item: T) -> string { return item.greeting(); }
            func main() -> string { return greet(Custom()); }
            """;
        Assert.AreEqual("custom",new TirInterpreter().Run(TriadCompiler.Compile(source).Validated).Text);
    }
    /// <summary>Verifies mutating requirements and default methods preserve receiver updates behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MutatingRequirementsAndDefaultMethodsPreserveReceiverUpdates()
    {
        const string source="""
            protocol Counter {
                mutating func increment() -> ti<12>
                mutating func twice() -> ti<12> {
                    self.increment();
                    return self.increment();
                }
            }
            struct Meter: Counter {
                public var value: ti<12> = 0;
                public mutating func increment() -> ti<12> {
                    self.value = self.value + 1;
                    return self.value;
                }
            }
            func run<T: Counter>(item: T) -> ti<12> {
                var copy: T = item;
                return copy.twice();
            }
            func main() -> ti<12> { return run(Meter()); }
            """;
        Assert.AreEqual(2,(int)new TirInterpreter().Run(TriadCompiler.Compile(source).Validated).Number);
    }
    /// <summary>Verifies imported protocol defaults can use conforming type requirements behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ImportedProtocolDefaultsCanUseConformingTypeRequirements()
    {
        const string protocolModule="""
            public protocol Identifiable {
                func id() -> ti<12>
                func description() -> string { return "item:{self.id()}"; }
            }
            """;
        const string source="""
            import Library
            struct Local: Library.Identifiable {
                public let value: ti<12> = 8;
                public func id() -> ti<12> { return self.value; }
            }
            func render<T: Library.Identifiable>(item: T) -> string {
                return item.description();
            }
            func main() -> string { return render(Local()); }
            """;
        var compilation=TriadCompiler.Compile(source,"Main.triad",_=>protocolModule);
        Assert.AreEqual("item:8",new TirInterpreter().Run(compilation.Validated).Text);
    }
    /// <summary>Verifies missing or mismatched requirements and unsatisfied constraints are rejected behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void MissingOrMismatchedRequirementsAndUnsatisfiedConstraintsAreRejected()
    {
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "protocol P { func value() -> ti<12> } struct Item: P { public let data: ti<12>; } func main() -> ti<12> { return 0; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "protocol P { func value() -> ti<12> } struct Item: P { public func value() -> bool { return true; } } func main() -> ti<12> { return 0; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "public protocol P { func value() -> ti<12> } struct Item: P { func value() -> ti<12> { return 1; } } func main() -> ti<12> { return 0; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "protocol P { mutating func value() -> ti<12> } struct Item: P { public func value() -> ti<12> { return 1; } } func main() -> ti<12> { return 0; }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "protocol P { func value() -> ti<12> } struct Item { let data: ti<12> = 1; public func value() -> ti<12> { return self.data; } } func use<T: P>(item: T) -> ti<12> { return item.value(); } func main() -> ti<12> { return use(Item()); }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            "protocol P { func value() -> ti<12>; func other() -> ti<12> { return self.data; } } struct Item: P { let data: ti<12> = 1; public func value() -> ti<12> { return self.data; } } func main() -> ti<12> { return 0; }"));
    }
    /// <summary>Verifies generic bodies cannot use members outside their protocol contract behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void GenericBodiesCannotUseMembersOutsideTheirProtocolContract()
    {
        const string prelude="""
            protocol P { func value() -> ti<12> }
            struct Item: P {
                public let data: ti<12> = 1;
                public func value() -> ti<12> { return self.data; }
                public func extra() -> ti<12> { return self.data; }
            }
            """;
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            prelude+"func use<T: P>(item: T) -> ti<12> { return item.extra(); } func main() -> ti<12> { return use(Item()); }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            prelude+"func identity<T: P>(item: T) -> T { return item; } func use<T: P>(item: T) -> ti<12> { return identity(item).extra(); } func main() -> ti<12> { return use(Item()); }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            prelude+"func use<T: P>(item: T) -> ti<12> { let copy: T = item; return copy.data; } func main() -> ti<12> { return use(Item()); }"));
        Assert.ThrowsExactly<TriadException>(()=>TriadCompiler.Compile(
            prelude+"func concrete(item: Item) -> ti<12> { return item.value(); } func use<T: P>(item: T) -> ti<12> { return concrete(item); } func main() -> ti<12> { return use(Item()); }"));
    }
}
