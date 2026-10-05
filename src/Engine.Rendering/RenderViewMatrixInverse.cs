using System.Numerics;
using System.Runtime.CompilerServices;

namespace Engine.Rendering;

// View uniforms are part of the CPU -> GPU coordinate contract. Matrix4x4.Invert
// selects different SIMD implementations in JIT and NativeAOT; a different inverse
// can change ray/depth decisions even when the source VP has identical float bits.
internal static class RenderViewMatrixInverse
{
    internal static bool TryInvert(Matrix4x4 matrix,out Matrix4x4 inverse)
    {
        inverse=default;
        if(!RenderMath.Finite(matrix))return false;
        // Fixed partial-pivot elimination in double, with one final rounding to the
        // existing float ABI. No heap allocation, SIMD reciprocal or fused operation.
        Span<double> rows=stackalloc double[32]
        {
            matrix.M11,matrix.M12,matrix.M13,matrix.M14,1,0,0,0,
            matrix.M21,matrix.M22,matrix.M23,matrix.M24,0,1,0,0,
            matrix.M31,matrix.M32,matrix.M33,matrix.M34,0,0,1,0,
            matrix.M41,matrix.M42,matrix.M43,matrix.M44,0,0,0,1
        };
        for(int column=0;column<4;column++)
        {
            int pivot=column;
            for(int row=column+1;row<4;row++)
                if(Math.Abs(rows[row*8+column])>Math.Abs(rows[pivot*8+column]))pivot=row;
            double divisor=rows[pivot*8+column];
            if(divisor==0||!double.IsFinite(divisor))return false;
            if(pivot!=column)
                for(int lane=0;lane<8;lane++)(rows[column*8+lane],rows[pivot*8+lane])=(rows[pivot*8+lane],rows[column*8+lane]);
            for(int lane=column+1;lane<8;lane++)rows[column*8+lane]/=divisor;
            rows[column*8+column]=1;
            for(int row=0;row<4;row++)
            {
                if(row==column)continue;
                double factor=rows[row*8+column];
                for(int lane=column+1;lane<8;lane++)rows[row*8+lane]-=Product(factor,rows[column*8+lane]);
                rows[row*8+column]=0;
            }
        }
        var result=new Matrix4x4(
            (float)rows[4],(float)rows[5],(float)rows[6],(float)rows[7],
            (float)rows[12],(float)rows[13],(float)rows[14],(float)rows[15],
            (float)rows[20],(float)rows[21],(float)rows[22],(float)rows[23],
            (float)rows[28],(float)rows[29],(float)rows[30],(float)rows[31]);
        if(!RenderMath.Finite(result))return false;
        inverse=result;
        return true;
    }

    // The call boundary fixes the product rounding before the following subtraction.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double Product(double left,double right)=>left*right;
}

// Public CPU coordinate evaluation uses the same float ABI as shader uniforms.
// Keep each product rounded before addition rather than selecting the BCL's
// runtime-specific Vector multiply/add estimate path.
internal static class RenderViewCoordinateMath
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    internal static float Product(float left,float right)=>left*right;
    internal static float Dot(Vector3 left,Vector3 right)
        =>(Product(left.X,right.X)+Product(left.Y,right.Y))+Product(left.Z,right.Z);
    internal static float LengthSquared(Vector3 value)=>Dot(value,value);
    internal static float Length(Vector3 value)=>MathF.Sqrt(LengthSquared(value));
    internal static Vector3 Divide(Vector3 value,float divisor)=>new(value.X/divisor,value.Y/divisor,value.Z/divisor);
    internal static Vector3 Scale(Vector3 value,float factor)=>new(Product(value.X,factor),Product(value.Y,factor),Product(value.Z,factor));
    internal static Vector3 Normalize(Vector3 value)=>Divide(value,Length(value));
    internal static float Ndc(float uv)=>Product(uv,2)-1;
    internal static float Uv(float ndc)=>Product(ndc,.5f)+.5f;
    internal static Vector4 Transform(Vector4 value,Matrix4x4 matrix)=>new(
        Sum(value.X,matrix.M11,value.Y,matrix.M21,value.Z,matrix.M31,value.W,matrix.M41),
        Sum(value.X,matrix.M12,value.Y,matrix.M22,value.Z,matrix.M32,value.W,matrix.M42),
        Sum(value.X,matrix.M13,value.Y,matrix.M23,value.Z,matrix.M33,value.W,matrix.M43),
        Sum(value.X,matrix.M14,value.Y,matrix.M24,value.Z,matrix.M34,value.W,matrix.M44));
    private static float Sum(float a,float b,float c,float d,float e,float f,float g,float h)
        =>((Product(a,b)+Product(c,d))+Product(e,f))+Product(g,h);
}
