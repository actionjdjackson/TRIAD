using Triad.Tir;

var interpreter = new TirInterpreter();
foreach (int a in new[] { 2, 5, 9 })
    Console.WriteLine($"a={a}, result={interpreter.Run(Examples.Diamond(a)).Number}");
Console.WriteLine($"sum(1..10)={interpreter.Run(Examples.Sum(10)).Number}");
Console.WriteLine($"factorial(10)={interpreter.Run(Examples.Factorial(10)).Number}");
