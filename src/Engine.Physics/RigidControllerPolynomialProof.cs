using System.Numerics;

namespace Engine.Physics;

public static partial class RigidShapeSweep
{
    // Exact de Casteljau halves, common positive integer factors only. A
    // negative control coefficient alone is insufficient to reject a positive
    // curved polynomial. Accepted leaves must cover the whole original [0,1].
    private static bool CertifiedControllerPolynomialNonnegative(BigInteger[] power)
    {
        int degree=power.Length-1;
        if(degree<0||degree>6)return false;
        BigInteger common=1;
        for(int i=2;i<=degree;i++)common*=i;
        var initial=new BigInteger[degree+1];
        for(int i=0;i<=degree;i++)for(int k=0;k<=i;k++)
            initial[i]+=power[k]*YawChoose(i,k)*(common/YawChoose(degree,k));
        var pending=new Stack<BigInteger[]>();pending.Push(initial);
        for(int attempt=0;attempt<MaximumBisectionIterations&&pending.Count>0;attempt++)
        {
            var coefficients=pending.Pop();bool positive=true;
            foreach(var coefficient in coefficients)if(coefficient.Sign<0){positive=false;break;}
            if(positive)continue;
            if(coefficients[0].Sign<0||coefficients[degree].Sign<0||degree==0)return false;
            var left=new BigInteger[degree+1];var right=new BigInteger[degree+1];
            BigInteger[] row=(BigInteger[])coefficients.Clone();
            left[0]=row[0]<<degree;right[degree]=row[degree]<<degree;
            for(int level=1;level<=degree;level++)
            {
                var next=new BigInteger[degree-level+1];
                for(int i=0;i<next.Length;i++)next[i]=row[i]+row[i+1];
                row=next;
                left[level]=row[0]<<(degree-level);
                right[degree-level]=row[^1]<<(degree-level);
            }
            pending.Push(right);pending.Push(left);
        }
        return pending.Count==0;
    }
}
