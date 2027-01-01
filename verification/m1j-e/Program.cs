using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

// External warm driver. Bind once, then call the published public CLI directly.
var path = Path.GetFullPath(args[0]);
var resolver = new AssemblyDependencyResolver(path);
AssemblyLoadContext.Default.Resolving += (context, name) =>
    resolver.ResolveAssemblyToPath(name) is { } file ? context.LoadFromAssemblyPath(file) : null;
var cli = AssemblyLoadContext.Default.LoadFromAssemblyPath(path).GetType("M1Cli", true)!;
var invoke = cli.GetMethod("MainEntry")!.CreateDelegate<Func<string[], TextWriter, int>>();
string[] command = args.Skip(2).ToArray();
// Executes a local helper step used by the surrounding test scenario.
void Run()
{
    if (invoke(command, TextWriter.Null) != 0) throw new InvalidOperationException("Guest failed.");
}
using (var output = new StringWriter())
{
    if (invoke(command, output) != 0 || output.ToString().Trim() != args[1])
        throw new InvalidOperationException(output.ToString());
}
for (int i = 0; i < 3; i++) Run();
const int count = 8;
long before = GC.GetAllocatedBytesForCurrentThread();
long start = Stopwatch.GetTimestamp();
for (int i = 0; i < count; i++) Run();
long ticks = Stopwatch.GetTimestamp() - start;
long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
using var process = Process.GetCurrentProcess();
Console.WriteLine(JsonSerializer.Serialize(new {
    ticks, frequency = Stopwatch.Frequency, count, allocated, peakBytes = process.PeakWorkingSet64
}));
/// <summary>Contains startup hook behavior and validates the documented test or verification contract.</summary>

// Only installed for a separate direct-launch diagnostic, never timed.
public static class StartupHook
{
    /// <summary>Verifies initialize behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
        public static void Initialize()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            string[] names = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.FullName!).Order(StringComparer.Ordinal).ToArray();
            File.WriteAllLines(Environment.GetEnvironmentVariable("TRIAD_MODULE_LOG")!, names);
        };
    }
}
