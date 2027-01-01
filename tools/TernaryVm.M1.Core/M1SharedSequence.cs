namespace Triad.TernaryVm.M1;

/// <summary>
/// Shared-buffer publication and acquisition ordering through the common backing's monotonic
/// sequence counter.
/// </summary>
internal sealed partial class M1ContextMemory
{
    // One serialized instruction stream orders payload writes, publication
    // and subsequent acquisition. Sequence numbers never pin or copy data.
    /// <summary>
    /// Advance a serialized shared publication sequence without copying payload or retaining a
    /// lifetime hold.
    /// </summary>
    /// <param name="published">Current sequence by reference, incremented only on success.</param>
    /// <returns>Success or ArithmeticOverflow if already at the maximum word.</returns>
    internal static M1ExecutionStatus AdvanceSequence(ref long published)
    {
        if (published == M1LocalHandle.MaximumWord) return M1ExecutionStatus.ArithmeticOverflow;
        published++;
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Authenticate a shared receipt, check acquisition readiness or advance a writable
    /// original mapping's sequence without copying or pinning payload.
    /// </summary>
    /// <param name="receipt">Authenticated local shared receipt.</param>
    /// <param name="publish">True to publish; false to query readiness.</param>
    /// <param name="requested">Requested sequence for acquire, already validated by the caller.</param>
    /// <param name="result">Receives new sequence on successful publication, readiness bit on acquire, or zero on denial.</param>
    /// <returns>Success or invalid-handle, access or overflow rejection.</returns>
    private M1ExecutionStatus SharedSequence(M1ReferenceWord receipt, bool publish, long requested, out long result)
    {
        result = 0;
        if (!Handles.TryInspectExtent(receipt, out var extent) ||
            !TryMapping(extent!, out var mapping)) return M1ExecutionStatus.InvalidHandle;
        int id = mapping.Buffer.Cells[0].Id;
        long sequence = kernel.Sequences?.Read(id) ?? mapping.Buffer.Published;
        if (!publish)
        {
            result = requested <= sequence ? 1 : 0;
            return M1ExecutionStatus.Success;
        }
        if (mapping.Grant is not null || extent!.Rights != M1DataRights.ReadWrite)
            return M1ExecutionStatus.AccessDenied;
        var status = AdvanceSequence(ref sequence);
        if (status == M1ExecutionStatus.Success)
        {
            if (kernel.Sequences is null) mapping.Buffer.Published = sequence;
            else kernel.Sequences.Write(id, sequence);
            result = sequence;
        }
        return status;
    }
}
