using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics.Grains;
internal sealed record RoundCarryReport(bool Passed, int Cases, int OverflowCases, string[] Failures);
[JsonSerializable(typeof(RoundCarryReport))]
internal partial class RoundCarryJson : JsonSerializerContext { }
internal static partial class Program
{
    private static int RunRoundCarryFixtures(string output)
    {
        var failures=new List<string>(); int cases=0,overflow=0; const long scale=65536;
        static long Oracle(long value)
        {
            BigInteger magnitude=BigInteger.Abs(new BigInteger(value));
            BigInteger q=BigInteger.DivRem(magnitude,65536,out var r);
            if(2*r>65536 || 2*r==65536 && !q.IsEven) q++;
            return (long)(value<0?-q:q);
        }
        foreach(long floor in new long[]{-(1L<<47),-2,-1,0,1,(1L<<47)-1})
            for(long remainder=0;remainder<scale;remainder++)
            {
                long value=checked(floor*scale+remainder);long expected=Oracle(value),actual=GrainScalar.Round(value);cases++;
                if(actual!=expected && failures.Count<16)failures.Add($"round-{value}-{expected}-{actual}");
            }
        foreach(long value in new[]{long.MinValue,long.MinValue+1,long.MaxValue-1,long.MaxValue})
        {cases++;if(GrainScalar.Round(value)!=Oracle(value))failures.Add("endpoint-"+value);}
        foreach(Action action in new Action[]{()=>_ = new GrainScalar(long.MaxValue)*new GrainScalar(2),
                 ()=>_ = GrainVector.Dot(new(long.MaxValue,0,0),new(2,0,0)),
                 ()=>_ = GrainVector.Dot(new(3_037_000_499,3_037_000_499,0),new(3_037_000_499,3_037_000_499,0))})
        {
            bool threw=false;try{action();}catch(OverflowException){threw=true;}
            overflow++;if(!threw)failures.Add("caller-overflow-"+overflow);
        }
        var report=new RoundCarryReport(failures.Count==0,cases,overflow,failures.ToArray());
        File.WriteAllText(Path.Combine(output,"round-carry-fixtures.json"),JsonSerializer.Serialize(report,RoundCarryJson.Default.RoundCarryReport));
        Console.WriteLine($"round carry {report.Passed} cases={cases} overflow={overflow}");return report.Passed?0:1;
    }
}
