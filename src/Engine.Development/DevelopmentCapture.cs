namespace Engine.Development;

/// <summary>Prepares a capture lease after metadata validation. Preparation must not change the accepted capture.</summary>
public interface IDevelopmentCapture
{
    IDevelopmentCaptureCandidate Prepare(IDevelopmentGame game,string canonical,long epoch);
}

/// <summary>
/// Isolated captures own separate resources and can be discarded on failure before Commit.
/// Shared captures can change accepted native state; uncertain failures retain the old poison policy.
/// Commit publishes the prepared capture, without starting further rendering work.
/// </summary>
public interface IDevelopmentCaptureCandidate:IDisposable
{
    bool Isolated {get;}
    byte[] Capture();
    void Commit();
}
