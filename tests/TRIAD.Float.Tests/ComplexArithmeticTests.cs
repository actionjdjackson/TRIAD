using System.Globalization;
using System.Numerics;
using C = Triad.Float.TernaryComplex;
using T = Triad.Float.TernaryFloat;

namespace Triad.Float.Tests;
/// <summary>Contains complex arithmetic behavior and validates the documented test or verification contract.</summary>

[TestClass]
public sealed class ComplexArithmeticTests
{
    private const TieMode Even = TieMode.EvenRank;
    /// <summary>Verifies fraction oracle matches encoded components behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void FractionOracleMatchesEncodedComponents()
    {
        var rows = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "cx2.tsv"));
        Assert.HasCount(172, rows);
        for (int i = 0; i < rows.Length; i++)
        {
            var fields = rows[i].Split('\t');
            int p = int.Parse(fields[0], CultureInfo.InvariantCulture);
            var format = new FloatFormat(p, 27 - p);
            var mode = Enum.Parse<TieMode>(fields[1]);
            // Executes a local helper step used by the surrounding test scenario.
                        T Input(int index)
            {
                var pair = fields[index].Split(':');
                return T.Finite(format, BigInteger.Parse(pair[0], CultureInfo.InvariantCulture),
                    int.Parse(pair[1], CultureInfo.InvariantCulture));
            }
            var x = new C(Input(2), Input(3));
            var y = new C(Input(4), Input(5));
            var sum = C.Add(x, y, mode);
            var diff = C.Subtract(x, y, mode);
            var product = C.Multiply(x, y, mode);
            var quotient = C.Divide(x, y, mode);
            var conjugate = x.Conjugate();
            T[] results = [sum.Real, sum.Imaginary, diff.Real, diff.Imaginary,
                product.Real, product.Imaginary, quotient.Real, quotient.Imaginary,
                x.AbsSquared(mode), conjugate.Real, conjugate.Imaginary];
            Assert.HasCount(results.Length + 6, fields);
            for (int j = 0; j < results.Length; j++)
            {
                var value = results[j];
                Assert.AreEqual(format, value.Format);
                string encoded = value.Kind switch
                {
                    FloatKind.PositiveInfinity => "+inf",
                    FloatKind.NegativeInfinity => "-inf",
                    FloatKind.Finite => FormattableString.Invariant($"{value.Significand}:{value.Exponent}"),
                    _ => "nan"
                };
                Assert.AreEqual(fields[6+j], encoded, $"CX2 row {i+1}, output {j+1}");
            }
        }
    }
    /// <summary>Verifies component specials and division behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ComponentSpecialsAndDivision()
    {
        foreach (var f in new FloatFormat[] { new(18,9), new(21,6) })
        {
            var zero = T.Finite(f, 0, f.Emin);
            var one = T.Finite(f, BigInteger.Pow(3, f.P-1), 0);
            var max = T.Finite(f, f.H, f.Emax);
            var inf = T.PositiveInfinity(f);
            var nan = T.NaN(f);
            var both = new C(one, one);
            var z = new C(zero, zero);
            var special = new C(inf, zero);
            var partial = C.Add(special, both, Even);
            Assert.IsTrue(C.NumericEquals(new C(inf, one), partial));
            Assert.IsTrue(C.NumericEquals(z, C.Divide(both, special, Even)));
            Assert.AreEqual(FloatKind.NegativeInfinity, new C(one, inf).Conjugate().Imaginary.Kind);
            Assert.AreEqual(FloatKind.NaN, C.Subtract(special, special, Even).Real.Kind);
            Assert.AreEqual(FloatKind.NaN, C.Multiply(special, special, Even).Imaginary.Kind);
            Assert.AreEqual(FloatKind.PositiveInfinity, special.AbsSquared(Even).Kind);
            var withNaN = new C(nan, one);
            Assert.IsFalse(C.NumericEquals(withNaN, withNaN));
            Assert.AreEqual(FloatKind.NaN, withNaN.AbsSquared(Even).Kind);
            foreach (var divisor in new C[] { z, withNaN, new(inf, nan) })
            {
                var q = C.Divide(both, divisor, Even);
                Assert.AreEqual(FloatKind.NaN, q.Real.Kind);
                Assert.AreEqual(FloatKind.NaN, q.Imaginary.Kind);
            }
            var ratio = C.Divide(special, both, Even);
            Assert.AreEqual(FloatKind.PositiveInfinity, ratio.Real.Kind);
            Assert.AreEqual(FloatKind.NegativeInfinity, ratio.Imaginary.Kind);
            Assert.AreEqual(FloatKind.NaN, C.Divide(special, special, Even).Real.Kind);
            // A finite max*max must not become infinity before subtraction.
            var prod = C.Multiply(new C(inf, max), new C(one, max), Even);
            Assert.AreEqual(FloatKind.PositiveInfinity, prod.Real.Kind);
        }
    }
    /// <summary>Verifies validation precedes special handling behavior and checks the expected result or guest trap for the exercised boundary scenario.</summary>
    
    [TestMethod]
    public void ValidationPrecedesSpecialHandling()
    {
        var a = T.NaN(new(18,9));
        var b = T.NaN(new(21,6));
        var x = new C(a, a);
        var y = new C(b, b);
        Assert.ThrowsExactly<ArgumentException>(() => new C(a, b));
        Assert.ThrowsExactly<ArgumentNullException>(() => new C(null!, a));
        var other = T.NaN(new(2,2));
        Assert.ThrowsExactly<NotSupportedException>(() => new C(other, other));
        Assert.ThrowsExactly<ArgumentException>(() => C.NumericEquals(x, y));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => x.AbsSquared((TieMode)99));
        foreach (var op in new Func<C,C,TieMode,C>[] { C.Add, C.Subtract, C.Multiply, C.Divide })
        {
            Assert.ThrowsExactly<ArgumentException>(() => op(x, y, Even));
            Assert.ThrowsExactly<ArgumentNullException>(() => op(x, null!, Even));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => op(x, x, (TieMode)99));
        }
    }
}
