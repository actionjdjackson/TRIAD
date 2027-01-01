using System.Globalization;
using System.Numerics;
using System.Text;

namespace Triad.Tir.Text;

/// <summary>Generates ordinary TIR programs from host data, not new interpreter opcodes.</summary>
public static class WorkloadPrograms
{
    /// <summary>
    /// Format a workload integer invariantly so generated source is independent of host
    /// locale.
    /// </summary>
    /// <param name="n">Exact integer from a workload parameter.</param>
    /// <returns>Invariant decimal string for generated IR.</returns>
    private static string Literal(BigInteger n) => n.ToString(CultureInfo.InvariantCulture);
    /// <summary>
    /// Load the named embedded TIR workload template.
    /// </summary>
    /// <param name="name">Stem of the embedded workload text resource.</param>
    /// <returns>Contents of the named TIR template.</returns>
    /// <exception cref="InvalidOperationException">The embedded resource is absent.</exception>
    private static string Template(string name)
    {
        using var stream = typeof(WorkloadPrograms).Assembly.GetManifestResourceStream($"TIR.Text.Workloads.{name}.txt")
            ?? throw new InvalidOperationException($"Missing workload template {name}.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
    /// <summary>
    /// Build the generated entry prefix that allocates and initializes the workload's typed
    /// buffer.
    /// </summary>
    /// <param name="values">Ordered initial ti&lt;32&gt; workload values.</param>
    /// <returns>Builder containing entry header, buffer allocation and initialized cells.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The item count exceeds the admitted limit.</exception>
    /// <exception cref="OverflowException">An item does not fit ti&lt;32&gt;.</exception>
    private static StringBuilder ArrayStart(IReadOnlyList<BigInteger> values)
    {
        if (values.Count > 265720) throw new ArgumentOutOfRangeException(nameof(values));
        var b = new StringBuilder("func @workload() -> ti<32> {\nentry:\n");
        b.AppendLine("%zero: ti<12> = const 0\n%one: ti<12> = const 1");
        b.AppendLine($"%count: ti<12> = const {values.Count}\n%items: buf<ti<32>> = mem.alloc %count");
        for (int i = 0; i < values.Count; i++)
        {
            TirValue.Create(TirType.Ti(32), values[i]);
            b.AppendLine($"%index{i}: ti<12> = const {i}\n%value{i}: ti<32> = const {Literal(values[i])}\nmem.store %items, %index{i}, %value{i}");
        }
        return b;
    }
    /// <summary>
    /// Append the result extraction and entry terminator to the generated workload text.
    /// </summary>
    /// <param name="b">Builder containing the workload and its control-flow template.</param>
    /// <param name="count">Original item count.</param>
    /// <param name="resultIndex">Zero-based result position; zero is the only allowed index for empty input.</param>
    /// <returns>Complete TIR source returning the selected item or zero if empty.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The result index is not valid for the input count.</exception>
    private static string Finish(StringBuilder b, int count, int resultIndex)
    {
        if (resultIndex < 0 || (count > 0 && resultIndex >= count) || (count == 0 && resultIndex != 0))
            throw new ArgumentOutOfRangeException(nameof(resultIndex));
        b.AppendLine("done:");
        if (count == 0) b.AppendLine("%answer: ti<32> = const 0");
        else b.AppendLine($"%resultIndex: ti<12> = const {resultIndex}\n%answer: ti<32> = mem.load %items, %resultIndex");
        return b.AppendLine("ret %answer\n}").ToString();
    }
    /// <summary>
    /// Generate a deterministic partition workload from explicit initial values, pivot and
    /// requested result position.
    /// </summary>
    /// <param name="values">Initial ti&lt;32&gt; buffer elements in input order.</param>
    /// <param name="pivot">Exact ti&lt;32&gt; pivot value.</param>
    /// <param name="resultIndex">Zero-based position to read after partition; zero for empty input.</param>
    /// <returns>Complete textual TIR workload.</returns>
    public static string Partition(IReadOnlyList<BigInteger> values, BigInteger pivot, int resultIndex = 0)
    {
        TirValue.Create(TirType.Ti(32), pivot);
        var b = ArrayStart(values);
        b.AppendLine($"%lo: ti<12> = const 0\n%hi: ti<12> = tsub.checked %count, %one\n%pivot: ti<32> = const {Literal(pivot)}");
        b.Append(Template("partition")).AppendLine("partition_done:\n    br done");
        return Finish(b, values.Count, resultIndex);
    }
    /// <summary>
    /// Generate a deterministic quicksort workload from supplied values and result position.
    /// </summary>
    /// <param name="values">Initial ti&lt;32&gt; buffer elements in input order.</param>
    /// <param name="resultIndex">Zero-based position to read after sorting; zero for empty input.</param>
    /// <returns>Complete textual TIR workload.</returns>
    public static string Quicksort(IReadOnlyList<BigInteger> values, int resultIndex = 0)
    {
        var b = ArrayStart(values);
        b.Append(Template("sort-start")).Append(Template("partition")).Append(Template("sort-end"));
        return Finish(b, values.Count, resultIndex);
    }

    // Values are nonnegative so -1 (missing) and -2 (pool full) are unambiguous.
    /// <summary>
    /// Generate a deterministic tree insert-and-lookup program over UTF-16 code-unit keys,
    /// explicit node pool capacity and nonnegative integer values.
    /// </summary>
    /// <param name="entries">Ordered input key/value entries with nonempty keys and nonnegative ti&lt;32&gt; values.</param>
    /// <param name="query">Lookup key represented by UTF-16 code units.</param>
    /// <param name="capacity">Optional node pool capacity including sentinel node zero; default is total key code units plus one.</param>
    /// <returns>Complete textual TIR program whose execution returns the lookup value, missing sentinel minus one or exhausted sentinel minus two.</returns>
    /// <exception cref="ArgumentNullException">The query is null.</exception>
    /// <exception cref="ArgumentException">An input key is empty or a value is negative.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The node or index limits are exceeded.</exception>
    public static string Tree(IReadOnlyList<KeyValuePair<string, BigInteger>> entries, string query, int? capacity = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        int total = 0;
        foreach (var entry in entries)
        {
            if (string.IsNullOrEmpty(entry.Key)) throw new ArgumentException("Keys must be nonempty.", nameof(entries));
            TirValue.Create(TirType.Ti(32), entry.Value);
            if (entry.Value.Sign < 0) throw new ArgumentException("Tree example values must be nonnegative.", nameof(entries));
            total = checked(total + entry.Key.Length);
        }
        int pool = capacity ?? checked(total + 1);
        if (pool < 1 || pool > 265720 || total > 265719 || query.Length > 265720 || entries.Count > 265720)
            throw new ArgumentOutOfRangeException(nameof(capacity), "Node/index counts must fit ti<12>; capacity includes sentinel node zero.");
        var b = new StringBuilder("func @insert_and_lookup() -> ti<32> {\nentry:\n");
        b.AppendLine($"%zero: ti<12> = const 0\n%one: ti<12> = const 1\n%capacity: ti<12> = const {pool}");
        b.AppendLine($"%keyCount: ti<12> = const {entries.Count}\n%charCount: ti<12> = const {total}\n%queryLength: ti<12> = const {query.Length}");
        b.AppendLine("%keys: buf<ti<12>> = mem.alloc %charCount\n%offsets: buf<ti<12>> = mem.alloc %keyCount\n%lengths: buf<ti<12>> = mem.alloc %keyCount\n%inputValues: buf<ti<32>> = mem.alloc %keyCount\n%query: buf<ti<12>> = mem.alloc %queryLength");
        int serial = 0;
        // Emit the constant index/value and memory store instructions for a populated tree-
        // buffer cell.
        void Store(string buffer, int index, BigInteger value, string type = "ti<12>")
        {
            int id = serial++;
            b.AppendLine($"%idx{id}: ti<12> = const {index}\n%val{id}: {type} = const {Literal(value)}\nmem.store %{buffer}, %idx{id}, %val{id}");
        }
        int offset = 0;
        for (int key = 0; key < entries.Count; key++)
        {
            Store("offsets", key, offset); Store("lengths", key, entries[key].Key.Length);
            Store("inputValues", key, entries[key].Value, "ti<32>");
            foreach (char c in entries[key].Key) Store("keys", offset++, (int)c);
        }
        for (int i = 0; i < query.Length; i++) Store("query", i, (int)query[i]);
        return b.Append(Template("tree-insert")).AppendLine("}").ToString();
    }
}
