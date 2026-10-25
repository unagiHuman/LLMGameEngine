namespace Engine.Physics;

internal static class RigidContactDiagnostics
{
    // Called only on the existing refusal path. No contacts are dropped.
    internal static RigidBodyException Count(IEnumerable<RigidContact> contacts, int count) =>
        new("JOINT_CCD_CONTACT_COUNT", $"contactCount={count}; minimum=0; maximum=32; bodies=[{string.Join(',', contacts.SelectMany(c => new[] { c.BodyA, c.BodyB }).Distinct().Order())}]; guide=docs/getting-started.md#physics-adjustment-guide");
}
