using Triad.Float;

namespace Triad.Tir;

/// <summary>
/// Provides software Float27 arithmetic emission for native REBEL-6 integer instructions.
/// </summary>
public static partial class Rebel6Float27
{
    /// <summary>
    /// Emits finite arithmetic, normalization, rounding and exceptional-value handling for
    /// signed significand/exponent pairs.
    /// </summary>
    private sealed partial class Code
    {
        private const int B=387420489, H=193710244, L=64570082, Min=-9841, Special=9841;
        // X32/33 and X34/35 hold the input pairs. X36/37 is the result.
        // During normalization X36 + X38/B is the unsigned significand.
        /// <summary>
        /// Emit multiplication by three using an addition scratch register.
        /// </summary>
        /// <param name="r">Register updated in place; x57 is reserved as scratch.</param>
        private void Triple(int r)
        {
            Op($"add.t x57, x{r}, x{r}");
            Op($"add.t x{r}, x{r}, x57");
        }

        /// <summary>
        /// Emit a radix-three left shift of the two-limb significand, reducing the low limb
        /// and carrying into the high limb.
        /// </summary>
        private void Shift()
        {
            Triple(36); Triple(38);
            string carry=Label(), end=Label();
            Mark(carry); Lt(38,40,end);
            Sub(38,38,40); Inc(36,1); Go(carry); Mark(end);
        }

        /// <summary>
        /// Convert a negative register value to its magnitude and flip the accumulated result
        /// sign.
        /// </summary>
        /// <param name="r">Signed register value converted to its absolute magnitude.</param>
        private void Magnitude(int r)
        {
            string end=Label();
            Lt(0,r,end); Eq(r,0,end);
            Neg(r); Neg(39); Mark(end);
        }

        // Product from 18 ordinary radix-three digits. Each step is
        // (hi,lo) <- 3*(hi,lo) + digit*right with base B, then carry.
        /// <summary>
        /// Emit exact 18-digit radix-three multiplication into the high and low coefficient
        /// limbs, with the combined exponent.
        /// </summary>
        private void Product()
        {
            if(optimize) { ProductCombined(); return; }
            Add(37,33,35); Inc(37,1);
            Set(36,0); Set(38,0);
            for(int power=B/3;power>0;power/=3)
            {
                Shift();
                Set(42,power);
                string digit=Label(), next=Label();
                Mark(digit); Lt(32,42,next);
                Sub(32,32,42); Add(38,38,34); Lt(38,40,digit);
                Sub(38,38,40); Inc(36,1); Go(digit); Mark(next);
            }
        }

        // Invariant: 0 <= lo < B. A radix-three digit is 0, 1 or 2;
        // 3*lo + digit*right < 4B since right <= H = (B-1)/2.
        // Reduce the carry once with a two-B subtraction and a one-B
        // subtraction; the exact coefficient and its sign are unchanged.
        /// <summary>
        /// Emit the optimized exact product using zero/unit fast paths and bounded carry
        /// reduction.
        /// </summary>
        private void ProductCombined()
        {
            Add(37,33,35); Inc(37,1);
            Set(36,0); Set(38,0);
            // Exact zero and unit coefficients are common in complex terms
            // and near gradual underflow; no digit loop is needed.
            string finished=Label(), leftUnit=Label(), rightUnit=Label();
            Eq(32,0,finished); Eq(34,0,finished);
            Set(42,1); Eq(32,42,leftUnit); Eq(34,42,rightUnit);
            Set(56,2*B);
            for(int power=B/3;power>0;power/=3)
            {
                if(power!=B/3) { Triple(36); Triple(38); }
                Set(42,power);
                string carry=Label(), belowTwo=Label(), next=Label();
                Lt(32,42,carry);
                Sub(32,32,42); Add(38,38,34);
                Lt(32,42,carry);
                Sub(32,32,42); Add(38,38,34);
                Mark(carry);
                if(power!=B/3)
                {
                    Lt(38,40,next); Lt(38,56,belowTwo);
                    Sub(38,38,56); Inc(36,2); Lt(38,40,next);
                    Mark(belowTwo); Sub(38,38,40); Inc(36,1);
                }
                Mark(next);
            }
            Go(finished);
            Mark(leftUnit); Move(38,34); Go(finished);
            Mark(rightUnit); Move(38,32); Mark(finished);
        }

        /// <summary>
        /// Emit exact aligned addition or subtraction of finite magnitudes, with optional
        /// safe fast paths for large exponent gaps and exact sums.
        /// </summary>
        /// <param name="zero">Label for an exactly zero result.</param>
        /// <param name="done">Label for an already completed result.</param>
        /// <param name="normalize">Optional shared normalization label.</param>
        private void Sum(string zero,string done,string? normalize=null)
        {
            // Order by absolute value. A gap of 18 makes even H less
            // than half a unit at the larger exponent.
            string swap=Label(), sorted=Label(), pos=Label(), aligned=Label(), loop=Label();
            Set(42,1); Magnitude(32); Move(42,39); Set(39,1); Magnitude(34);
            Lt(33,35,swap); Lt(35,33,sorted); Lt(34,32,sorted);
            Mark(swap);
            foreach(var (a,b) in new[]{(32,34),(33,35),(42,39)})
            { Move(43,a); Move(a,b); Move(b,43); }
            Mark(sorted);
            Eq(32,0,zero);
            string close=Label();
            if(optimize)
            {
                string fallback=Label(), plus=Label(), exact=Label(), large=Label();
                Eq(34,0,large);
                Lt(35,33,fallback);
                Eq(42,39,plus); Sub(36,32,34); Go(exact);
                Mark(plus); Add(36,32,34);
                Mark(exact); Set(44,H); Lt(44,36,fallback);
                Eq(36,0,zero); Move(37,33); Move(39,42); Set(38,0);
                Set(44,L); Lt(36,44,normalize!);
                Lt(0,39,done); Neg(36); Go(done);
                Mark(fallback);
                // A gap of 18 can cross the narrower midpoint below L
                // only for opposite signs with the larger magnitude at L.
                // At 19 even H/3^19 < 1/3, so the larger operand wins.
                Sub(43,33,35); Set(44,18); Lt(43,44,close);
                Lt(44,43,large); Eq(42,39,large);
                Set(44,L); Eq(32,44,close);
                Mark(large);
            }
            else { Sub(43,33,35); Set(44,18); Lt(43,44,close); }
            Move(36,32); Move(37,33); Lt(0,42,done); Neg(36); Go(done);
            Mark(close);
            Eq(42,39,pos); Neg(34); Mark(pos); Move(39,42);
            Move(37,35); Inc(37,18);
            Set(36,0); Move(38,32);
            Mark(loop); Eq(43,0,aligned); Shift(); Inc(43,-1); Go(loop);
            Mark(aligned); Add(38,38,34);
            string borrow=Label(), ok=Label();
            Lt(38,0,borrow); Lt(38,40,ok);
            Sub(38,38,40); Inc(36,1); Go(ok);
            Mark(borrow); Add(38,38,40); Inc(36,-1); Mark(ok);
        }

        // For a product below Emin, shift right one trit per iteration.
        // The odd denominator precludes a half tie. The discarded digit
        // decides rounding unless it is 1, which retains the prior decision.
        /// <summary>
        /// Emit gradual underflow by shifting the coefficient right until its exponent reaches
        /// the minimum, retaining rounding information.
        /// </summary>
        /// <param name="zero">Label used if the result becomes zero.</param>
        private void Underflow(string zero)
        {
            string loop=Label(), end=Label(), low=Label(), next=Label();
            Mark(loop); Eq(37,41,end); Eq(36,0,zero);
            Set(43,0);
            for(int bit=1<<26;bit!=0;bit>>=1)
            {
                string skip=Label(); Set(44,3*bit); Lt(36,44,skip);
                Sub(36,36,44); Set(44,bit); Add(43,43,44); Mark(skip);
            }
            Eq(36,0,low); Set(44,1); Eq(36,44,next); Set(38,H+1); Go(next);
            Mark(low); Set(38,0); Mark(next); Move(36,43); Inc(37,1); Go(loop);
            Mark(end);
        }

        /// <summary>
        /// Shift a nonzero magnitude toward the normalized range, stopping at the minimum
        /// exponent, then branch to rounding.
        /// </summary>
        /// <param name="zero">Label for a zero result.</param>
        /// <param name="round">Label at which rounding proceeds after normalization.</param>
        private void Normalize(string zero, string round)
        {
            string start=Label(), loop=Label(), end=Label(), shiftLabel=Label();
            Lt(0,36,start); Eq(38,0,zero);
            Mark(start); Set(42,L);
            Mark(loop); Eq(37,41,end); Lt(36,42,shiftLabel); Go(end);
            Mark(shiftLabel); Shift(); Inc(37,-1); Go(loop);
            Mark(end); Go(round);
        }

        // Generate quotient trits by long division. At exit X38/X40
        // is the exact remainder fraction, including at gradual underflow.
        /// <summary>
        /// Emit the finite quotient using radix-three long division and retained remainder
        /// information.
        /// </summary>
        /// <param name="zero">Label for a zero result.</param>
        private void Quotient(string zero)
        {
            Sub(37,33,35); Inc(37,17);
            Move(38,32); Move(40,34); Set(36,0);
            string scale=Label(), raise=Label(), check=Label(), digit=Label(),
                   more=Label(), end=Label();
            Mark(scale); Add(42,38,38); Lt(42,40,check);
            Lt(37,41,raise);
            Move(42,40); Triple(42); Lt(38,42,digit);
            Mark(raise); Triple(40); Inc(37,1); Go(scale);
            Mark(check); Lt(37,41,zero); Go(digit);
            Mark(digit); Lt(38,40,more); Sub(38,38,40); Inc(36,1); Go(digit);
            Mark(more); Eq(37,41,end); Set(42,L-1); Lt(42,36,end);
            Triple(36); Triple(38); Inc(37,-1); Go(digit);
            Mark(end);
        }

        /// <summary>
        /// Round the unsigned magnitude with the selected tie rule, handle carry across
        /// exponent boundaries, restore the sign and branch for zero or infinity.
        /// </summary>
        /// <param name="mode">Tie-breaking mode for rounding the retained coefficient.</param>
        /// <param name="zero">Zero-result label.</param>
        /// <param name="inf">Infinity-result label.</param>
        /// <param name="done">Completed-result label.</param>
        private void Round(TieMode mode,string zero,string inf,string done)
        {
            // At H the next representable value is 3L = H+2.
            string ordinary=Label(), up=Label(), sign=Label(), tie=Label(), carry=Label();
            Set(42,Special-1); Lt(42,37,inf);
            Set(42,H); Lt(36,42,ordinary); Eq(36,42,sign);
            Move(36,42); Eq(38,0,tie); Go(carry);
            Mark(ordinary); Add(43,38,38); Lt(43,40,sign); Lt(40,43,up);
            Mark(tie);
            if(mode==TieMode.TowardZero) Go(sign);
            else
            {
                // Positive rank = m + (e-Emin)*3^17. Only parity matters.
                Sub(43,37,41); Add(43,43,36);
                for(int bit=1<<27;bit>=2;bit>>=1)
                {
                    string skip=Label(); Set(44,bit); Lt(43,44,skip);
                    Sub(43,43,44); Mark(skip);
                }
                Eq(43,0,sign);
            }
            Mark(up); Eq(36,42,carry); Inc(36,1); Go(sign);
            Mark(carry); Set(36,L); Inc(37,1); Set(42,Special); Eq(37,42,inf);
            Mark(sign); Eq(36,0,zero); Lt(0,39,done); Neg(36); Go(done);
        }

        /// <summary>
        /// Emit the selected float arithmetic operation, resolving special values, finite
        /// calculation, normalization and final rounding.
        /// </summary>
        /// <param name="op">Float binary operation selecting the arithmetic and special-value paths.</param>
        private void Binary(FloatBinaryOp op)
        {
            string zero=Label(), inf=Label(), nan=Label(), done=Label(), round=Label();
            Set(40,B); Set(41,Min); Set(45,Special); Set(39,1);
            foreach(var (m,e) in new[]{(32,33),(34,35)})
            {
                string next=Label();
                Lt(e,45,next); Eq(m,0,nan); Mark(next);
            }
            if(op.Operation is FloatBinaryKind.Add or FloatBinaryKind.Subtract)
            {
                if(op.Operation==FloatBinaryKind.Subtract) Neg(34);
                string left=Label(), right=Label(), finite=Label();
                Lt(33,45,right); Lt(35,45,left); Add(42,32,34); Eq(42,0,nan);
                Mark(left); Move(36,32); Move(37,33); Go(done);
                Mark(right); Lt(35,45,finite); Move(36,34); Move(37,35); Go(done);
                Mark(finite);
                string? normalize=optimize?Label():null;
                Sum(zero,done,normalize);
                if(normalize!=null) Mark(normalize);
                Normalize(zero,round);
            }
            else
            {
                Magnitude(32); Magnitude(34);
                string finite=Label();
                if(op.Operation==FloatBinaryKind.Multiply)
                {
                    string special=Label();
                    Eq(33,45,special); Lt(35,45,finite);
                    Mark(special); Eq(32,0,nan); Eq(34,0,nan); Go(inf);
                    Mark(finite); Eq(32,0,zero); Eq(34,0,zero);
                    Product();
                    string normal=Label();
                    Lt(41,37,normal); Underflow(zero); Mark(normal); Normalize(zero,round);
                }
                else
                {
                    string nonzero=Label();
                    Lt(33,45,finite); Eq(35,45,nan); Go(inf);
                    Mark(finite); Eq(35,45,zero); Lt(0,34,nonzero);
                    Eq(32,0,nan); Go(inf);
                    Mark(nonzero); Eq(32,0,zero); Quotient(zero);
                }
            }
            Mark(round); Round(op.Rounding,zero,inf,done);
            Mark(zero); Set(36,0); Set(37,Min); Go(done);
            Mark(nan); Set(36,0); Set(37,Special); Go(done);
            Mark(inf); Set(36,H); Set(37,Special); Lt(0,39,done); Neg(36);
            Mark(done);
        }
    }
}
