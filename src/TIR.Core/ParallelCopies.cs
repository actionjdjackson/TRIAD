namespace Triad.Tir;

internal static class ParallelCopies
{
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
