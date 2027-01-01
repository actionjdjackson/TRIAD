using System.Numerics;
using Triad.Tir;

namespace Triad.Language;

/// <summary>
/// Nominal enum declarations, raw-value constructors and source-level member resolution.
/// </summary>
public static partial class TriadCompiler
{
    /// <summary>
    /// Source enum identity, backing integer type, export status and named raw member values.
    /// </summary>
    /// <param name="At">Declaration token carrying source location and enum name.</param>
    /// <param name="Type">Backing ti type.</param>
    /// <param name="Public">Whether the enum is exported.</param>
    /// <param name="Members">Named raw integer members.</param>
    private sealed record EnumDefinition(Token At, TirType Type, bool Public,
        IReadOnlyDictionary<string, BigInteger> Members);

    /// <summary>
    /// Compiler-session enum parsing and resolution helpers.
    /// </summary>
    private sealed partial class Compiler
    {
        // Resolve a constructor only when the receiver is a visible nominal enum.
        // Local enum names are two components; imported enums are three.
        /// <summary>
        /// Resolve an enum fromRaw constructor from a local or imported nominal declaration.
        /// </summary>
        /// <param name="name">Potential qualified constructor token.</param>
        /// <param name="declaration">Resolved declaration on success; null sentinel on false.</param>
        /// <returns>True if the name identifies an admitted enum constructor.</returns>
        /// <exception cref="TriadException">An explicitly required import or export is missing.</exception>
        private bool TryEnumFromRaw(Token name, out EnumDefinition declaration)
        {
            declaration = null!;
            var parts=name.Text.Split('.');
            if(parts.Length is not (2 or 3) || parts[^1]!="fromRaw")return false;
            var owner=Context;
            string enumName=parts[0];
            if(parts.Length==3)
            {
                if(!owner.imports.TryGetValue(parts[0],out var imported))
                    throw Error(name,$"Module '{parts[0]}' must be explicitly imported in this file.");
                owner=imported;
                enumName=parts[1];
            }
            if(!owner.enums.TryGetValue(enumName,out var found))return false;
            if(owner!=Context && !found.Public)
                throw Error(name,$"Enum '{enumName}' is private.");
            declaration=found;
            return true;
        }

        /// <summary>
        /// Parse a nominal enum, assigning implicit consecutive values or explicit signed
        /// literals. Check representability and register members in the typed-constant
        /// pipeline.
        /// </summary>
        /// <param name="exported">Whether the declared enum and member constants are exported.</param>
        private void ParseEnum(bool exported)
        {
            var name = Name();
            if (functions.ContainsKey(name.Text) || constants.ContainsKey(name.Text) ||
                enums.ContainsKey(name.Text) || structs.ContainsKey(name.Text) || algebras.ContainsKey(name.Text) ||
                protocols.ContainsKey(name.Text))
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
