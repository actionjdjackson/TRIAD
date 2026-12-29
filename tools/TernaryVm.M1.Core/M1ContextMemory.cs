using Triad.Architecture;

namespace Triad.TernaryVm.M1;

internal enum M1MemoryStatus
{
    Success, InvalidHandle, InvalidSystemCall, MemoryBounds, UnmappedAddress,
    AccessDenied, MemoryLimitExceeded, ObjectBusy, InvalidProgramCounter,
    StackBounds, OwnershipViolation, InvalidImage, HandleLimitExceeded
}

internal enum M1DataRights { None = -1, ReadOnly = 0, ReadWrite = 1 }
internal enum M1PageKind { Raw, Managed, Code, Stack, Shared }

// Private trusted receipt. Membership, not its numeric fields, conveys authority.
internal sealed class M1PageExtent(int startPage, int pages, M1DataRights rights, M1PageKind kind)
{
    internal int StartPage { get; } = startPage;
    internal int Pages { get; } = pages;
    internal int Base => StartPage * ExpandedMemoryGeometry.PageWords;
    internal int Words => Pages * ExpandedMemoryGeometry.PageWords;
    internal M1DataRights Rights { get; } = rights;
    internal M1PageKind Kind { get; } = kind;
}

internal readonly record struct M1PageObservation(M1PageKind Kind, M1DataRights Rights, bool Executable, bool Resident);

/// <summary>Bounded fallible host backing provider, not physical latency or area model.</summary>
internal sealed class M1ReferenceFrames(int capacity)
{
    private readonly Stack<long[]> free = new();
    private int? failAfter;
    internal int Rented { get; private set; }

    // One-shot injected denial following n successful rentals. Tests only.
    internal void FailAfter(int successes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(successes);
        failAfter = successes;
    }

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
    internal M1ReferenceFrames Frames { get; }
    internal int CapacityPages { get; }
    internal int InstalledWords => CapacityPages * ExpandedMemoryGeometry.PageWords;
    internal int CommittedPages { get; private set; }
    internal int ResidentPages => Frames.Rented;
    internal int ContextCount => contexts.Count;

    internal M1BackingMap? Backings { get; }
    internal M1Sequences? Sequences { get; }
    internal bool Profile { get; }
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

    internal M1ContextMemory Create(int pid)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pid);
        if (contexts.ContainsKey(pid)) throw new InvalidOperationException("PID already active.");
        var context = new M1ContextMemory(this, new M1Incarnation(pid));
        contexts.Add(pid, context);
        return context;
    }

    internal void Exit(int pid, M1ContextMemory context)
    {
        if (!contexts.TryGetValue(pid, out var current) || !ReferenceEquals(current, context))
            throw new InvalidOperationException("Wrong context incarnation.");
        RemoveQuotaAuthority(context);
        processor?.OnExit(context);
        context.Close();
        contexts.Remove(pid);
    }

    internal bool CanCommit(int pages) => pages <= CapacityPages - CommittedPages;
    internal void Commit(int pages) => CommittedPages += pages;
    internal void Decommit(int pages) => CommittedPages -= pages;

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
internal sealed partial class M1ContextMemory(M1MemoryKernel kernel, M1Incarnation incarnation)
{
    private const int Width = ExpandedMemoryGeometry.PageWords;
    private const int Top = ExpandedMemoryGeometry.LogicalWords;
    private sealed class Page(M1PageExtent extent, SharedCell? cell,
        M1PageMap? map = null, M1BackingMap? backing = null, int index = 0, M1PageEntry entry = default)
    {
        internal M1PageExtent Extent { get; } = extent;
        private long[]? local;
        internal SharedCell? Cell { get; } = cell;
        internal int Id => (int)entry.BackingId;
        internal long[]? Frame => backing is not null ? backing.Frame(Id) : Cell is null ? local : Cell.Frame;
        internal void Materialize(long[] frame)
        {
            if (backing is not null) backing.Publish(Id,frame);
            else if (Cell is null) local = frame;
            else Cell.Frame = frame;
        }
        // Positive only for an automatically managed page. A manually
        // reserved managed placeholder is never an object-arena page.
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
    private sealed class Region
    {
        internal Page?[] Pages { get; } = new Page?[Width];
        internal int Count { get; set; }
    }
    private readonly Region?[] root = kernel.Backings is null ? new Region?[Width] : [];
    internal M1ModeledHandles? HandleMap { get; } = kernel.Backings is null ? null : new(kernel.Profile);
    internal M1PageMap? Map { get; } = kernel.Backings is null ? null : new(kernel.Profile);
    private readonly HashSet<M1PageExtent> extents = new();
    private int codeLength;
    internal M1Incarnation Incarnation { get; } = incarnation;
    internal bool Closed { get; private set; }
    internal M1ExecutionMap? Execution { get; } = kernel.Backings is null ? null : new(kernel.Profile);
    internal M1ControlMap? Control { get; } = kernel.Backings is null ? null : new(kernel.CapacityPages, kernel.Profile);
    private int hostMapped;
    internal int MappedPages
    {
        get => Control?.Mapped ?? hostMapped;
        private set { if (Control is null) hostMapped = value; else Control.Mapped = value; }
    }
    internal int QuotaPages => kernel.QuotaFor(this);
    private bool CanMap(int pages) =>
        pages >= 0 && pages <= QuotaPages - MappedPages && kernel.CanCommit(pages);
    private int privateResidents;
    internal int ResidentPages => privateResidents + shared.Values.Sum(m => m.Buffer.Residents);
    internal int RegionCount { get; private set; }
    internal int ExtentCount => extents.Count;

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

    private static bool SpanValid(long start, long count) =>
        start >= 0 && start <= Top && count >= 0 && count <= Top - start;

    private int Entries(int region) => Map is null ? root[region]?.Count ?? 0 : Map.Region(region);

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

    internal M1MemoryStatus TryObserve(long address, out M1PageObservation observation)
    {
        observation = default;
        if (Closed) return M1MemoryStatus.InvalidHandle;
        if (!TryFields(address, out _, out _, out _)) return M1MemoryStatus.MemoryBounds;
        if (AtPage((int)address / Width) is not { } page) return M1MemoryStatus.UnmappedAddress;
        observation = new(page.Extent.Kind, page.Extent.Rights, page.Extent.Kind == M1PageKind.Code, page.Frame is not null);
        return M1MemoryStatus.Success;
    }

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

    internal M1MemoryStatus TryRelease(M1PageExtent? extent)
    {
        if (Closed || extent is null || !extents.Contains(extent)) return M1MemoryStatus.InvalidHandle;
        // Code and managed reservations are not guest-releasable raw grants.
        if (extent.Kind != M1PageKind.Raw) return M1MemoryStatus.AccessDenied;
        if (pendingOwner != default && PendingPlacement() == extent) return M1MemoryStatus.ObjectBusy;
        Remove(extent);
        return M1MemoryStatus.Success;
    }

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

    private static bool ValidWord(long word) =>
        word >= -M1LocalHandle.MaximumWord && word <= M1LocalHandle.MaximumWord;

    private static bool Allowed(M1PageExtent extent, bool write) =>
        extent.Kind != M1PageKind.Managed &&
        (write ? extent.Rights == M1DataRights.ReadWrite : extent.Rights != M1DataRights.None);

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

    internal M1MemoryStatus TryRead(long address, out long word)
    {
        word = 0;
        var status = Lookup(address,false,out var page);
        if (status == M1MemoryStatus.Success) word = page!.Frame?[(int)address % Width] ?? 0;
        return status;
    }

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
