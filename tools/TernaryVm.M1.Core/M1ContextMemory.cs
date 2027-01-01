using Triad.Architecture;

namespace Triad.TernaryVm.M1;

/// <summary>
/// Memory-kernel outcomes distinguish bounds, authority, live-object, image and resource
/// failures before guest trap translation.
/// </summary>
internal enum M1MemoryStatus
{
    Success, InvalidHandle, InvalidSystemCall, MemoryBounds, UnmappedAddress,
    AccessDenied, MemoryLimitExceeded, ObjectBusy, InvalidProgramCounter,
    StackBounds, OwnershipViolation, InvalidImage, HandleLimitExceeded
}

/// <summary>
/// Data access permissions encoded as balanced trits; execute authority is separate and
/// derives from code mappings.
/// </summary>
internal enum M1DataRights { None = -1, ReadOnly = 0, ReadWrite = 1 }
/// <summary>
/// Protected mapping categories distinguish raw data, objects, code, stack and dedicated
/// shared pages.
/// </summary>
internal enum M1PageKind { Raw, Managed, Code, Stack, Shared }

// Private trusted receipt. Membership, not its numeric fields, conveys authority.
/// <summary>
/// Trusted mapping receipt; identity and membership, not equivalent numeric fields, authorize
/// operations.
/// </summary>
/// <param name="startPage">First logical page index.</param>
/// <param name="pages">Number of contiguous pages.</param>
/// <param name="rights">Numeric data access permissions.</param>
/// <param name="kind">Mapping category.</param>
internal sealed class M1PageExtent(int startPage, int pages, M1DataRights rights, M1PageKind kind)
{
    /// <summary>
    /// Zero-based logical page index at the start of the extent.
    /// </summary>
    internal int StartPage { get; } = startPage;
    /// <summary>
    /// Number of pages in this contiguous extent.
    /// </summary>
    internal int Pages { get; } = pages;
    /// <summary>
    /// Absolute first logical word of the mapped range.
    /// </summary>
    internal int Base => StartPage * ExpandedMemoryGeometry.PageWords;
    /// <summary>
    /// Logical length of the extent in words.
    /// </summary>
    internal int Words => Pages * ExpandedMemoryGeometry.PageWords;
    /// <summary>
    /// Numeric data rights attached to the receipt.
    /// </summary>
    internal M1DataRights Rights { get; } = rights;
    /// <summary>
    /// Mapping category used for translation and release policy.
    /// </summary>
    internal M1PageKind Kind { get; } = kind;
}

/// <summary>
/// Read-only diagnostic snapshot of one mapping's category, rights, execute permission and
/// frame residency.
/// </summary>
/// <param name="Kind">Protected mapping category.</param>
/// <param name="Rights">Numeric data rights.</param>
/// <param name="Executable">Whether the page belongs to code.</param>
/// <param name="Resident">Whether a payload frame is resident.</param>
internal readonly record struct M1PageObservation(M1PageKind Kind, M1DataRights Rights, bool Executable, bool Resident);

/// <summary>Bounded fallible host backing provider, not physical latency or area model.</summary>
/// <param name="capacity">Maximum simultaneously rented payload page frames.</param>
internal sealed class M1ReferenceFrames(int capacity)
{
    private readonly Stack<long[]> free = new();
    private int? failAfter;
    /// <summary>
    /// Number of frames currently rented, excluding free scrubbed frames.
    /// </summary>
    internal int Rented { get; private set; }

    // One-shot injected denial following n successful rentals. Tests only.
    /// <summary>
    /// Inject one rental failure after a specified number of successful rentals for
    /// deterministic tests.
    /// </summary>
    /// <param name="successes">Nonnegative count of successful rentals before the next eligible injected denial.</param>
    /// <exception cref="ArgumentOutOfRangeException">Count is negative.</exception>
    internal void FailAfter(int successes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(successes);
        failAfter = successes;
    }

    /// <summary>
    /// Rent a zeroed page frame from the bounded pool or allocate one; return false on
    /// injected or host allocation failure.
    /// </summary>
    /// <param name="frame">Receives the zeroed frame on success; null on failure.</param>
    /// <returns>True if a frame was rented and counted.</returns>
    internal bool TryRent(out long[] frame)
    {
        frame = null!;
        if (Rented >= capacity) return false;
        if (failAfter == 0)
        {
            failAfter = null;
            return false;
        }
        try
        {
            frame = free.Count != 0 ? free.Pop() : new long[ExpandedMemoryGeometry.PageWords];
        }
        catch (OutOfMemoryException) { return false; }
        Rented++;
        if (failAfter.HasValue) failAfter--;
        return true;
    }

    /// <summary>
    /// Scrub a released frame and return it to the reusable host pool.
    /// </summary>
    /// <param name="frame">Previously rented payload frame, to be scrubbed and returned.</param>
    internal void Return(long[] frame)
    {
        Array.Clear(frame); // scrub before reuse
        Rented--;
        free.Push(frame);
    }
}

/// <summary>Single serialized global commitment ledger and private context directory.</summary>
internal sealed partial class M1MemoryKernel
{
    private readonly Dictionary<int, M1ContextMemory> contexts = new();
    /// <summary>
    /// Bounded shared provider of resident payload frames.
    /// </summary>
    internal M1ReferenceFrames Frames { get; }
    /// <summary>
    /// Global maximum number of committed backing pages.
    /// </summary>
    internal int CapacityPages { get; }
    /// <summary>
    /// Installed payload capacity expressed in logical words.
    /// </summary>
    internal int InstalledWords => CapacityPages * ExpandedMemoryGeometry.PageWords;
    /// <summary>
    /// Current global backing commitments, counting a shared backing only once.
    /// </summary>
    internal int CommittedPages { get; private set; }
    /// <summary>
    /// Number of rented payload frames across all contexts, including shared frames only once.
    /// </summary>
    internal int ResidentPages => Frames.Rented;
    /// <summary>
    /// Number of active context incarnations in the kernel directory.
    /// </summary>
    internal int ContextCount => contexts.Count;

    /// <summary>
    /// Global modeled backing map, or null in host mode.
    /// </summary>
    internal M1BackingMap? Backings { get; }
    /// <summary>
    /// Global modeled shared publication sequence store, or null in host mode.
    /// </summary>
    internal M1Sequences? Sequences { get; }
    /// <summary>
    /// Whether protected metadata traffic profiling is enabled for modeled stores.
    /// </summary>
    internal bool Profile { get; }
    /// <summary>
    /// Set the installed-page commitment capacity and frame provider; modeled mode adds
    /// protected backing and sequence stores.
    /// </summary>
    /// <param name="installedWords">Positive whole-page installed capacity in logical words.</param>
    /// <param name="mode">Host reference or modeled metadata implementation.</param>
    /// <param name="profile">Whether modeled metadata access counters are recorded.</param>
    /// <exception cref="ArgumentOutOfRangeException">Capacity is not a positive whole-page range or the mode is undefined.</exception>
    internal M1MemoryKernel(long installedWords = ExpandedMemoryGeometry.InstalledWords,
        M1PageMode mode = M1PageMode.Host, bool profile = false)
    {
        if (installedWords <= 0 || installedWords > ExpandedMemoryGeometry.LogicalWords ||
            installedWords % ExpandedMemoryGeometry.PageWords != 0)
            throw new ArgumentOutOfRangeException(nameof(installedWords));
        CapacityPages = (int)(installedWords / ExpandedMemoryGeometry.PageWords);
        Frames = new(CapacityPages);
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        Profile = profile;
        if (mode == M1PageMode.Modeled)
        {
            Backings = new(CapacityPages,profile);
            Sequences = new(CapacityPages,profile);
        }
    }

    /// <summary>
    /// Create a fresh context incarnation for an unused positive PID and publish it in the
    /// kernel directory.
    /// </summary>
    /// <param name="pid">Unused positive process identifier.</param>
    /// <returns>Fresh context with a distinct incarnation identity.</returns>
    /// <exception cref="InvalidOperationException">PID is already active.</exception>
    internal M1ContextMemory Create(int pid)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pid);
        if (contexts.ContainsKey(pid)) throw new InvalidOperationException("PID already active.");
        var context = new M1ContextMemory(this, new M1Incarnation(pid));
        contexts.Add(pid, context);
        return context;
    }

    /// <summary>
    /// Verify the context incarnation, withdraw delegation authority, stop processor state
    /// and tear down the private root.
    /// </summary>
    /// <param name="pid">PID whose directory entry is being removed.</param>
    /// <param name="context">Exact active context incarnation for that PID.</param>
    /// <exception cref="InvalidOperationException">PID and context identity do not match the active directory.</exception>
    internal void Exit(int pid, M1ContextMemory context)
    {
        if (!contexts.TryGetValue(pid, out var current) || !ReferenceEquals(current, context))
            throw new InvalidOperationException("Wrong context incarnation.");
        RemoveQuotaAuthority(context);
        processor?.OnExit(context);
        context.Close();
        contexts.Remove(pid);
    }

    /// <summary>
    /// Test whether the global uncommitted payload-page budget covers the requested
    /// additional commitments.
    /// </summary>
    /// <param name="pages">Additional nonnegative backing-page count, already validated by the caller.</param>
    /// <returns>True if enough global commitments remain.</returns>
    internal bool CanCommit(int pages) => pages <= CapacityPages - CommittedPages;
    /// <summary>
    /// Charge preflighted new backing commitments, independently of frame residency.
    /// </summary>
    /// <param name="pages">Number of new backing pages previously authorized by preflight.</param>
    internal void Commit(int pages) => CommittedPages += pages;
    /// <summary>
    /// Return global page commitments once their final mapping or holder is gone.
    /// </summary>
    /// <param name="pages">Number of backing pages whose last holders were removed.</param>
    internal void Decommit(int pages) => CommittedPages -= pages;

    /// <summary>
    /// Reconcile context maps with global backing counts, processor state, quotas and shared
    /// lifetimes.
    /// </summary>
    internal void ValidateInvariants()
    {
        Dictionary<int,long>? counts = Backings is null ? null : new();
        foreach (var context in contexts.Values) context.ValidateInvariants(counts);
        Backings?.Validate(counts!,CommittedPages,ResidentPages);
        processor?.ValidateInvariants();
        ValidateQuotas();
        ValidateSharedLedger();
    }
}

/// <summary>Two-level 6/6/6 root. Only dedicated shared extents can alias across roots.</summary>
/// <param name="kernel">Owning global memory kernel, supplying shared capacity and metadata mode.</param>
/// <param name="incarnation">Distinct process incarnation authenticating local capabilities.</param>
internal sealed partial class M1ContextMemory(M1MemoryKernel kernel, M1Incarnation incarnation)
{
    private const int Width = ExpandedMemoryGeometry.PageWords;
    private const int Top = ExpandedMemoryGeometry.LogicalWords;
    /// <summary>
    /// Internal page view linking an extent receipt to private or shared backing; modeled
    /// mode reconstructs it from the encoded map entry.
    /// </summary>
    /// <param name="extent">Trusted extent receipt for this page.</param>
    /// <param name="cell">Optional shared cell; null for private payload.</param>
    /// <param name="map">Optional modeled page-map store.</param>
    /// <param name="backing">Optional global modeled backing map.</param>
    /// <param name="index">Logical page index for modeled metadata updates.</param>
    /// <param name="entry">Encoded entry decoded at this page index.</param>
    private sealed class Page(M1PageExtent extent, SharedCell? cell,
        M1PageMap? map = null, M1BackingMap? backing = null, int index = 0, M1PageEntry entry = default)
    {
        /// <summary>
        /// Trusted receipt spanning this mapped logical page.
        /// </summary>
        internal M1PageExtent Extent { get; } = extent;
        private long[]? local;
        /// <summary>
        /// Shared backing cell witness, or null for a private page.
        /// </summary>
        internal SharedCell? Cell { get; } = cell;
        /// <summary>
        /// Backing identifier from the encoded page entry; meaningful in modeled mode.
        /// </summary>
        internal int Id => (int)entry.BackingId;
        /// <summary>
        /// Resident payload array from the selected backing representation, or null for a
        /// demand-zero mapping.
        /// </summary>
        internal long[]? Frame => backing is not null ? backing.Frame(Id) : Cell is null ? local : Cell.Frame;
        /// <summary>
        /// Publish an already staged frame into the appropriate modeled backing, host private
        /// page or shared cell.
        /// </summary>
        /// <param name="frame">Zeroed rented frame already staged by the caller.</param>
        internal void Materialize(long[] frame)
        {
            if (backing is not null) backing.Publish(Id,frame);
            else if (Cell is null) local = frame;
            else Cell.Frame = frame;
        }
        // Positive only for an automatically managed page. A manually
        // reserved managed placeholder is never an object-arena page.
        /// <summary>
        /// Number of automatic managed-object holds on the page; zero for manual reservations
        /// and other mappings.
        /// </summary>
        internal int ManagedUsers
        {
            get => entry.ManagedUsers;
            set
            {
                entry = entry with { ManagedUsers = value };
                map?.Write(index,entry);
            }
        }
    }
    /// <summary>
    /// Host-reference second-level page table with occupancy count for dropping an empty
    /// region.
    /// </summary>
    private sealed class Region
    {
        /// <summary>
        /// Host second-level table slots indexed within the region.
        /// </summary>
        internal Page?[] Pages { get; } = new Page?[Width];
        /// <summary>
        /// Number of occupied host page slots in this region.
        /// </summary>
        internal int Count { get; set; }
    }
    private readonly Region?[] root = kernel.Backings is null ? new Region?[Width] : [];
    /// <summary>
    /// Context-local modeled handle, descriptor and owning-field store; null in host mode.
    /// </summary>
    internal M1ModeledHandles? HandleMap { get; } = kernel.Backings is null ? null : new(kernel.Profile);
    /// <summary>
    /// Context-local modeled page map; null in host mode.
    /// </summary>
    internal M1PageMap? Map { get; } = kernel.Backings is null ? null : new(kernel.Profile);
    private readonly HashSet<M1PageExtent> extents = new();
    private int codeLength;
    /// <summary>
    /// Process incarnation whose object and receipt capabilities are local to this context.
    /// </summary>
    internal M1Incarnation Incarnation { get; } = incarnation;
    /// <summary>
    /// Whether context teardown completed and further guest access must be denied.
    /// </summary>
    internal bool Closed { get; private set; }
    /// <summary>
    /// Modeled execution, stack-tag and saved-state store; null in host mode.
    /// </summary>
    internal M1ExecutionMap? Execution { get; } = kernel.Backings is null ? null : new(kernel.Profile);
    /// <summary>
    /// Modeled local control, quota and shared mapping store; null in host mode.
    /// </summary>
    internal M1ControlMap? Control { get; } = kernel.Backings is null ? null : new(kernel.CapacityPages, kernel.Profile);
    private int hostMapped;
    /// <summary>
    /// Number of pages mapped in this context, including aliases; independent of resident
    /// frames.
    /// </summary>
    internal int MappedPages
    {
        get => Control?.Mapped ?? hostMapped;
        private set { if (Control is null) hostMapped = value; else Control.Mapped = value; }
    }
    /// <summary>
    /// Current absolute local mapping page limit from the kernel.
    /// </summary>
    internal int QuotaPages => kernel.QuotaFor(this);
    /// <summary>
    /// Check both the local mapping quota and the global backing commitment limit before
    /// reserving private pages.
    /// </summary>
    /// <param name="pages">Number of additional private backing pages requested.</param>
    /// <returns>True if nonnegative and within remaining local and global limits.</returns>
    private bool CanMap(int pages) =>
        pages >= 0 && pages <= QuotaPages - MappedPages && kernel.CanCommit(pages);
    private int privateResidents;
    /// <summary>
    /// Resident private pages plus resident pages of every locally mapped shared extent.
    /// </summary>
    internal int ResidentPages => privateResidents + shared.Values.Sum(m => m.Buffer.Residents);
    /// <summary>
    /// Number of nonempty first-level page regions.
    /// </summary>
    internal int RegionCount { get; private set; }
    /// <summary>
    /// Number of trusted extent receipts currently held by this root.
    /// </summary>
    internal int ExtentCount => extents.Count;

    /// <summary>
    /// Add a signed displacement to a word address with checked wider arithmetic and reject
    /// out-of-range results.
    /// </summary>
    /// <param name="base">Candidate base word address.</param>
    /// <param name="displacement">Signed word displacement.</param>
    /// <param name="address">Receives the absolute logical address on success; zero otherwise.</param>
    /// <returns>True if addition is representable and the result is inside the logical space.</returns>
    internal static bool TryAddress(long @base, long displacement, out int address)
    {
        address = 0;
        long sum;
        try { sum = checked(@base + displacement); }
        catch (OverflowException) { return false; }
        if (sum < 0 || sum >= Top) return false;
        address = (int)sum;
        return true;
    }

    /// <summary>
    /// Split a nonnegative logical word address into 729-way region, page and offset indices.
    /// </summary>
    /// <param name="address">Absolute logical word address.</param>
    /// <param name="region">Receives first-level region index.</param>
    /// <param name="page">Receives page index within the region.</param>
    /// <param name="offset">Receives word offset within the page.</param>
    /// <returns>True for addresses inside the logical space; outputs zero otherwise.</returns>
    internal static bool TryFields(long address, out int region, out int page, out int offset)
    {
        region = page = offset = 0;
        if (address < 0 || address >= Top) return false;
        int quotient = (int)address / Width;
        offset = (int)address % Width;
        region = quotient / Width;
        page = quotient % Width;
        return true;
    }

    /// <summary>
    /// Validate a half-open logical word span, allowing the exclusive top only for an empty
    /// span.
    /// </summary>
    /// <param name="start">Inclusive start in logical words.</param>
    /// <param name="count">Nonnegative length in words.</param>
    /// <returns>True if the half-open range stays inside the logical space; zero length may start at the exclusive top.</returns>
    private static bool SpanValid(long start, long count) =>
        start >= 0 && start <= Top && count >= 0 && count <= Top - start;

    /// <summary>
    /// Read a region's active page-entry count from the selected host or modeled
    /// representation.
    /// </summary>
    /// <param name="region">First-level region index.</param>
    /// <returns>Occupied page-entry count for that region.</returns>
    private int Entries(int region) => Map is null ? root[region]?.Count ?? 0 : Map.Region(region);

    /// <summary>
    /// Resolve a logical page, reconstructing and validating modeled entries against trusted
    /// extent and shared backing witnesses.
    /// </summary>
    /// <param name="page">Absolute logical page index.</param>
    /// <returns>Page witness when mapped; otherwise null.</returns>
    /// <exception cref="InvalidOperationException">Modeled entry disagrees with a protected extent or shared backing witness.</exception>
    private Page? AtPage(int page)
    {
        if (Map is null) return root[page / Width]?.Pages[page % Width];
        if (Map.Lookup(page) is not { } entry) return null;
        if (entry.BackingId > kernel.CapacityPages ||
            !Map.Receipts.TryGetValue(entry.StartPage,out var extent) ||
            page < entry.StartPage || page >= entry.StartPage+extent.Pages ||
            entry.Kind != extent.Kind || entry.Rights != extent.Rights)
            throw new InvalidOperationException("Page metadata conflicts with protected receipt.");
        var cell = TryMapping(extent,out var mapped) ? mapped.Buffer.Cells[page-entry.StartPage] : null;
        if ((cell is null) != (entry.Kind != M1PageKind.Shared) ||
            (cell is not null && cell.Id != entry.BackingId))
            throw new InvalidOperationException("Invalid shared backing identity.");
        return new Page(extent,cell,Map,kernel.Backings,page,entry);
    }

    /// <summary>
    /// Inspect a mapping without materializing it or conferring access rights.
    /// </summary>
    /// <param name="address">Absolute logical word address to inspect.</param>
    /// <param name="observation">Receives a diagnostic mapping snapshot on success; default otherwise.</param>
    /// <returns>Success or closed-context, bounds or unmapped status.</returns>
    internal M1MemoryStatus TryObserve(long address, out M1PageObservation observation)
    {
        observation = default;
        if (Closed) return M1MemoryStatus.InvalidHandle;
        if (!TryFields(address, out _, out _, out _)) return M1MemoryStatus.MemoryBounds;
        if (AtPage((int)address / Width) is not { } page) return M1MemoryStatus.UnmappedAddress;
        observation = new(page.Extent.Kind, page.Extent.Rights, page.Extent.Kind == M1PageKind.Code, page.Frame is not null);
        return M1MemoryStatus.Success;
    }

    /// <summary>
    /// Validate alignment, page count, rights and bounds before reserving a raw or manually
    /// managed extent.
    /// </summary>
    /// <param name="start">Page-aligned logical base address in words.</param>
    /// <param name="pages">Positive extent length in pages.</param>
    /// <param name="rights">Requested data rights.</param>
    /// <param name="managed">True to reserve a manual managed placeholder; false for raw mapping.</param>
    /// <param name="extent">Receives the new extent receipt only on success.</param>
    /// <returns>Status of validation and page reservation.</returns>
    internal M1MemoryStatus TryReserve(long start, long pages, M1DataRights rights, bool managed,
        out M1PageExtent? extent)
    {
        extent = null;
        if (Closed) return M1MemoryStatus.InvalidHandle;
        if (!Enum.IsDefined(rights) || pages <= 0) return M1MemoryStatus.InvalidSystemCall;
        if (start < 0 || start >= Top || start % Width != 0 || pages > (Top - start) / Width)
            return M1MemoryStatus.MemoryBounds;
        return Reserve((int)(start / Width), (int)pages, rights,
            managed ? M1PageKind.Managed : M1PageKind.Raw, out extent);
    }

    // Guest allocation chooses the lowest contiguous unmapped page range.
    // Code, stack, guard, managed arena pages and existing raw extents are
    // excluded before publication. Global capacity is charged only once.
    /// <summary>
    /// Find and reserve the lowest contiguous unmapped raw page range, excluding an active
    /// stack guard and respecting capacity and local quota.
    /// </summary>
    /// <param name="pages">Number of pages requested.</param>
    /// <param name="rights">Requested raw data rights.</param>
    /// <param name="extent">Receives the new extent receipt on success; otherwise null.</param>
    /// <returns>Success or context, request or memory-limit rejection.</returns>
    internal M1MemoryStatus TryReserveLowest(long pages, M1DataRights rights, out M1PageExtent? extent)
    {
        extent = null;
        if (Closed) return M1MemoryStatus.InvalidHandle;
        if (!Enum.IsDefined(rights) || pages <= 0) return M1MemoryStatus.InvalidSystemCall;
        if (pages > Top / Width || !CanMap((int)pages))
            return M1MemoryStatus.MemoryLimitExceeded;
        int run = 0;
        for (int p = 0; p < Top / Width; p++)
        {
            run = AtPage(p) is null && (!StackActive || p != GuardPage) ? run + 1 : 0;
            if (run == pages)
                return Reserve(p - run + 1, run, rights, M1PageKind.Raw, out extent);
        }
        return M1MemoryStatus.MemoryLimitExceeded;
    }

    /// <summary>
    /// Publish a preflighted contiguous mapping, acquiring new backing commitments or
    /// aliasing existing shared pages under the local quota.
    /// </summary>
    /// <param name="start">First logical page index, not a word address.</param>
    /// <param name="pages">Positive page count.</param>
    /// <param name="rights">Data access rights.</param>
    /// <param name="kind">Mapping category determining backing and access behavior.</param>
    /// <param name="result">Receives the new trusted receipt on success; otherwise null.</param>
    /// <param name="alias">Existing shared backing to alias, or null for new commitments.</param>
    /// <returns>Success or stack-guard, overlap or memory-limit rejection.</returns>
    private M1MemoryStatus Reserve(int start, int pages, M1DataRights rights, M1PageKind kind,
        out M1PageExtent? result, SharedBuffer? alias = null)
    {
        result = null;
        if (StackActive && start <= GuardPage && GuardPage < start + pages && kind != M1PageKind.Stack)
            return M1MemoryStatus.StackBounds;
        for (int i = 0; i < pages; i++)
            if (AtPage(start+i) is not null) return M1MemoryStatus.ObjectBusy;
        if (alias is null ? !CanMap(pages) : pages > QuotaPages - MappedPages)
            return M1MemoryStatus.MemoryLimitExceeded;

        var buffer = alias ?? (kind == M1PageKind.Shared ? new SharedBuffer(pages,kernel.Backings) : null);
        var extent = new M1PageExtent(start, pages, rights, kind);
        // No modeled denial after this boundary; host metadata allocation
        // failures are not modeled as payload provider failures in this stage.
        Map?.Receipts.Add(start,extent);
        for (int p = start; p < start+pages; p++)
        {
            if (Map is not null)
            {
                var cell = buffer?.Cells[p-start];
                int id = kernel.Backings!.Add(cell?.Id ?? 0);
                if (cell is not null) cell.Id = id;
                if (Map.Install(p,new(id,start,0,kind,rights))) RegionCount++;
                continue;
            }
            int region = p / Width;
            if (root[region] is null)
            {
                root[region] = new Region();
                RegionCount++;
            }
            root[region]!.Pages[p % Width] = new Page(extent, buffer?.Cells[p-start]);
            root[region]!.Count++;
        }
        extents.Add(extent);
        MappedPages += pages;
        if (alias is null) kernel.Commit(pages);
        if (buffer is not null)
        {
            if (Map is null) buffer.HostMappings++;
            else if (alias is null) kernel.Sequences!.Write(buffer.Cells[0].Id, 0);
            shared.Add(extent, new SharedMapping(buffer));
        }
        result = extent;
        return M1MemoryStatus.Success;
    }

    /// <summary>
    /// Release a live raw extent receipt, denying code, managed mappings and pending
    /// subordinate placements.
    /// </summary>
    /// <param name="extent">Trusted receipt to release, possibly null or no longer live.</param>
    /// <returns>Success or invalid receipt, access-denied or pending-placement-busy status.</returns>
    internal M1MemoryStatus TryRelease(M1PageExtent? extent)
    {
        if (Closed || extent is null || !extents.Contains(extent)) return M1MemoryStatus.InvalidHandle;
        // Code and managed reservations are not guest-releasable raw grants.
        if (extent.Kind != M1PageKind.Raw) return M1MemoryStatus.AccessDenied;
        if (pendingOwner != default && PendingPlacement() == extent) return M1MemoryStatus.ObjectBusy;
        Remove(extent);
        return M1MemoryStatus.Success;
    }

    /// <summary>
    /// Remove an extent's mappings and empty regions; return frames and commitments only when
    /// their backing has no surviving alias.
    /// </summary>
    /// <param name="extent">Live extent whose entire mapping is being removed.</param>
    private void Remove(M1PageExtent extent)
    {
        bool last = true;
        if (Map is not null)
        {
            for (int p = extent.StartPage; p < extent.StartPage+extent.Pages; p++)
            {
                var page = AtPage(p) ?? throw new InvalidOperationException("Missing modeled mapping.");
                if (page.Cell is null && page.Frame is not null) privateResidents--;
                bool released = kernel.Backings!.Drop(page.Id,kernel.Frames);
                if (p != extent.StartPage && last != released)
                    throw new InvalidOperationException("Partial backing release.");
                last = released;
                if (Map.Remove(p)) RegionCount--;
            }
            Map.Receipts.Remove(extent.StartPage);
            if (shared.Remove(extent, out var removed))
            {
                Control!.Clear(M1ControlMap.GrantAt(extent.StartPage), 7);
                if (last) kernel.Sequences!.Free(removed.Buffer.Cells[0].Id);
            }
        }
        else
        {
            last = !shared.Remove(extent, out var mapping) || --mapping.Buffer.HostMappings == 0;
            for (int p = extent.StartPage; p < extent.StartPage+extent.Pages; p++)
            {
                var region = root[p / Width]!;
                var page = region.Pages[p % Width]!;
                if (last && page.Frame is { } frame)
                {
                    kernel.Frames.Return(frame);
                    if (page.Cell is null) privateResidents--;
                    else page.Cell.Frame = null;
                }
                region.Pages[p % Width] = null;
                if (--region.Count == 0)
                {
                    root[p / Width] = null;
                    RegionCount--;
                }
            }
        }
        extents.Remove(extent);
        MappedPages -= extent.Pages;
        if (last) kernel.Decommit(extent.Pages);
    }

    // Trusted, already decoded word sequence (not an image parser/activation).
    // Code starts at zero, read-only executable, and has a separate fetch limit.
    /// <summary>
    /// Install trusted decoded code words at address zero, materializing frames before
    /// publishing the exact fetch length; distinct from image activation.
    /// </summary>
    /// <param name="code">Nonempty sequence of signed 27-trit instruction words.</param>
    /// <returns>Success or closed-context, conflict, bounds or memory-limit status.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A code word lies outside the signed word domain.</exception>
    internal M1MemoryStatus TryInstallCode(ReadOnlySpan<long> code)
    {
        if (Closed) return M1MemoryStatus.InvalidHandle;
        if (codeLength != 0) return M1MemoryStatus.ObjectBusy;
        if (code.Length == 0 || code.Length > Top-Width) return M1MemoryStatus.MemoryBounds;
        foreach (long word in code)
            if (!ValidWord(word)) throw new ArgumentOutOfRangeException(nameof(code));
        int pages = (code.Length + Width - 1) / Width;
        var status = Reserve(0, pages, M1DataRights.ReadOnly, M1PageKind.Code, out var extent);
        if (status != M1MemoryStatus.Success) return status;
        var covered = Enumerable.Range(0,pages).Select(p => AtPage(p)!).ToArray();
        if (!TryMaterialize(covered))
        {
            Remove(extent!);
            return M1MemoryStatus.MemoryLimitExceeded;
        }
        for (int p = 0; p < pages; p++)
            code.Slice(p*Width, Math.Min(Width, code.Length-p*Width)).CopyTo(covered[p].Frame);
        codeLength = code.Length;
        return M1MemoryStatus.Success;
    }

    /// <summary>
    /// Check whether a scalar fits the signed 27-trit word domain.
    /// </summary>
    /// <param name="word">Candidate scalar numeric word.</param>
    /// <returns>True when it fits the signed balanced 27-trit range.</returns>
    private static bool ValidWord(long word) =>
        word >= -M1LocalHandle.MaximumWord && word <= M1LocalHandle.MaximumWord;

    /// <summary>
    /// Determine numeric data access from extent rights while excluding managed-object pages.
    /// </summary>
    /// <param name="extent">Extent whose kind and rights authorize a numeric access.</param>
    /// <param name="write">True for a write, false for a read.</param>
    /// <returns>True if the extent is not managed and permits the requested access.</returns>
    private static bool Allowed(M1PageExtent extent, bool write) =>
        extent.Kind != M1PageKind.Managed &&
        (write ? extent.Rights == M1DataRights.ReadWrite : extent.Rights != M1DataRights.None);

    /// <summary>
    /// Validate context, address, guard/slack, mapping rights and protected stack ownership
    /// before numeric data access.
    /// </summary>
    /// <param name="address">Absolute logical word address.</param>
    /// <param name="write">Whether write permission is required.</param>
    /// <param name="page">Receives the authorized page witness on success; otherwise null.</param>
    /// <returns>Success or context, address, guard, mapping or access rejection.</returns>
    private M1MemoryStatus Lookup(long address, bool write, out Page? page)
    {
        page = null;
        if (Closed) return M1MemoryStatus.InvalidHandle;
        if (!TryFields(address, out _, out _, out _)) return M1MemoryStatus.MemoryBounds;
        if (InGuardOrStackSlack(address)) return M1MemoryStatus.StackBounds;
        if (AtPage((int)address / Width) is not { } found) return M1MemoryStatus.UnmappedAddress;
        if (!Allowed(found.Extent,write)) return M1MemoryStatus.AccessDenied;
        if (IsOwningStackWord((int)address)) return M1MemoryStatus.AccessDenied;
        page = found;
        return M1MemoryStatus.Success;
    }

    /// <summary>
    /// Read a checked guest data word, returning zero for an unmaterialized authorized page.
    /// </summary>
    /// <param name="address">Absolute logical word address.</param>
    /// <param name="word">Receives data, including demand-zero, or zero on denial.</param>
    /// <returns>Status of checked numeric read.</returns>
    internal M1MemoryStatus TryRead(long address, out long word)
    {
        word = 0;
        var status = Lookup(address,false,out var page);
        if (status == M1MemoryStatus.Success) word = page!.Frame?[(int)address % Width] ?? 0;
        return status;
    }

    /// <summary>
    /// Write a checked guest data word after staging residency; discard any transient
    /// borrowed stack tag.
    /// </summary>
    /// <param name="address">Absolute logical word address.</param>
    /// <param name="word">Signed 27-trit numeric payload.</param>
    /// <returns>Status of lookup and residency preparation; success stores the word and discards a borrow tag.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Authorized write supplies an out-of-range word.</exception>
    internal M1MemoryStatus TryWrite(long address, long word)
    {
        var status = Lookup(address,true,out var page);
        if (status != M1MemoryStatus.Success) return status;
        if (!ValidWord(word)) throw new ArgumentOutOfRangeException(nameof(word));
        if (!TryMaterialize([page!])) return M1MemoryStatus.MemoryLimitExceeded;
        page!.Frame![(int)address % Width] = word;
        RemoveStackTag((int)address); // numeric overwrite discards a borrow, never an owner
        return M1MemoryStatus.Success;
    }

    /// <summary>
    /// Fetch a word only within the activated code extent; page padding is not executable.
    /// </summary>
    /// <param name="pc">Instruction word address, relative to code base zero.</param>
    /// <param name="word">Receives encoded instruction on success; zero otherwise.</param>
    /// <returns>Success or context, program-counter, mapping or access rejection.</returns>
    internal M1MemoryStatus TryFetch(long pc, out long word)
    {
        word = 0;
        if (Closed) return M1MemoryStatus.InvalidHandle;
        if (pc < 0 || pc >= codeLength) return M1MemoryStatus.InvalidProgramCounter;
        if (AtPage((int)pc / Width) is not { } page) return M1MemoryStatus.UnmappedAddress;
        if (page.Extent.Kind != M1PageKind.Code) return M1MemoryStatus.AccessDenied;
        word = page.Frame![(int)pc % Width];
        return M1MemoryStatus.Success;
    }

    /// <summary>
    /// Preflight every covered page of a numeric range in ascending order, including explicit
    /// authority for empty spans and owning-stack protection.
    /// </summary>
    /// <param name="start">First logical word in the range.</param>
    /// <param name="count">Length in logical words.</param>
    /// <param name="write">Whether write authority is required.</param>
    /// <param name="emptyAuthority">Explicit live container receipt for an empty numeric span, not inferred from adjacency.</param>
    /// <param name="pages">Receives validated page witnesses in ascending order; may contain a prefix on rejection.</param>
    /// <returns>Status of span and all covered-page access checks.</returns>
    private M1MemoryStatus Preflight(long start, long count, bool write, M1PageExtent? emptyAuthority,
        out List<Page> pages)
    {
        pages = [];
        if (!SpanValid(start,count)) return M1MemoryStatus.MemoryBounds;
        if (count == 0)
        {
            // The caller must name its validated container, so an adjacent
            // extent (or the logical top) cannot confer accidental authority.
            if (emptyAuthority is null || !extents.Contains(emptyAuthority)) return M1MemoryStatus.InvalidHandle;
            if (start < emptyAuthority.Base || start > (long)emptyAuthority.Base+emptyAuthority.Words)
                return M1MemoryStatus.MemoryBounds;
            return Allowed(emptyAuthority,write) ? M1MemoryStatus.Success : M1MemoryStatus.AccessDenied;
        }
        int first = (int)start / Width;
        int last = (int)(start+count-1) / Width;
        for (int p = first; p <= last; p++)
        {
            if (InGuardOrStackSlack(Math.Max(start, (long)p * Width))) return M1MemoryStatus.StackBounds;
            if (AtPage(p) is not { } page) return M1MemoryStatus.UnmappedAddress;
            if (!Allowed(page.Extent,write)) return M1MemoryStatus.AccessDenied;
            int lo = Math.Max((int)start, p * Width);
            int hi = Math.Min((int)(start + count), (p + 1) * Width);
            if (page.Extent.Kind == M1PageKind.Stack &&
                stackTags.Any(kv => kv.Key >= lo && kv.Key < hi && IsOwningStackWord(kv.Key)))
                return M1MemoryStatus.AccessDenied;
            pages.Add(page);
        }
        return M1MemoryStatus.Success;
    }

    // Validate entire source then destination in ascending page order.
    // Missing destination frames and overlapping source payload are staged
    // before any existing frame is modified.
    /// <summary>
    /// Copy numeric words after checking the complete source and destination, staging payload
    /// and frames to preserve overlap safety and avoid partial writes on modeled denial.
    /// </summary>
    /// <param name="source">Source logical word address.</param>
    /// <param name="destination">Destination logical word address.</param>
    /// <param name="count">Nonnegative word count.</param>
    /// <param name="emptySource">Explicit live source authority when count is zero.</param>
    /// <param name="emptyDestination">Explicit live destination authority when count is zero.</param>
    /// <returns>Success or context, span, access, mapping, guard or memory-limit rejection.</returns>
    internal M1MemoryStatus TryCopy(long source, long destination, long count,
        M1PageExtent? emptySource = null, M1PageExtent? emptyDestination = null)
    {
        if (Closed) return M1MemoryStatus.InvalidHandle;
        var status = Preflight(source,count,false,emptySource,out var sources);
        if (status != M1MemoryStatus.Success) return status;
        status = Preflight(destination,count,true,emptyDestination,out var destinations);
        if (status != M1MemoryStatus.Success || count == 0) return status;
        long[] staged;
        try { staged = new long[(int)count]; }
        catch (OutOfMemoryException) { return M1MemoryStatus.MemoryLimitExceeded; }
        int offset = (int)source % Width;
        int copied = 0;
        foreach (var page in sources)
        {
            int n = Math.Min(Width-offset, staged.Length-copied);
            if (page.Frame is { } frame) frame.AsSpan(offset,n).CopyTo(staged.AsSpan(copied,n));
            copied += n;
            offset = 0;
        }
        if (!TryMaterialize(destinations)) return M1MemoryStatus.MemoryLimitExceeded;
        offset = (int)destination % Width;
        copied = 0;
        foreach (var page in destinations)
        {
            int n = Math.Min(Width-offset, staged.Length-copied);
            staged.AsSpan(copied,n).CopyTo(page.Frame.AsSpan(offset,n));
            copied += n;
            offset = 0;
        }
        // Copy is numeric even when its source carries a borrowed tag.
        ClearStackTags((int)destination, (int)(destination + count));
        return M1MemoryStatus.Success;
    }

    /// <summary>
    /// Stage all missing payload frames before publishing residency, deduplicating shared
    /// cells and returning staged frames on denial.
    /// </summary>
    /// <param name="pages">Validated page witnesses whose frames are needed.</param>
    /// <returns>True when every requested frame is resident; false when rental fails and staged frames have been returned.</returns>
    private bool TryMaterialize(IEnumerable<Page> pages)
    {
        var staged = new List<(Page Page,long[] Frame)>();
        HashSet<SharedCell>? pending = null;
        foreach (var page in pages)
        {
            if (page.Frame is not null) continue;
            if (page.Cell is { } cell && !(pending ??= new()).Add(cell)) continue;
            if (!kernel.Frames.TryRent(out var frame))
            {
                foreach (var item in staged) kernel.Frames.Return(item.Frame);
                return false;
            }
            staged.Add((page,frame));
        }
        foreach (var (page,frame) in staged)
        {
            page.Materialize(frame);
            if (page.Cell is null) privateResidents++;
        }
        return true;
    }

    /// <summary>
    /// Close a context idempotently, releasing links, owners, pins, stack tags, page mappings
    /// and control state.
    /// </summary>
    internal void Close()
    {
        if (Closed) return;
        // Release and cancel managed authority before removing the root.
        CloseLinks();
        handles?.Close();
        pendingOwner = default;
        hostLastPlacement = 0;
        ClearStackTags(0, Top);
        Execution?.Clear(0, M1ExecutionMap.Tags);
        hostStackPointer = Top;
        Image = null;
        foreach (var extent in extents.ToArray()) Remove(extent);
        codeLength = 0;
        Control?.Close();
        Closed = true;
    }

    /// <summary>
    /// Walk the root to reconcile mappings, extent receipts, frames, region counts, typed
    /// handles and stack invariants.
    /// </summary>
    /// <param name="backingCounts">Optional global backing ID to mapping-count accumulator; increment once per mapped page.</param>
    /// <exception cref="InvalidOperationException">Any context, mapping, frame, stack, handle or metadata ledger invariant fails.</exception>
    internal void ValidateInvariants(Dictionary<int,long>? backingCounts = null)
    {
        PendingPlacement();
        int mapped = 0, resident = 0, regions = 0;
        var counts = new Dictionary<M1PageExtent,int>();
        for (int r = 0; r < Width; r++)
        {
            int expected = Entries(r);
            if (expected == 0) continue;
            int entries = 0;
            for (int p = 0; p < Width; p++)
            {
                int id = r*Width+p;
                if (AtPage(id) is not { } page) continue;
                if (backingCounts is not null)
                    backingCounts[page.Id] = backingCounts.GetValueOrDefault(page.Id)+1;
                var extent = page.Extent;
                if (!extents.Contains(extent) || id < extent.StartPage || id >= extent.StartPage+extent.Pages)
                    throw new InvalidOperationException("Page/extent mismatch.");
                if (page.Cell != (shared.TryGetValue(extent, out var mapping)
                    ? mapping.Buffer.Cells[id - extent.StartPage] : null))
                    throw new InvalidOperationException("Incorrect backing identity.");
                counts[extent] = counts.GetValueOrDefault(extent)+1;
                entries++;
                if (page.Frame is { } frame)
                {
                    if (frame.Length != Width) throw new InvalidOperationException("Wrong frame size.");
                    resident++;
                }
            }
            if (entries == 0 || entries != expected) throw new InvalidOperationException("Region ledger mismatch.");
            regions++;
            mapped += entries;
        }
        handles?.ValidateInvariants();
        if (handles is not null)
        {
            var issued = handles.IssuedExtents.ToArray();
            if (issued.Distinct().Count() != issued.Length ||
                issued.Any(e => !extents.Contains(e) || e.Kind is not (M1PageKind.Raw or M1PageKind.Shared)))
                throw new InvalidOperationException("Live receipt without a unique raw or shared mapping.");
        }
        ValidateStackInvariants();
        if (Map is not null && (Map.Receipts.Count != extents.Count ||
            Map.Store.Usage.ActiveWords != regions+2L*mapped))
            throw new InvalidOperationException("Modeled map ledger mismatch.");
        if (mapped != MappedPages || resident != ResidentPages || regions != RegionCount ||
            counts.Count != extents.Count || counts.Any(kv => kv.Value != kv.Key.Pages) ||
            (Closed && (mapped != 0 || codeLength != 0)))
            throw new InvalidOperationException("Context page ledger mismatch.");
    }
}
