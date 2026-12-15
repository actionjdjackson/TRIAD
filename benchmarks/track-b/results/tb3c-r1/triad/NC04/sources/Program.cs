using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Triad.Language;
using Triad.Tir;

// Transport and execution driver. RuntimeBoundary.cs contains the authored
// checked construction and typed slot binding. The contract code is TRIAD.
try
{
    if (args.Length != 5) throw new ArgumentException("Usage: Tb3aHost TEMPLATE_DIR CONTRACT MODE A B");
    var (name, firstType, secondType, resultType) = RuntimeBoundary.Describe(args[1], args[2]);
    var a = BigInteger.Parse(args[3], CultureInfo.InvariantCulture);
    var b = BigInteger.Parse(args[4], CultureInfo.InvariantCulture);
    var path = Path.Combine(args[0], name + ".triad");
    // Fixed source, identical for every input to this mode. Raw values never
    // become source literals. Compilation and validation errors are not traps.
    var compilation = TriadCompiler.Compile(File.ReadAllText(path), path);
    if (compilation.Program.ReturnType != resultType)
        throw new InvalidOperationException("Unexpected result type in template.");
    ValidatedProgram bound;
    try { bound = RuntimeBoundary.Bind(compilation.Program, firstType, secondType, a, b); }
    catch (RejectedInputException e)
    {
        Reply("reject-input", "construction", null, [], e.Message);
        return 0;
    }
    using var trace = new StringWriter(CultureInfo.InvariantCulture) { NewLine = "\n" };
    TirValue value;
    try { value = new TirInterpreter().Run(bound, output: trace); }
    catch (OverflowException e) when (Regex.IsMatch(e.Message, @"\AValue -?\d+ does not fit ti<2>\.\z"))
    {
        Reply("overflow", "execution", null, Lines(trace), e.Message);
        return 0;
    }
    if (value.Type != resultType) throw new InvalidOperationException("Unexpected runtime result type.");
    Reply("ok", "execution", value.Type == TirType.Void ? null : (int?)checked((int)value.Number), Lines(trace), null);
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine(e);
    return 2;
}

static string[] Lines(StringWriter writer)
{
    string text = writer.ToString();
    if (text.Length == 0) return [];
    if (!text.EndsWith('\n')) throw new InvalidOperationException("Incomplete trace line.");
    return text[..^1].Split('\n');
}
static void Reply(string status, string stage, int? value, string[] trace, string? diagnostic) =>
    Console.WriteLine(JsonSerializer.Serialize(new { status, stage, value, trace, diagnostic }));
