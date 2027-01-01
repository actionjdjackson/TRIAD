using Triad.Float;

namespace Triad.Tir;

/// <summary>
/// Provides shared exact finite arithmetic helpers for the direct complex Float27
/// implementation.
/// </summary>
public static partial class Rebel6Float27
{
    /// <summary>
    /// Emits guest-side multi-limb products, exact comparisons and rounded component
    /// evaluation using local continuations.
    /// </summary>
    private sealed partial class Code
    {
        // Private local continuations share the arithmetic loops across all
        // guest sites. No ABI calls and no extra TIR budget charges.
        private readonly List<string> products=[], components=[], trials=[];
        /// <summary>
        /// Emit a jump to a shared helper using a private continuation identifier and record
        /// the return label.
        /// </summary>
        /// <param name="entry">Shared helper's entry label.</param>
        /// <param name="link">Register holding the private one-based continuation ID.</param>
        /// <param name="sites">List of caller return labels, extended by this emission.</param>
        private void Call(string entry,int link,List<string> sites)
        {
            string back=Label();
            sites.Add(back); Set(link,sites.Count); Go(entry); Mark(back);
        }
        /// <summary>
        /// Dispatch a helper's stored continuation identifier to the corresponding assembly
        /// return label.
        /// </summary>
        /// <param name="link">Register containing the caller's continuation ID.</param>
        /// <param name="sites">Return labels in the same order as Call registered them.</param>
        private void Resume(int link,List<string> sites)
        {
            for(int i=0;i<sites.Count-1;i++){Set(58,i+1); Eq(link,58,sites[i]);}
            Go(sites[^1]);
        }

        // Four exact products at X70,73,76,79. Each is (lo + B*hi)*3^e.
        // Two signed numerator terms, then two nonnegative denominator terms.
        /// <summary>
        /// Emit an exact signed product as two radix-3^18 limbs and an exponent, without
        /// rounding its component.
        /// </summary>
        /// <param name="dest">First register of the three-word product representation.</param>
        /// <param name="a">Left component's base register, with exponent in the next register.</param>
        /// <param name="b">Right component's base register, with exponent in the next register.</param>
        /// <param name="minus">Whether to reverse the product sign for subtraction.</param>
        private void Term(int dest,int a,int b,bool minus=false)
        {
            Move(32,a); Move(34,b); Set(39,1); Magnitude(32); Magnitude(34);
            Set(33,0); Set(35,0); Set(40,B);
            Call("cxproduct",120,products);
            Move(dest,38); Move(dest+1,36);
            Add(dest+2,a+1,b+1); Inc(dest+2,-34);
            string keep=Label();
            if(minus) Lt(39,0,keep); else Lt(0,39,keep);
            Neg(dest); Neg(dest+1); Mark(keep);
        }

        // Normalize the lower signed limbs without ever narrowing a product.
        // Only the top limb can reach B. Its sign dominates both lower limbs.
        /// <summary>
        /// Emit carry/borrow adjustment from a signed lower limb into the next limb until its
        /// magnitude is below the radix.
        /// </summary>
        /// <param name="r">Register number for the lower limb, adjacent to the higher limb.</param>
        private void Carry(int r)
        {
            string negative=Label(), next=Label(), done=Label();
            Mark(next); Lt(r,40,negative);
            Sub(r,r,40); Inc(r+1,1); Go(next);
            Mark(negative); Lt(119,r,done);
            Add(r,r,40); Inc(r+1,-1); Go(negative); Mark(done);
        }

        // Multiply the two exact denominator terms by q in [0,B+1].
        // At each step a lower limb before reduction has magnitude < 5B.
        /// <summary>
        /// Emit exact multiplication of both denominator terms by the trial coefficient, using
        /// bounded signed limbs in x98 through x105.
        /// </summary>
        private void ScaleDenominator()
        {
            Move(124,113);
            foreach(int r in new[]{98,102})
            {
                Set(r,0); Set(r+1,0); Set(r+2,0);
                Add(r+3,r==98?78:81,114);
            }
            for(int power=B;power>0;power/=3)
            {
                foreach(int r in new[]{98,102}){Triple(r); Triple(r+1); Triple(r+2);}
                Set(125,power);
                string loop=Label(), finish=Label();
                Mark(loop); Lt(124,125,finish); Sub(124,124,125);
                Sub(98,98,76); Sub(99,99,77); Sub(102,102,79); Sub(103,103,80);
                Go(loop); Mark(finish);
                foreach(int r in new[]{98,102})
                {
                    // All these limbs are nonpositive.
                    for(int j=r;j<r+2;j++)
                    {
                        string again=Label(), ok=Label();
                        Mark(again); Lt(119,j,ok); Add(j,j,40); Inc(j+1,-1); Go(again); Mark(ok);
                    }
                }
            }
        }

        /// <summary>
        /// Emit a conditional exchange of two four-word terms so the larger exponent comes
        /// first.
        /// </summary>
        /// <param name="a">First term's base register (three coefficient limbs plus exponent).</param>
        /// <param name="b">Second term's base register, exchanged with the first if its exponent is greater.</param>
        private void Order(int a,int b)
        {
            string ok=Label();
            Lt(b+3,a+3,ok); Eq(b+3,a+3,ok);
            for(int j=0;j<4;j++){Move(124,a+j); Move(a+j,b+j); Move(b+j,124);}
            Mark(ok);
        }

        // Sign of 2*N - q*3^(trialExponent-17)*D. Sort the four
        // coefficients by exponent and evaluate from high to low. Once
        // |prefix| >= 2*B^3 - B^2, all remaining terms together are too
        // small to change its sign. Skip large gaps after cancellation.
        /// <summary>
        /// Emit a sign comparison of the exact numerator against the trial scaled denominator
        /// by ordered exponent alignment, bounded prefix tests and carry propagation. Returns
        /// the sign in x116 through a private continuation.
        /// </summary>
        private void CompareExact()
        {
            Set(40,B); Set(119,-B);
            foreach(int r in new[]{90,94})
            {
                int t=r==90?70:73;
                Add(r,t,t); Add(r+1,t+1,t+1); Set(r+2,0); Move(r+3,t+2);
            }
            string general=Label(), sort=Label();
            Eq(123,0,general);
            Sub(98,0,113); Set(99,0); Set(100,0); Move(101,114);
            Set(102,0); Set(103,0); Set(104,0); Move(105,114); Go(sort);
            Mark(general); ScaleDenominator(); Mark(sort);
            Order(90,94); Order(98,102); Order(90,98); Order(94,102); Order(94,98);
            Set(106,0); Set(107,0); Set(108,0); Move(109,93);
            Set(126,2*B); Set(127,-2*B);
            string large=Label(), finish=Label();
            foreach(int r in new[]{90,94,98,102})
            {
                string loop=Label(), aligned=Label(), shift=Label();
                Mark(loop); Eq(109,r+3,aligned);
                Lt(108,127,large); Lt(126,108,large);
                foreach(int v in new[]{108,107,106}){Lt(v,0,shift); Lt(0,v,shift);}
                Go(aligned);
                Mark(shift); Triple(106); Triple(107); Triple(108);
                Carry(106); Carry(107); Inc(109,-1); Go(loop);
                Mark(aligned); Move(109,r+3);
                for(int j=0;j<3;j++) Add(106+j,106+j,r+j);
                Carry(106); Carry(107);
            }
            Mark(large);
            foreach(int v in new[]{108,107,106})
            {
                Op($"cmp.t x116, x{v}, zero");
                Lt(116,0,finish); Lt(0,116,finish);
            }
            Mark(finish); Resume(115,trials);
        }

        /// <summary>
        /// Determine a finite component's sign, find its representable exponent and
        /// significand by exact trial comparisons, then round once.
        /// </summary>
        private void ExactComponent()
        {
            string zero=Label(), inf=Label(), done=Label(), positive=Label();
            Set(113,0); Set(114,0); Call("cxtrial",115,trials);
            Eq(116,0,zero); Move(110,116); Lt(0,116,positive);
            foreach(int r in new[]{70,71,73,74}) Neg(r);
            Mark(positive);
            // Greatest allowed exponent whose smallest normal fits.
            Set(111,Min); Set(113,2*L);
            for(int bit=16384;bit>0;bit/=2)
            {
                string skip=Label();
                Set(117,bit); Add(114,111,117); Set(118,Special-1);
                Lt(118,114,skip); Inc(114,-17);
                Call("cxtrial",115,trials); Lt(116,0,skip); Add(111,111,117);
                Mark(skip);
            }
            Set(112,0); Move(114,111); Inc(114,-17);
            for(int bit=1<<27;bit>0;bit/=2)
            {
                string skip=Label();
                Set(117,bit); Add(113,112,117); Set(118,H); Lt(118,113,skip);
                Add(113,113,113); Call("cxtrial",115,trials); Lt(116,0,skip);
                Add(112,112,117); Mark(skip);
            }
            // Compare with the exact midpoint (wider spacing after H).
            Add(113,112,112); Inc(113,1); Set(118,H);
            string ordinary=Label(), ready=Label(), even=Label();
            Lt(112,118,ordinary); Inc(113,1); Mark(ordinary);
            Call("cxtrial",115,trials);
            Move(36,112); Move(37,111); Move(39,110); Set(41,Min);
            Set(40,2); Move(38,116); Inc(38,1);
            Lt(112,118,ready); Lt(116,0,ready); Inc(36,1); Move(38,116);
            Mark(ready); Eq(122,0,even);
            Round(TieMode.TowardZero,zero,inf,done);
            Mark(even); Round(TieMode.EvenRank,zero,inf,done);
            Mark(zero); Set(36,0); Set(37,Min); Go(done);
            Mark(inf); Set(36,H); Set(37,Special); Lt(0,39,done); Neg(36);
            Mark(done); Resume(121,components);
        }
        /// <summary>
        /// Emit shared product, component and trial-comparison helper bodies only if complex
        /// operations require them.
        /// </summary>
        private void Helpers()
        {
            if(products.Count==0) return;
            Mark("cxproduct"); Product(); Resume(120,products);
            Mark("cxcomponent"); ExactComponent();
            Mark("cxtrial"); CompareExact();
        }
    }
}
