// Export reference TIR workload examples for interpreter and backend demonstrations.
// Optional argument: output directory (defaults to examples). Writes partition, quicksort and tree-insert TIR files.
// The fixed inputs make the generated examples deterministic; existing files of those names are replaced.
using System.Numerics;
using Triad.Tir.Text;

var output = Path.GetFullPath(args.Length == 0 ? "examples" : args[0]);
Directory.CreateDirectory(output);
BigInteger[] input = [4, -2, 4, 0, 9, 1, -2];
File.WriteAllText(Path.Combine(output, "partition.tir"), "// Partition around 1; returns the first partitioned element.\n" + WorkloadPrograms.Partition(input, 1));
File.WriteAllText(Path.Combine(output, "quicksort.tir"), "// Sort [4,-2,4,0,9,1,-2]; returns sorted element 6 (9).\n" + WorkloadPrograms.Quicksort(input, 6));
File.WriteAllText(Path.Combine(output, "tree-insert.tir"), "// Insert cat, car, dog, ca; update cat. Lookup cat -> 55.\n" + WorkloadPrograms.Tree(
    [new("cat",11), new("car",22), new("dog",33), new("ca",44), new("cat",55)], "cat"));
Console.WriteLine($"Exported partition.tir, quicksort.tir, tree-insert.tir to {output}");
