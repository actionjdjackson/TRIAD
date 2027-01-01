namespace Triad.Tir;

/// <summary>
/// Target-independent scheduling of simultaneous SSA edge transfers using ordinary sequential
/// moves and a dedicated scratch location.
/// </summary>
internal static class ParallelCopies
{
    /// <summary>
    /// Emit non-clobbering moves for a parallel copy set. Drop self-copies, choose
    /// destinations not needed by pending sources, and save one destination through scratch
    /// when breaking a cycle.
    /// </summary>
    /// <param name="copies">Simultaneous destination/source transfers to schedule; locations are strings understood by the caller.</param>
    /// <param name="scratch">Dedicated scratch location distinct from live copy locations.</param>
    /// <param name="move">Callback emitting a move, receiving destination followed by source.</param>
    internal static void Emit(IEnumerable<(string To,string From)> copies,string scratch,Action<string,string> move)
    {
        var pending=copies.Where(p=>p.To!=p.From).ToList();
        while(pending.Count>0)
        {
            int ready=pending.FindIndex(p=>!pending.Any(other=>other.From==p.To));
            if(ready>=0){var p=pending[ready];move(p.To,p.From);pending.RemoveAt(ready);}
            else
            {
                string saved=pending[0].To;move(scratch,saved);
                for(int i=0;i<pending.Count;i++)if(pending[i].From==saved)pending[i]=(pending[i].To,scratch);
            }
        }
    }
}
