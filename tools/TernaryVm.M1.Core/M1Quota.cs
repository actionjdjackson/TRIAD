namespace Triad.TernaryVm.M1;

// Trusted, serialized M1H-A controls. Context identity binds an assignment
// to one incarnation. Guest assignments require a validated H-B frame.
internal sealed partial class M1MemoryKernel
{
    /// <summary>
    /// Supervisor-local delegation ledger with ceiling, monotonically issued IDs and trusted
    /// target-incarnation witnesses.
    /// </summary>
    private sealed class Delegation(M1ControlMap? map)
    {
        private long hostCeiling, hostLast;
        internal long Ceiling
        {
            get => map?.Ceiling ?? hostCeiling;
            set { if (map is null) hostCeiling = value; else map.Ceiling = value; }
        }
        internal long LastIssued
        {
            get => map?.LastDelegation ?? hostLast;
            set { if (map is null) hostLast = value; else map.LastDelegation = value; }
        }
        internal Dictionary<long, M1ContextMemory> ById { get; } = new();
        /// <summary>
        /// Compute a target's PID-indexed delegation record address within the supervisor
        /// control map.
        /// </summary>
        private static long Address(M1ContextMemory target) => M1ControlMap.DelegateAt(target.Incarnation.ProcessId);
        internal IEnumerable<M1ContextMemory> Targets
        {
            get
            {
                foreach (var (id, target) in ById)
                {
                    map?.Expect(Address(target), [id]);
                    yield return target;
                }
            }
        }
        /// <summary>
        /// Resolve the supervisor-local ID of a target and reconcile its modeled record with
        /// the target witness.
        /// </summary>
        internal long Find(M1ContextMemory target)
        {
            if (map is null) return ById.FirstOrDefault(pair => pair.Value == target).Key;
            long id = map.Read(Address(target));
            if (id != 0 && ById.GetValueOrDefault(id) != target)
                throw new InvalidOperationException("Invalid protected delegation.");
            return id;
        }
        /// <summary>
        /// Install a delegation ID and target witness in the group and protected map.
        /// </summary>
        internal void Add(long id, M1ContextMemory target)
        {
            ById.Add(id, target);
            map?.Write(Address(target), [id]);
        }
        /// <summary>
        /// Withdraw only the named target's delegation record, leaving its existing mappings
        /// and quota intact.
        /// </summary>
        internal bool Remove(M1ContextMemory target)
        {
            if (!ById.Remove(Find(target))) return false;
            map?.Clear(Address(target), 1);
            return true;
        }
        /// <summary>
        /// Clear all modeled target delegation records during supervisor exit.
        /// </summary>
        internal void Close()
        {
            foreach (var target in ById.Values) map?.Clear(Address(target), 1);
        }
        internal long Assigned => Targets.Sum(t => (long)t.QuotaPages);
    }

    private readonly Dictionary<M1ContextMemory, int> limits = new();
    private readonly Dictionary<M1ContextMemory, Delegation> delegations = new();

    /// <summary>
    /// Return a context's current absolute local mapping limit, defaulting to the installed
    /// page capacity.
    /// </summary>
    internal int QuotaFor(M1ContextMemory context) =>
        context.Closed ? CapacityPages : context.Control?.Limit ?? limits.GetValueOrDefault(context, CapacityPages);
    /// <summary>
    /// Sum the absolute assigned quotas of the supervisor's delegated targets.
    /// </summary>
    internal long AssignedPages(M1ContextMemory supervisor) =>
        delegations.TryGetValue(supervisor, out var group) ? group.Assigned : 0;

    /// <summary>
    /// Trusted external quota-set entry, denied while a guest service is active.
    /// </summary>
    internal M1ExecutionStatus TrySetQuota(M1ContextMemory target, long pages)
    {
        if (processor?.KernelDepth > 0) return M1ExecutionStatus.PrivilegeViolation;
        return ApplyQuota(target, pages);
    }

    /// <summary>
    /// Check a live target, capacity, current mappings and all applicable supervisor ceilings
    /// before changing its absolute quota.
    /// </summary>
    private M1ExecutionStatus ApplyQuota(M1ContextMemory target, long pages)
    {
        if (!IsLive(target)) return M1ExecutionStatus.InvalidHandle;
        if (pages < 0 || pages > CapacityPages) return M1ExecutionStatus.InvalidSystemCall;
        if (pages < target.MappedPages) return M1ExecutionStatus.MemoryLimitExceeded;
        // Every applicable ceiling remains valid, including kernel edits.
        foreach (var group in delegations.Values)
            if (group.Targets.Contains(target) && pages > group.Ceiling - (group.Assigned - target.QuotaPages))
                return M1ExecutionStatus.MemoryLimitExceeded;
        if (target.Control is { } control) control.Limit = (int)pages;
        else if (pages == CapacityPages) limits.Remove(target);
        else limits[target] = (int)pages;
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Set a trusted supervisor's ceiling without lowering it below the already assigned sum.
    /// </summary>
    internal M1ExecutionStatus TrySetCeiling(M1ContextMemory supervisor, long pages)
    {
        if (processor?.KernelDepth > 0) return M1ExecutionStatus.PrivilegeViolation;
        if (!IsLive(supervisor)) return M1ExecutionStatus.InvalidHandle;
        if (processor?.IsSupervisor(supervisor) != true) return M1ExecutionStatus.AccessDenied;
        if (pages < 0) return M1ExecutionStatus.InvalidSystemCall;
        if (delegations.TryGetValue(supervisor, out var group))
        {
            if (pages < group.Assigned) return M1ExecutionStatus.MemoryLimitExceeded;
            group.Ceiling = pages;
        }
        else delegations.Add(supervisor, new(supervisor.Control) { Ceiling = pages });
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Delegate management of a target without returning the caller-local ID.
    /// </summary>
    internal M1ExecutionStatus TryDelegate(M1ContextMemory supervisor, M1ContextMemory target) =>
        TryDelegate(supervisor, target, out _);

    /// <summary>
    /// Validate supervisor/target incarnations, ceiling and available ID; install or return
    /// an existing delegation.
    /// </summary>
    internal M1ExecutionStatus TryDelegate(M1ContextMemory supervisor, M1ContextMemory target, out long id)
    {
        id = 0;
        if (processor?.KernelDepth > 0) return M1ExecutionStatus.PrivilegeViolation;
        if (!IsLive(supervisor) || !IsLive(target)) return M1ExecutionStatus.InvalidHandle;
        if (target == supervisor || !delegations.TryGetValue(supervisor, out var group))
            return M1ExecutionStatus.AccessDenied;
        id = group.Find(target);
        if (id != 0) return M1ExecutionStatus.Success;
        if (group.LastIssued == M1LocalHandle.MaximumWord) return M1ExecutionStatus.HandleLimitExceeded;
        if (target.QuotaPages > group.Ceiling - group.Assigned)
            return M1ExecutionStatus.MemoryLimitExceeded;
        id = ++group.LastIssued;
        group.Add(id, target);
        return M1ExecutionStatus.Success;
    }

    /// <summary>
    /// Withdraw a trusted supervisor's delegation over a live target without unmapping the
    /// target's pages.
    /// </summary>
    internal M1ExecutionStatus TryWithdraw(M1ContextMemory supervisor, M1ContextMemory target)
    {
        if (processor?.KernelDepth > 0) return M1ExecutionStatus.PrivilegeViolation;
        if (!IsLive(supervisor) || !IsLive(target)) return M1ExecutionStatus.InvalidHandle;
        return delegations.TryGetValue(supervisor, out var group) && group.Remove(target)
            ? M1ExecutionStatus.Success : M1ExecutionStatus.AccessDenied;
    }

    /// <summary>
    /// Set the quota of a specifically delegated target through the normal trusted setter.
    /// </summary>
    internal M1ExecutionStatus TryAssignDelegated(M1ContextMemory supervisor, M1ContextMemory target, long pages)
    {
        if (!delegations.TryGetValue(supervisor, out var group) || !group.Targets.Contains(target))
            return M1ExecutionStatus.AccessDenied;
        return TrySetQuota(target, pages);
    }

    // The ticket alone cannot specify a caller, target or amount.
    internal M1ExecutionStatus AssignFromFrame(M1ServiceTicket ticket)
    {
        if (processor is null || !processor.ReadQuotaFrame(ticket, out var supervisor, out long id, out long pages))
            return M1ExecutionStatus.PrivilegeViolation;
        if (!delegations.TryGetValue(supervisor, out var group) ||
            !group.ById.TryGetValue(id, out var target) || group.Find(target) != id) return M1ExecutionStatus.AccessDenied;
        return ApplyQuota(target, pages);
    }

    /// <summary>
    /// Remove exiting context quotas, its own delegation group and its membership in every
    /// other group.
    /// </summary>
    private void RemoveQuotaAuthority(M1ContextMemory context)
    {
        limits.Remove(context);
        if (delegations.Remove(context, out var removed)) removed.Close();
        foreach (var group in delegations.Values) group.Remove(context);
    }

    /// <summary>
    /// Reconcile live quota limits, registered supervisor credentials, target identities, ID
    /// ranges and assigned-page ceilings.
    /// </summary>
    private void ValidateQuotas()
    {
        if (limits.Keys.Any(c => !IsLive(c)) ||
            contexts.Values.Any(c => c.MappedPages > c.QuotaPages || c.QuotaPages > CapacityPages))
            throw new InvalidOperationException("Invalid local mapping quota.");
        foreach (var (supervisor, group) in delegations)
            if (!IsLive(supervisor) || processor?.IsSupervisor(supervisor) != true ||
                group.Targets.Contains(supervisor) || group.Targets.Any(t => !IsLive(t)) ||
                group.LastIssued is < 0 or > M1LocalHandle.MaximumWord ||
                group.ById.Keys.Any(id => id <= 0 || id > group.LastIssued) ||
                group.Targets.Distinct().Count() != group.ById.Count ||
                group.Assigned > group.Ceiling)
                throw new InvalidOperationException("Invalid quota delegation.");
    }
}

/// <summary>
/// Processor binding and frame validation for delegated quota assignment.
/// </summary>
internal sealed partial class M1Processor
{
    internal const long AssignQuotaSelector = 4384;

    /// <summary>
    /// Require supervisor mode and valid r0 delegation ID and r2 absolute page limit before
    /// entering SYS 13/4384.
    /// </summary>
    private M1ExecutionStatus ExecuteAssignQuota(Context caller)
    {
        if (caller.Mode != M1ProcessorMode.Supervisor)
            return FinishAttempt(caller, M1ExecutionStatus.AccessDenied);
        var status = ReadNumeric(caller, 0, out long id);
        if (status != M1ExecutionStatus.Success) return FinishAttempt(caller, status);
        status = ReadNumeric(caller, 2, out long pages);
        if (status != M1ExecutionStatus.Success) return FinishAttempt(caller, status);
        if (id <= 0 || pages < 0 || pages > kernel.CapacityPages)
            return FinishAttempt(caller, M1ExecutionStatus.InvalidSystemCall);
        status = EnterValidatedService(caller, new(M1HostService.AssignQuota, id, pages), out var ticket);
        return status == M1ExecutionStatus.Success ? TryCompleteService(ticket, []) : status;
    }

    /// <summary>
    /// Validate the saved quota service and supervisor mode; return the frozen delegation ID
    /// and limit.
    /// </summary>
    internal bool ReadQuotaFrame(M1ServiceTicket ticket, out M1ContextMemory supervisor,
        out long id, out long pages)
    {
        supervisor = null!;
        id = pages = 0;
        if (!ValidateReturn(ticket, out var frame) || frame.Request.Kind != M1HostService.AssignQuota ||
            frame.Mode != M1ProcessorMode.Supervisor) return false;
        supervisor = frame.Root;
        id = frame.Registers[0].Word;
        pages = frame.Registers[2].Word;
        return true;
    }

    /// <summary>
    /// Check whether the trusted scheduler registered this exact context as a supervisor.
    /// </summary>
    internal bool IsSupervisor(M1ContextMemory memory) =>
        states.TryGetValue(memory, out var state) && state.Mode == M1ProcessorMode.Supervisor;

    // Trusted scheduling harness. Derive authority from the active bank.
    // This does not fetch an instruction or charge a guest step.
    internal M1ExecutionStatus TryAssignQuota(M1ContextMemory target, long pages)
    {
        var status = Guest(out var caller);
        if (status != M1ExecutionStatus.Success) return status;
        if (caller!.Mode != M1ProcessorMode.Supervisor) return M1ExecutionStatus.AccessDenied;
        return kernel.TryAssignDelegated(caller.Memory, target, pages);
    }
}
