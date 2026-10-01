// Frozen lexical/semantic fixture. AlphaNeedle AlphaNeedle
namespace Fixture.A { public class Agent { public static int Ping() => 1; } }
namespace Fixture.B { public class Agent { public static int Ping() => 2; } }
namespace Fixture.Shared
{
    public class Base { public virtual int Work() => 1; }
    public class Derived : Base { public override int Work() => base.Work() + 1; }
    public static class Overloads
    {
        public static int M(int value) => value;
        public static int M(string value) => value.Length;
        public static int Go() => M(1) + M("AlphaNeedle") + Fixture.A.Agent.Ping() + Fixture.B.Agent.Ping();
    }
}
