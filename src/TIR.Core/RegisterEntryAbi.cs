namespace Triad.Tir;

/// <summary>Experimental TABI register/monitor scalar profile. This is not the
/// upstream REBEL-6 ABI. Loaders must supply the argument count and raw values.</summary>
public static class RegisterEntryAbi
{
    public const int MaximumArguments = 4;
    public const int MaximumIntegerWidth = 12;
    public const int ArgumentRangeStatus = 14;
    public const int ArgumentCountStatus = 15;
    public const int ArgumentParseStatus = 16;

    /// <summary>
    /// Check the bounded scalar register-entry ABI, rejecting complex programs and more than
    /// four or unsupported typed entry parameters.
    /// </summary>
    internal static void Validate(ValidatedProgram program, string target)
    {
        ArgumentNullException.ThrowIfNull(program);
        program.RejectComplex(target);
        if (program.EntryParameters.Count > MaximumArguments ||
            program.EntryParameters.Any(p => !p.Type.IsScalar || p.Type.Width > MaximumIntegerWidth))
            throw new NotSupportedException($"UnsupportedEntryTarget: {target} experimental entry requires at most four bool, trit or ti<1..12> arguments.");
    }
}
