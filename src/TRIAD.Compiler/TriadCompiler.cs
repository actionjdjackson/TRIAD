using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Triad.Tir;
using Triad.Tir.Text;

namespace Triad.Language;

public sealed class TriadException(string source, int line, int column, string message)
    : Exception($"{source}({line},{column}): {message}");
public sealed record Compilation(TirProgram Program, ValidatedProgram Validated, string TirText);

public static class TriadCompiler
{
    public static Compilation Compile(string text, string source = "<input>")
    {
        ArgumentNullException.ThrowIfNull(text);
        return new Compiler(text, source).Compile();
    }

    private sealed record Token(string Text, int Line, int Column);
    private sealed record Expr(Token At, Expr? Left = null, Expr? Right = null);
    private sealed record Statement(Token At, string? Name = null, TirType? Type = null, bool Mutable = false,
        Expr? Value = null, List<Statement>? Body = null, List<Statement>? Else = null);
    private sealed record Binding(TirType Type, bool Mutable, string Value);
    private sealed class Block(string name)
    {
        public string Name = name;
        public List<string> Parameters = [];
        public List<string> Instructions = [];
        public string? Terminator;
    }
    private sealed class Compiler
    {
        private readonly string source;
        private readonly List<Token> tokens = [];
        private int position, depth, serial;
        private TirType returnType = TirType.Ti(12);
        private readonly List<Block> blocks = [];
        private Token Current => tokens[position];
        private TriadException Error(Token t, string message) => new(source,t.Line,t.Column,message);
        public Compiler(string text, string source)
        {
            this.source=source;
            if (text.Length > 100_000) throw new TriadException(source,1,1,"Source exceeds the v0.1 limit of 100,000 characters.");
            int line=1,column=1;
            var pattern=new Regex(@"\G(\s+|//[^\r\n]*|[A-Za-z_][A-Za-z_0-9]*|[0-9]+|->|<=|>=|==|!=|[{}();:,+*/%<>=\-])");
            for(int i=0;i<text.Length;)
            {
                var m=pattern.Match(text,i);
                if(!m.Success) throw new TriadException(source,line,column,$"Unexpected character '{text[i]}'. Character and string literals are not implemented yet.");
                string s=m.Value;
                if(!char.IsWhiteSpace(s[0]) && !s.StartsWith("//")) tokens.Add(new(s,line,column));
                foreach(char c in s) { if(c=='\n'){line++;column=1;} else column++; }
                i+=s.Length;
            }
            tokens.Add(new("<eof>",line,column));
        }
        private Token Take(){var t=Current;if(t.Text!="<eof>")position++;return t;}
        private bool Match(string s){if(Current.Text!=s)return false;Take();return true;}
        private Token Expect(string s){if(Current.Text!=s)throw Error(Current,$"Expected '{s}', found '{Current.Text}'.");return Take();}
        private Token Name()
        {
            var t=Take();
            if(!Regex.IsMatch(t.Text,@"^[A-Za-z_][A-Za-z_0-9]*$") || new[]{"fn","let","mut","if","else","while","return","trit","ti","char","string","true","false"}.Contains(t.Text))
                throw Error(t,"Expected a variable name (keywords are reserved).");
            return t;
        }
        private TirType Type()
        {
            if(Match("trit"))return TirType.Trit;
            Expect("ti");Expect("<");var width=Take();
            if(!int.TryParse(width.Text,out int n)||n is <1 or >256)throw Error(width,"Type width must be 1..256.");
            Expect(">");return TirType.Ti(n);
        }
        private void Enter(){if(++depth>128)throw Error(Current,"Nesting exceeds the v0.1 limit of 128.");}
        private List<Statement> Body()
        {
            Enter();Expect("{");var result=new List<Statement>();
            while(!Match("}"))
            {
                var at=Current;
                if(Match("let"))
                {
                    bool mutable=Match("mut");string name=Name().Text;Expect(":");var type=Type();Expect("=");var value=Expression();Expect(";");
                    result.Add(new(at,name,type,mutable,value));
                }
                else if(Match("if")||Match("while"))
                {
                    var condition=Expression();var body=Body();List<Statement>? other=null;
                    if(at.Text=="if"&&Match("else"))other=Body();
                    result.Add(new(at,Value:condition,Body:body,Else:other));
                }
                else if(Match("return")){var value=Expression();Expect(";");result.Add(new(at,Value:value));}
                else {string name=Name().Text;Expect("=");var value=Expression();Expect(";");result.Add(new(at,name,Value:value));}
            }
            depth--;return result;
        }
        private static int Precedence(string op)=>op switch {"==" or "!=" or "<" or "<=" or ">" or ">="=>1,"+" or "-"=>2,"*" or "/" or "%"=>3,_=>0};
        private Expr Expression(int minimum=1)
        {
            Enter();Expr left;
            if(Current.Text=="-"){var at=Take();left=new(at,Right:Expression(4));}
            else if(Match("(")){left=Expression();Expect(")");}
            else
            {
                var t=Take();
                if(!Regex.IsMatch(t.Text,@"^([0-9]+|[A-Za-z_][A-Za-z_0-9]*)$"))throw Error(t,"Expected an expression.");
                left=new(t);
            }
            while(Precedence(Current.Text)>=minimum)
            {
                var at=Take();left=new(at,left,Expression(Precedence(at.Text)+1));
            }
            depth--;return left;
        }
        private string Fresh()=>"%v"+serial++;
        private Block NewBlock(){var b=new Block("b"+blocks.Count);blocks.Add(b);return b;}
        private string Emit(Block b,TirType type,string op){string v=Fresh();b.Instructions.Add($"{v}: {type} = {op}");return v;}
        private TirType? Hint(Expr e,Dictionary<string,Binding> env)
        {
            // Iterative walk keeps long left-associated arithmetic expressions stack-safe.
            var pending=new Stack<Expr>();pending.Push(e);
            while(pending.Count>0){var x=pending.Pop();if(x.Left is null&&x.Right is null&&env.TryGetValue(x.At.Text,out var binding))return binding.Type;if(x.Right is not null)pending.Push(x.Right);if(x.Left is not null)pending.Push(x.Left);}
            return null;
        }
        private string Value(Expr e,TirType type,Dictionary<string,Binding> env,Block b,int nesting=0)
        {
            if(nesting>128)throw Error(e.At,"Expression exceeds the v0.1 lowering depth limit of 128.");
            if(e.Left is null && e.Right is null)
            {
                if(BigInteger.TryParse(e.At.Text,out var number))
                {
                    if(number>type.MaxValue)throw Error(e.At,$"Literal does not fit {type}.");
                    return Emit(b,type,$"const {number}");
                }
                if(!env.TryGetValue(e.At.Text,out var binding))throw Error(e.At,$"Unknown variable '{e.At.Text}'.");
                if(binding.Type!=type)throw Error(e.At,$"Expected {type}, found {binding.Type}; implicit conversions are not allowed.");
                return binding.Value;
            }
            if(e.Left is null && e.Right is { Left: null, Right: null } && BigInteger.TryParse(e.Right.At.Text,out var magnitude))
            {
                if(magnitude>type.MaxValue)throw Error(e.At,$"Literal does not fit {type}.");
                return Emit(b,type,$"const {-magnitude}");
            }
            if(type.Kind!="ti")throw Error(e.At,"Arithmetic requires ti<N>; numerical trit is distinct.");
            if(e.Left is null)return Emit(b,type,$"tneg.checked {Value(e.Right!,type,env,b,nesting+1)}");
            string op=e.At.Text switch {"+"=>"tadd.checked","-"=>"tsub.checked","*"=>"tmul.checked","/"=>"tdiv.checked","%"=>"trem",_=>throw Error(e.At,"Comparisons are only supported as if/while conditions.")};
            string a=Value(e.Left,type,env,b,nesting+1),c=Value(e.Right!,type,env,b,nesting+1);
            return Emit(b,type,$"{op} {a}, {c}");
        }
        private void Condition(Expr e,Dictionary<string,Binding> env,Block b,Block yes,Block no)
        {
            if(e.Left is null||e.Right is null||Precedence(e.At.Text)!=1)throw Error(e.At,"A condition must be a numeric comparison; trits are not Boolean conditions.");
            var type=Hint(e,env)??TirType.Ti(12);
            string a=Value(e.Left,type,env,b),c=Value(e.Right,type,env,b);
            // TIR compares ti<N> values. Both source operands have already been
            // checked as the same type; this internal conversion is lossless.
            if(type==TirType.Trit)
            {
                a=Emit(b,TirType.Ti(1),$"tconvert.checked {a}");
                c=Emit(b,TirType.Ti(1),$"tconvert.checked {c}");
            }
            string cmp=Emit(b,TirType.Trit,$"tcmp3 {a}, {c}");
            bool less=e.At.Text is "<" or "<=" or "!=",equal=e.At.Text is "==" or "<=" or ">=",greater=e.At.Text is ">" or ">=" or "!=";
            b.Terminator=$"switch3 {cmp}, {(less?yes:no).Name}, {(equal?yes:no).Name}, {(greater?yes:no).Name}";
        }
        private static string Target(Block b,IEnumerable<string> args)=>$"{b.Name}({string.Join(", ",args)})";
        private (Block? End,Dictionary<string,Binding> Env) Lower(List<Statement> statements,Dictionary<string,Binding> env,Block? current)
        {
            foreach(var s in statements)
            {
                if(current is null)throw Error(s.At,"Unreachable statement after return.");
                switch(s.At.Text)
                {
                    case "let":
                        if(env.ContainsKey(s.Name!))throw Error(s.At,$"Variable '{s.Name}' is already declared; shadowing is not supported.");
                        env.Add(s.Name!,new(s.Type!,s.Mutable,Value(s.Value!,s.Type!,env,current)));break;
                    case "return":current.Terminator="ret "+Value(s.Value!,returnType,env,current);current=null;break;
                    case "if":
                    {
                        var yes=NewBlock();var no=NewBlock();Condition(s.Value!,env,current,yes,no);
                        var a=Lower(s.Body!,new(env),yes);var b=Lower(s.Else??[],new(env),no);
                        if(a.End is null&&b.End is null){current=null;break;}
                        var join=NewBlock();var keys=env.Keys.ToArray();
                        // Only live paths contribute merge values; branch-local names stay local.
                        var changed=keys.Where(k=>a.End is not null&&b.End is not null&&a.Env[k].Value!=b.Env[k].Value).ToArray();
                        foreach(string k in keys)
                        {
                            if(changed.Contains(k)){string v=Fresh();join.Parameters.Add($"{v}: {env[k].Type}");env[k]=env[k] with {Value=v};}
                            else env[k]=(a.End is not null?a.Env:b.Env)[k];
                        }
                        if(a.End is not null)a.End.Terminator="br "+Target(join,changed.Select(k=>a.Env[k].Value));
                        if(b.End is not null)b.End.Terminator="br "+Target(join,changed.Select(k=>b.Env[k].Value));
                        current=join;break;
                    }
                    case "while":
                    {
                        var header=NewBlock();var body=NewBlock();var exit=NewBlock();
                        // Capture the incoming versions before installing loop-header parameters.
                        var keys=env.Where(kv=>kv.Value.Mutable).Select(kv=>kv.Key).ToArray();
                        current.Terminator="br "+Target(header,keys.Select(k=>env[k].Value));
                        foreach(string k in keys){string v=Fresh();header.Parameters.Add($"{v}: {env[k].Type}");env[k]=env[k] with {Value=v};}
                        Condition(s.Value!,env,header,body,exit);
                        var tail=Lower(s.Body!,new(env),body);
                        if(tail.End is not null)tail.End.Terminator="br "+Target(header,keys.Select(k=>tail.Env[k].Value));
                        current=exit;break;
                    }
                    default:
                        if(!env.TryGetValue(s.Name!,out var binding))throw Error(s.At,$"Unknown variable '{s.Name}'.");
                        if(!binding.Mutable)throw Error(s.At,$"Variable '{s.Name}' is immutable; declare it with 'let mut'.");
                        env[s.Name!]=binding with {Value=Value(s.Value!,binding.Type,env,current)};break;
                }
            }
            return (current,env);
        }
        public Compilation Compile()
        {
            Expect("fn");Expect("main");Expect("(");Expect(")");Expect("->");returnType=Type();
            var body=Body();Expect("<eof>");
            var result=Lower(body,new(StringComparer.Ordinal),NewBlock());
            if(result.End is not null)throw Error(tokens[^1],"Not every path returns a value.");
            var output=new StringBuilder($"func @main() -> {returnType} {{\n");
            foreach(var b in blocks)
            {
                output.AppendLine($"{b.Name}({string.Join(", ",b.Parameters)}):");
                foreach(string instruction in b.Instructions)output.AppendLine("    "+instruction);
                output.AppendLine("    "+(b.Terminator??throw new InvalidOperationException("Unterminated compiler block.")));
            }
            output.AppendLine("}");string text=output.ToString();var program=TirParser.Parse(text,source+" (generated TIR)");
            return new(program,TirValidator.Validate(program),text);
        }
    }
}
