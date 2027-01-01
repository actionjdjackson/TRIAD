using Triad.Float;

namespace Triad.Tir;

/// <summary>
/// Adds direct REBEL-6 complex scalar operations using two Float27 words per real or
/// imaginary component.
/// </summary>
public static partial class Rebel6Float27
{
    /// <summary>
    /// Emits component-wise operations, special-value handling and exact product-combination
    /// calls for complex instructions.
    /// </summary>
    private sealed partial class Code
    {
        // Inputs a+bi and c+di occupy X60..67, real component first.
        /// <summary>
        /// Emit the signed special-product marker used before exact finite multiplication;
        /// infinity times zero branches to NaN.
        /// </summary>
        /// <param name="r">Register for marker zero (finite pair) or signed one (infinite product).</param>
        /// <param name="a">First operand's significand register; exponent follows it.</param>
        /// <param name="b">Second operand's significand register; exponent follows it.</param>
        /// <param name="nan">Label for an invalid special product.</param>
        private void SpecialTerm(int r,int a,int b,string nan)
        {
            string check=Label(), normal=Label(), done=Label();
            Eq(a+1,45,check); Lt(b+1,45,normal);
            Mark(check); Eq(a,0,nan); Eq(b,0,nan);
            Set(39,1); Move(32,a); Move(34,b); Magnitude(32); Magnitude(34);
            Move(r,39); Go(done); Mark(normal); Set(r,0); Mark(done);
        }

        /// <summary>
        /// Emit two signed products combined into a scalar component, handling NaN and
        /// infinity before calling the exact finite helper.
        /// </summary>
        /// <param name="a">First product's left component-pair base register.</param>
        /// <param name="b">First product's right component-pair base register.</param>
        /// <param name="c">Second product's left component-pair base register.</param>
        /// <param name="d">Second product's right component-pair base register.</param>
        /// <param name="subtract">True to subtract the second product.</param>
        /// <param name="op">Complex instruction determining rounding and whether to divide by the precomputed norm.</param>
        private void Combined(int a,int b,int c,int d,bool subtract,ComplexOp op)
        {
            string nan=Label(), done=Label(), finite=Label(), infinity=Label();
            Set(45,Special);
            SpecialTerm(82,a,b,nan); SpecialTerm(83,c,d,nan);
            if(subtract) Neg(83);
            Add(84,82,83); Lt(84,0,infinity); Lt(0,84,infinity);
            Eq(82,0,finite); Go(nan);
            Mark(infinity); Set(36,H); Set(37,Special); Lt(0,84,done); Neg(36); Go(done);
            Mark(nan); Set(36,0); Set(37,Special); Go(done);
            Mark(finite);
            Term(70,a,b); Term(73,c,d,subtract);
            Set(122,op.Rounding==TieMode.EvenRank?0:1);
            Set(123,op.Operation==ComplexKind.Div?0:1);
            Call("cxcomponent",121,components);
            Mark(done);
        }

        /// <summary>
        /// Load component pairs from their homes and lower complex construction, projections,
        /// comparison and arithmetic into native instructions.
        /// </summary>
        /// <param name="op">Complex instruction including operation, operand homes, result type and rounding rule.</param>
        /// <exception cref="NotSupportedException">Operation is outside the emitter's complex subset.</exception>
        private void ComplexInstruction(ComplexOp op)
        {
            Read(60,op.Left);
            if(op.Right!=null) Read(64,op.Right);
            // Save the computed real component while the imaginary component is evaluated.
            void SaveReal(){Move(50,36); Move(51,37);}
            // Move the second component to the imaginary result pair and restore the saved
            // real pair.
            void Join(){Move(38,36); Move(39,37); Move(36,50); Move(37,51);}
            // Copy two selected component pairs into the four-word result convention.
            void Pair(int a,int b)
            {
                Move(36,a); Move(37,a+1); Move(38,b); Move(39,b+1);
            }
            // Set the scalar float arithmetic operand pairs from selected complex components.
            void Args(int a,int b)
            {
                Move(32,a); Move(33,a+1); Move(34,b); Move(35,b+1);
            }
            switch(op.Operation)
            {
                case ComplexKind.Make: Pair(60,64); break;
                case ComplexKind.Real: Move(36,60); Move(37,61); break;
                case ComplexKind.Imag: Move(36,62); Move(37,63); break;
                case ComplexKind.Neg: Pair(60,62); Neg(36); Neg(38); break;
                case ComplexKind.Conj: Pair(60,62); Neg(38); break;
                case ComplexKind.Eq or ComplexKind.Ne:
                    string end=Label();
                    Args(60,64); Compare(FloatPredicate.Equal); Eq(36,0,end);
                    Args(62,66); Compare(FloatPredicate.Equal); Mark(end);
                    if(op.Operation==ComplexKind.Ne){Neg(36); Inc(36,1);}
                    break;
                case ComplexKind.Add or ComplexKind.Sub:
                    var kind=op.Operation==ComplexKind.Add?FloatBinaryKind.Add:FloatBinaryKind.Subtract;
                    var scalar=new FloatBinaryOp(op.Dest!,op.ResultType.Component,kind,op.Left,op.Right!,op.Rounding);
                    Args(60,64); Binary(scalar); SaveReal();
                    Args(62,66); Binary(scalar); Join(); break;
                case ComplexKind.Abs2: Combined(60,60,62,62,false,op); break;
                case ComplexKind.Mul:
                    Combined(60,64,62,66,true,op); SaveReal();
                    Combined(60,66,62,64,false,op); Join(); break;
                case ComplexKind.Div:
                    string nonfinite=Label(), valid=Label(), nan=Label(), done=Label();
                    Set(45,Special);
                    Eq(65,45,nonfinite); Eq(67,45,nonfinite);
                    Lt(64,0,valid); Lt(0,64,valid); Eq(66,0,nan);
                    Mark(valid);
                    Term(76,64,64); Term(79,66,66);
                    Combined(60,64,62,66,false,op); SaveReal();
                    Combined(62,64,60,66,true,op); Join(); Go(done);
                    Mark(nonfinite);
                    Eq(61,45,nan); Eq(63,45,nan);
                    foreach(int m in new[]{64,66})
                    {
                        string finite=Label(); Lt(m+1,45,finite); Eq(m,0,nan); Mark(finite);
                    }
                    Set(36,0); Set(37,Min); Set(38,0); Set(39,Min); Go(done);
                    Mark(nan); Set(36,0); Set(37,Special); Set(38,0); Set(39,Special); Mark(done);
                    break;
                default: throw new NotSupportedException(op.Operation.ToString());
            }
        }
    }
}
