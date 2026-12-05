using System.Numerics;
using Triad.Tir;

namespace Triad.Language;

public static partial class TriadCompiler
{
    private sealed record EnumDefinition(Token At, TirType Type, bool Public,
        IReadOnlyDictionary<string, BigInteger> Members);

    private sealed partial class Compiler
    {
        private void ParseEnum(bool exported)
        {
            var name = Name();
            if (functions.ContainsKey(name.Text) || constants.ContainsKey(name.Text) ||
                enums.ContainsKey(name.Text) || algebras.ContainsKey(name.Text))
                throw Error(name, $"Duplicate declaration '{name.Text}'.");

            Expect(":");
            var backingType = Type();
            if (backingType.Kind != "ti")
                throw Error(name, "An enum's underlying type must be ti<N>.");
            Expect("{");

            var members = new Dictionary<string, BigInteger>(StringComparer.Ordinal);
            BigInteger nextValue = BigInteger.Zero;
            while (!Match("}"))
            {
                if (Current.Text == "<eof>")
                    throw Error(Current, "Unterminated enum declaration.");
                var member = Name();
                if (members.ContainsKey(member.Text))
                    throw Error(member, $"Duplicate enum member '{member.Text}'.");
                BigInteger value = nextValue;
                if (Match("="))
                {
                    int sign = Match("-") ? -1 : 1;
                    if (sign == 1) Match("+");
                    var number = Take();
                    if (!BigInteger.TryParse(number.Text, out var parsed))
                        throw Error(number, "Enum member values must be integer literals.");
                    value = sign * parsed;
                }
                if (value < backingType.MinValue || value > backingType.MaxValue)
                    throw Error(member, $"Enum member '{member.Text}' value {value} does not fit {backingType}.");
                members.Add(member.Text, value);
                string fullName = name.Text + "." + member.Text;
                // Reuse the existing compile-time typed-constant pipeline.
                var initializer = new Expr(member with { Text = value.ToString(System.Globalization.CultureInfo.InvariantCulture) });
                constants.Add(fullName, new TypedConstant(member, backingType,
                    initializer, exported, "evenrank", this));
                nextValue = value + 1;
                if (Match(",")) continue;
                if (Current.Text == "}") continue;
                if (!NewLine) throw Error(Current, "Expected ',' or newline between enum members.");
            }
            enums.Add(name.Text, new EnumDefinition(name, backingType, exported, members));
            Match(";");
        }
    }
}
