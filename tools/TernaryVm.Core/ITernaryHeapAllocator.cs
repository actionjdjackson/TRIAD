namespace Triad.TernaryVm;

/// <summary>Shared non-moving heap metadata contract; payload RAM belongs to the VM.</summary>
public interface ITernaryHeapAllocator
{
    bool TryAllocate(int words, out HeapHandle handle, bool pinned = false);
    int GetSize(HeapHandle handle);
    void Retain(HeapHandle handle);
    bool Release(HeapHandle handle);
    IReadOnlyList<HeapBlockSnapshot> Snapshot();
    HeapDiagnostics Diagnostics();
    void ValidateInvariants();
    bool ContainsLiveWord(long address);
    bool ContainsLiveSpan(long address, long words);
}
