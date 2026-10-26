using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

// Copy into a generated scene-game project. No renderer or window is created.
long s = Fix64.Scale;
var dimensions = new PhysicsVector3(s / 2, s / 2, s / 2);
var shapeCheck = RigidGeometry.ValidatePrimitiveDimensions(RigidGeometryKind.Box, dimensions);
if (!shapeCheck.IsValid) throw new InvalidOperationException(shapeCheck.Message);
var body = RigidShapeMassProperties.CreateBody(1, s, RigidGeometry.Box(dimensions), new(0, 2*s, 0));
var world = new RigidDynamicsWorld([body], [new(2, PhysicsVector3.UnitY, 0)], new(new(0, -s, 0)));
var preview = PhysicsPreview.Run(world, 24);
foreach (var observation in preview.Bodies)
    Console.WriteLine($"body={observation.BodyId}; omegaRaw={observation.MaximumAngularSpeedRaw}; speedRaw={observation.MaximumSpeedRaw}; contacts={observation.MaximumContactCount}; centreMarginRaw={observation.MinimumBoundsMarginRaw}");
Console.WriteLine($"completed={preview.CompletedTicks}; firstFailureTick={preview.FailureTick}; code={preview.Code}; message={preview.Message}");
// The original world still has Tick=0. Only explicitly adopt a successful candidate.
if (!preview.Succeeded) throw new InvalidOperationException(preview.Message);
