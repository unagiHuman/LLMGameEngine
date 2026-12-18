using Engine.Core.Numerics.Prototypes;

namespace Engine.Physics;

/// <summary>
/// Bounded simultaneous joint projection and joint-nullspace contact correction.
/// All data are sub-iteration-local; velocity, angular momentum and warm state
/// are never modified. A rank/count fallback is decided before any pose change.
/// </summary>
internal static partial class RigidShapeJointProjection
{
    internal const string ContractId = "physics-shape-joint-nullspace-row32-ldl64-inv4096-fullprojection-commoncap025-q32.32-v2";
    internal const int MaximumJointRows = 32;
    private const long S = Fix64.Scale, PivotGuardRaw = 64, InverseResidualRaw = 4096, PoseCapRaw = S / 4;
    internal readonly record struct Motion(PhysicsVector3 Linear, PhysicsVector3 Angular);
    internal readonly record struct Row(int A, int B, PhysicsVector3 LinearA, PhysicsVector3 AngularA,
        PhysicsVector3 LinearB, PhysicsVector3 AngularB, long ErrorRaw);
    internal readonly record struct Mass(Fix64 Linear, PhysicsMatrix3 Angular);

    internal static bool TryCreate(ContactBody[] bodies, JointDefinition[] joints, out Projection? projection,Action<ContactBody[],ContactBody[]>? poseGuard=null,bool velocityMetric=false,bool coupled64=false,CoupledSymbolicMemo? coupledSymbolic=null,CoupledWorkspace? coupledWorkspace=null)
    {
        ArgumentNullException.ThrowIfNull(bodies); ArgumentNullException.ThrowIfNull(joints);
        projection = null;
        var preparation = coupled64 ? coupledWorkspace?.TryBegin(bodies) : null;
        using var workspaceUse = preparation?.Workspace.Enter(preparation, preparation.Generation);
        var indices = preparation?.Indices ?? new Dictionary<uint, int>();
        var mass = preparation?.Masses ?? new Mass[bodies.Length]; var ids = preparation?.Ids ?? new uint[bodies.Length];
        for (int i = 0; i < bodies.Length; i++)
        {
            ids[i] = bodies[i].State.Definition.Id;
            if (!indices.TryAdd(ids[i], i)) throw new RigidBodyException("DYNAMICS_POSITION_BODY");
            mass[i] = new(RigidContactSolver.InverseMass(bodies[i]), WorldInverse(bodies[i]));
        }
        int maximumRows = coupled64 ? MaximumCoupledJointRows : MaximumJointRows;
        var rows = preparation?.Rows ?? new List<Row>(maximumRows);var owners=preparation?.Owners ?? new List<(uint Id,int Channel)>();
        foreach (var d in joints.OrderBy(d => d.Id))
        {
            if (!indices.TryGetValue(d.BodyA, out int ai) || !indices.TryGetValue(d.BodyB, out int bi) || ai == bi)
                throw new RigidBodyException("DYNAMICS_POSITION_BODY");
            var a = bodies[ai]; var b = bodies[bi]; RigidJointSolver.Validate(d, a, b);
            if (RigidJointSolver.AdvancedKind(d.Kind))
            {
                foreach (var item in RigidJointSolver.AdvancedProjectionRows(d,a,b,velocityMetric))
                { var r=item.Row;rows.Add(new(ai,bi,r.LinearA,r.AngularA,r.LinearB,r.AngularB,item.Error));owners.Add((d.Id,10+r.Axis)); }
                if(rows.Count>maximumRows)return false;
                continue;
            }
            // Keep the first A/B transforms in their original order. Later hinge
            // directions reuse the same successful matrix, with no pose changes.
            bool prepareRotation = !RigidSolverPreparationPolicy.Legacy;
            PhysicsMatrix3 rotationA = default, rotationB = default;
            var ra = prepareRotation
                ? (rotationA = a.Geometry is { } geometryA ? geometryA.MatrixForOrientation(a.State.Orientation) : a.State.Orientation.ToMatrix3()).Transform(d.LocalAnchorA)
                : a.State.Orientation.Rotate(d.LocalAnchorA);
            var rb = prepareRotation
                ? (rotationB = b.Geometry is { } geometryB ? geometryB.MatrixForOrientation(b.State.Orientation) : b.State.Orientation.ToMatrix3()).Transform(d.LocalAnchorB)
                : b.State.Orientation.Rotate(d.LocalAnchorB);
            var error = b.State.Position + rb - a.State.Position - ra;
            foreach (var axis in preparation is null ? new[] { PhysicsVector3.UnitX, PhysicsVector3.UnitY, PhysicsVector3.UnitZ } : WorkspaceAxes)
            {rows.Add(PointRow(ai, bi, ra, rb, axis, PhysicsVector3.Dot(error, axis).Raw));owners.Add((d.Id,0));}
            if (d.Kind == JointKind.Hinge)
            {
                var axisA = Unit(prepareRotation ? rotationA.Transform(d.LocalAxisA) : a.State.Orientation.Rotate(d.LocalAxisA));
                var axisB = Unit(prepareRotation ? rotationB.Transform(d.LocalAxisB) : b.State.Orientation.Rotate(d.LocalAxisB));
                // At opposite axes the cross-product linearization is ambiguous;
                // preserve the existing angle solver through a pre-pose fallback.
                if (PhysicsVector3.Dot(axisA, axisB).Raw <= 0) return false;
                var tangent = prepareRotation ? rotationA.Transform(d.LocalReferenceA) : a.State.Orientation.Rotate(d.LocalReferenceA);
                tangent = Unit(tangent - axisA * PhysicsVector3.Dot(tangent, axisA));
                var bitangent = Unit(PhysicsVector3.Cross(axisA, tangent));
                var cross = PhysicsVector3.Cross(axisA, axisB);
                rows.Add(AngularRow(ai, bi, tangent, PhysicsVector3.Dot(cross, tangent).Raw));
                rows.Add(AngularRow(ai, bi, bitangent, PhysicsVector3.Dot(cross, bitangent).Raw));
                owners.Add((d.Id,1));owners.Add((d.Id,1));
                long angle = RigidJointSolver.Evaluate(d, a, b).AngleRaw;
                if ((!velocityMetric || d.LowerAngleRaw==d.UpperAngleRaw) && ActiveLimit(d, angle, out long limitError))
                {rows.Add(AngularRow(ai, bi, axisA, limitError));owners.Add((d.Id,2));}
            }
            if (rows.Count > maximumRows) return false;
        }
        var buffers = preparation?.Layout(rows.Count);
        var jacobian = buffers?.Rows ?? rows.ToArray();
        if (buffers is not null) rows.CopyTo(jacobian);
        var responses = coupled64 ? Array.Empty<Motion[]>() : jacobian.Select(r => Response(r, mass)).ToArray();
        var sparseResponses = coupled64 ? buffers?.Responses ?? jacobian.Select(r => SparseResponseFor(r, mass)).ToArray() : null;
        if (buffers is not null) for (int i = 0; i < jacobian.Length; i++) sparseResponses![i] = SparseResponseFor(jacobian[i], mass);
        var matrix = buffers?.Matrix ?? new long[rows.Count, rows.Count];
        for (int i = 0; i < rows.Count; i++) for (int j = i; j < rows.Count; j++)
            matrix[i, j] = matrix[j, i] = coupled64 ? DotSparse(jacobian[i], sparseResponses![j]) : Dot(jacobian[i], responses[j]);
        if (coupled64)
        {
            if (velocityMetric || !CoupledFactor.TryCreate(matrix, jacobian, out var factor, coupledSymbolic ?? preparation?.Workspace.Symbolic, buffers?.Factor)) return false;
            var rhs = buffers?.Rhs ?? jacobian.Select(r => checked(-r.ErrorRaw)).ToArray();
            if (buffers is not null) for (int i = 0; i < jacobian.Length; i++) rhs[i] = checked(-jacobian[i].ErrorRaw);
            if (!factor!.TrySolve(rhs, out var firstJointSolution)) return false;
            var rowOwners = buffers?.Owners ?? owners.ToArray();
            if (buffers is not null) owners.CopyTo(rowOwners);
            projection = new(ids, indices, mass, jacobian, responses, EmptyCoupledInverse, poseGuard, rowOwners, factor, sparseResponses, preparation, buffers, firstJointSolution);
            return true;
        }
        if (!PositiveMetric(matrix) || !TryInverse(matrix, out var inverse)) return false;
        projection = new(ids, indices, mass, jacobian, responses, inverse,poseGuard,owners.ToArray()); return true;
    }

    internal sealed partial class Projection
    {
        private readonly uint[] _ids;
        private readonly Dictionary<uint, int> _indices;
        private readonly Mass[] _mass;
        private readonly Row[] _rows;
        private readonly Motion[][] _responses;
        private readonly long[,] _inverse;
        private readonly Action<ContactBody[],ContactBody[]>? _poseGuard;
        private readonly (uint Id,int Channel)[] _owners;
        private readonly CoupledFactor? _coupledFactor;
        private readonly SparseResponse[]? _coupledResponses;
        private readonly CoupledPreparation? _workspacePreparation;
        private readonly CoupledProjectionBuffers? _workspaceBuffers;
        private readonly int _workspaceGeneration;
        private long[]? _firstJointSolution;
        private readonly uint _firstJointSolveGeneration;
        internal Projection(uint[] ids, Dictionary<uint, int> indices, Mass[] mass, Row[] rows, Motion[][] responses, long[,] inverse,Action<ContactBody[],ContactBody[]>? poseGuard,(uint,int)[] owners,CoupledFactor? coupledFactor=null,SparseResponse[]? coupledResponses=null,CoupledPreparation? workspacePreparation=null,CoupledProjectionBuffers? workspaceBuffers=null,long[]? firstJointSolution=null)
        {
            _ids = ids; _indices = indices; _mass = mass; _rows = rows; _responses = responses; _inverse = inverse; _poseGuard=poseGuard;
            _owners=owners;_coupledFactor=coupledFactor;_coupledResponses=coupledResponses;_workspacePreparation=workspacePreparation;
            _workspaceBuffers=workspaceBuffers;_workspaceGeneration=workspacePreparation?.Generation ?? 0;
            // The successful initial -ErrorRaw solve is valid only until this
            // factor's scratch is used again. Never retain it across a solve,
            // correction attempt, factor rebuild, or workspace generation.
            _firstJointSolution=firstJointSolution;_firstJointSolveGeneration=coupledFactor?.SolveGeneration ?? 0;
        }

        private Row ContactRow(ContactBody[] bodies,RigidContact c,PhysicsVector3 axis)
        {
            int a=_indices[c.BodyA];int b=_indices.TryGetValue(c.BodyB,out int bi)?bi:-1;
            return PointRow(a,b,c.Point-bodies[a].State.Position,b<0?default:c.Point-bodies[b].State.Position,axis,0);
        }
        internal long VelocityMetric(ContactBody[] bodies,RigidContact c,PhysicsVector3 x,PhysicsVector3 y)
        {
            var row=ContactRow(bodies,c,y);var free=Response(row,_mass);
            var cancel=Combine(_responses,Solve(_inverse,_rows.Select(r=>Dot(r,free)).ToArray()),bodies.Length);
            var projected=free.Select((m,i)=>new Motion(m.Linear-cancel[i].Linear,m.Angular-cancel[i].Angular)).ToArray();
            return Dot(ContactRow(bodies,c,x),projected);
        }
        internal void CorrectVelocity(ContactBody[] bodies,JointState[] states)
        {
            var velocity=bodies.Select(b=>new Motion(b.State.Velocity,RigidContactSolver.AngularVelocity(b))).ToArray();
            var lambda=Solve(_inverse,_rows.Select(r=>checked(-Dot(r,velocity))).ToArray());
            ApplyVelocity(bodies,states,lambda,null);
        }
        internal void ContactVelocityImpulse(ContactBody[] bodies,JointState[] states,RigidContact c,PhysicsVector3 impulse)
        {
            var row=ContactRow(bodies,c,impulse);var free=Response(row,_mass);
            var lambda=Solve(_inverse,_rows.Select(r=>checked(-Dot(r,free))).ToArray());
            ApplyVelocity(bodies,states,lambda,[row]);
        }
        internal int[] IndependentNormalIndices(ContactBody[] bodies,RigidContact[] contacts)
        {
            if(contacts.Length>32)throw RigidContactDiagnostics.Count(contacts, contacts.Length);
            // A finite patch may duplicate a rigid support row through several
            // triangles. Prefer distant points, then retain a deterministic
            // positive independent basis. The caller certifies every omitted
            // unilateral inequality after solving; dependence never licenses
            // an unchecked contact drop.
            var order=Enumerable.Range(0,contacts.Length).ToList();
            if(order.Count>1)
            {
                int first=0,second=1;System.Numerics.BigInteger best=-1;
                for(int i=0;i<contacts.Length;i++)for(int j=i+1;j<contacts.Length;j++)
                {
                    var a=contacts[i];var b=contacts[j];
                    if((a.BodyA,a.BodyB,a.ChildA,a.ChildB,a.Normal)!=(b.BodyA,b.BodyB,b.ChildA,b.ChildB,b.Normal))continue;
                    var d=a.Point-b.Point;var square=(System.Numerics.BigInteger)d.XRaw*d.XRaw+(System.Numerics.BigInteger)d.YRaw*d.YRaw+(System.Numerics.BigInteger)d.ZRaw*d.ZRaw;
                    if(square>best){best=square;first=i;second=j;}
                }
                order.Remove(first);order.Remove(second);order.Insert(0,second);order.Insert(0,first);
            }
            var selected=new List<int>();
            foreach(int index in order)
            {
                var ids=selected.Append(index).ToArray();var matrix=new long[ids.Length,ids.Length];
                for(int i=0;i<ids.Length;i++)for(int j=0;j<ids.Length;j++)
                    matrix[i,j]=VelocityMetric(bodies,contacts[ids[i]],contacts[ids[i]].Normal,contacts[ids[j]].Normal,contacts[ids[j]]);
                for(int i=0;i<ids.Length;i++)for(int j=0;j<i;j++)matrix[i,j]=matrix[j,i]=DynamicsMath.Divide((Int128)matrix[i,j]+matrix[j,i],2);
                if(PositiveMetric(matrix)&&TryInverse(matrix,out _))selected.Add(index);
            }
            selected.Sort();return selected.ToArray();
        }
        // A single Joint18 CCD TOI owns this optional memo. It never enters a
        // World, codec, ordinary solve, independent basis, or friction metric.
        internal sealed class NormalMetricMemo
        {
            private readonly record struct BodyKey(RigidBodyDefinition Definition,
                PhysicsVector3 Position, PhysicsQuaternion Orientation, bool IsStatic,
                bool IsKinematic, RigidGeometry? Geometry);
            private Projection? _owner;
            private BodyKey[]? _bodyKeys;
            private RigidContact[]? _contacts;
            private long[,]? _directed;
            private bool[,]? _valid;
            private bool _discarded;

            // Called only after the existing contact-count guard and only for
            // n>0. Keys perform raw equality, never validation or row math.
            internal bool TryBind(Projection owner, ContactBody[] bodies, RigidContact[] contacts)
            {
                if (_discarded) return false;
                if (_owner is null)
                {
                    var keys = new BodyKey[bodies.Length];
                    for (int i = 0; i < bodies.Length; i++)
                    {
                        var b = bodies[i];
                        keys[i] = new(b.State.Definition, b.State.Position, b.State.Orientation,
                            b.IsStatic, b.IsKinematic, b.Geometry);
                    }
                    var rows = (RigidContact[])contacts.Clone();
                    var directed = new long[contacts.Length, contacts.Length];
                    var valid = new bool[contacts.Length, contacts.Length];
                    _bodyKeys = keys; _contacts = rows; _directed = directed; _valid = valid;
                    _owner = owner;
                    return true;
                }
                var boundKeys = _bodyKeys!; var boundContacts = _contacts!;
                if (!ReferenceEquals(_owner, owner) || boundKeys.Length != bodies.Length
                    || boundContacts.Length != contacts.Length) return Discard();
                for (int i = 0; i < contacts.Length; i++)
                    if (boundContacts[i] != contacts[i]) return Discard();
                for (int i = 0; i < bodies.Length; i++)
                {
                    var key = boundKeys[i]; var b = bodies[i];
                    if (key.Definition != b.State.Definition || key.Position != b.State.Position
                        || key.Orientation != b.State.Orientation || key.IsStatic != b.IsStatic
                        || key.IsKinematic != b.IsKinematic || !ReferenceEquals(key.Geometry, b.Geometry))
                        return Discard();
                }
                return true;
            }
            private bool Discard()
            {
                _discarded = true; _owner = null; _bodyKeys = null; _contacts = null;
                _directed = null; _valid = null;
                return false;
            }
            internal long Read(ContactBody[] bodies, RigidContact[] contacts, int i, int j)
            {
                if (_valid![i, j]) return _directed![i, j];
                // Preserve the original y-row/Response/Dot/Solve/Combine/x-row
                // evaluation and RNE. Failed evaluations are never memoized.
                long value = _owner!.VelocityMetric(bodies, contacts[i], contacts[i].Normal,
                    contacts[j].Normal, contacts[j]);
                _directed![i, j] = value; _valid![i, j] = true;
                return value;
            }
        }
        internal void SolveContactNormals(ContactBody[] bodies,JointState[] states,RigidContact[] contacts,long[] target,long[] normal,NormalMetricMemo? memo=null,bool allNormalConstraints=false)
        {
            int n=contacts.Length;if(n>32)throw RigidContactDiagnostics.Count(contacts, contacts.Length);
            var k=new long[n,n];
            bool reuse=n!=0 && memo is not null && memo.TryBind(this,bodies,contacts);
            for(int i=0;i<n;i++)for(int j=0;j<n;j++)
                k[i,j]=reuse ? memo!.Read(bodies,contacts,i,j)
                    :VelocityMetric(bodies,contacts[i],contacts[i].Normal,contacts[j].Normal,contacts[j]);
            // Use one symmetric metric, just as in the bilateral certificate.
            for(int i=0;i<n;i++)for(int j=0;j<i;j++)k[i,j]=k[j,i]=DynamicsMath.Divide((Int128)k[i,j]+k[j,i],2);
            var velocity=bodies.Select(b=>new Motion(b.State.Velocity,RigidContactSolver.AngularVelocity(b))).ToArray();
            var rhs=new long[n];for(int i=0;i<n;i++)
            {
                Int128 sum=0;for(int j=0;j<n;j++)sum+=(Int128)k[i,j]*normal[j];
                rhs[i]=checked(target[i]-Dot(ContactRow(bodies,contacts[i],contacts[i].Normal),velocity)+PhysicsMath.RoundProductSum(sum));
            }
            var active=(allNormalConstraints ? IndependentNormalIndices(bodies,contacts) : Enumerable.Range(0,n)).ToList();var next=new long[n];bool solved=false;
            for(int trial=0;trial<64;trial++)
            {
                Array.Clear(next);
                var matrix=new long[active.Count,active.Count];for(int i=0;i<active.Count;i++)for(int j=0;j<active.Count;j++)matrix[i,j]=k[active[i],active[j]];
                if(!PositiveMetric(matrix)||!TryInverse(matrix,out var inverse))throw new RigidBodyException("JOINT_CCD_CONTACT_METRIC");
                var amounts=Solve(inverse,active.Select(i=>rhs[i]).ToArray());
                int remove=-1;long lowest=0;for(int i=0;i<active.Count;i++){next[active[i]]=amounts[i];if(amounts[i]<lowest){lowest=amounts[i];remove=i;}}
                if(remove>=0){active.RemoveAt(remove);continue;}
                if(allNormalConstraints){int zero=Array.FindIndex(amounts,x=>x==0);if(zero>=0){active.RemoveAt(zero);continue;}}
                int add=-1;for(int i=0;i<n;i++)
                {
                    if(active.Contains(i))continue;Int128 sum=0;for(int j=0;j<n;j++)sum+=(Int128)k[i,j]*next[j];
                    if(PhysicsMath.RoundProductSum(sum)<rhs[i]-64){add=i;break;}
                }
                if(add>=0){active.Add(add);active.Sort();continue;}solved=true;break;
            }
            if(!solved)throw new RigidBodyException("JOINT_CCD_CONTACT_ACTIVE_LIMIT");
            for(int i=0;i<n;i++)if(next[i]>512*S)throw new RigidBodyException("DYNAMICS_IMPULSE_BOUNDS");
            var rows=contacts.Select((c,i)=>ContactRow(bodies,c,c.Normal*Fix64.FromRaw(next[i]-normal[i]))).ToArray();
            var free=new Motion[bodies.Length];foreach(var row in rows)
            {var response=Response(row,_mass);for(int i=0;i<free.Length;i++)free[i]=new(free[i].Linear+response[i].Linear,free[i].Angular+response[i].Angular);}
            var lambda=Solve(_inverse,_rows.Select(r=>checked(-Dot(r,free))).ToArray());ApplyVelocity(bodies,states,lambda,rows);
            Array.Copy(next,normal,n);
        }
        private long VelocityMetric(ContactBody[] bodies,RigidContact xContact,PhysicsVector3 x,PhysicsVector3 y,RigidContact yContact)
        {
            var row=ContactRow(bodies,yContact,y);var free=Response(row,_mass);
            var cancel=Combine(_responses,Solve(_inverse,_rows.Select(r=>Dot(r,free)).ToArray()),bodies.Length);
            var projected=free.Select((m,i)=>new Motion(m.Linear-cancel[i].Linear,m.Angular-cancel[i].Angular)).ToArray();
            return Dot(ContactRow(bodies,xContact,x),projected);
        }
        private void ApplyVelocity(ContactBody[] bodies,JointState[] states,long[] lambda,Row[]? contacts)
        {
            // Combine generalized momenta before publishing even private body
            // copies. Applying a large free impulse first can violate bounds
            // although the complete constrained response is well within them.
            Motion[] Momentum(Row r)
            {
                var result=new Motion[bodies.Length];result[r.A]=new(r.LinearA,r.AngularA);
                if(r.B>=0)result[r.B]=new(r.LinearB,r.AngularB);return result;
            }
            var momentum=Combine(_rows.Select(Momentum).ToArray(),lambda,bodies.Length);
            foreach(var row in contacts??[])
            {var free=Momentum(row);for(int i=0;i<bodies.Length;i++)momentum[i]=new(momentum[i].Linear+free[i].Linear,momentum[i].Angular+free[i].Angular);}
            var next=(ContactBody[])bodies.Clone();
            for(int i=0;i<next.Length;i++)
            {
                if(next[i].IsStatic)continue;
                next[i]=next[i] with {State=next[i].State with{Velocity=next[i].State.Velocity+momentum[i].Linear*_mass[i].Linear,AngularMomentum=next[i].State.AngularMomentum+momentum[i].Angular}};
                RigidContactSolver.Validate(next[i],false);
            }
            var pending=(JointState[])states.Clone();
            for(int i=0;i<_rows.Length;i++)
            {
                int j=Array.FindIndex(pending,s=>s.JointId==_owners[i].Id);if(j<0)throw new RigidBodyException("JOINT_CCD_STATE");
                var amount=Fix64.FromRaw(lambda[i]);var s=pending[j];
                pending[j]=_owners[i].Channel>=10?RigidJointSolver.AddAdvancedHardImpulse(s,_owners[i].Channel-10,lambda[i]):_owners[i].Channel switch
                {0=>s with{LinearImpulse=s.LinearImpulse+_rows[i].LinearB*amount},1=>s with{AlignmentImpulse=s.AlignmentImpulse+_rows[i].AngularB*amount},_=>s with{LimitImpulseRaw=checked(s.LimitImpulseRaw+lambda[i])}};
                DynamicsMath.Bound(pending[j].LinearImpulse,512*S);DynamicsMath.Bound(pending[j].AlignmentImpulse,512*S);
                if(Int128.Abs(pending[j].LimitImpulseRaw)>512*(Int128)S)throw new RigidBodyException("JOINT_STATE_BOUNDS");
            }
            Array.Copy(next,bodies,next.Length);Array.Copy(pending,states,pending.Length);
        }

        internal AngularClampTracker? AngularClamps { get; set; }
        internal void CorrectJoints(ContactBody[] candidate, AngularClampTracker tracker)
        {
            AngularClamps = tracker;
            var firstJointSolution = _firstJointSolution;
            _firstJointSolution = null;
            using var workspaceUse = _workspacePreparation?.Workspace.Enter(_workspacePreparation, _workspaceGeneration);
            CheckIndices(candidate);
            var rhs = _workspaceBuffers?.Rhs ?? _rows.Select(r => checked(-r.ErrorRaw)).ToArray();
            if (_workspaceBuffers is not null) for (int i = 0; i < _rows.Length; i++) rhs[i] = checked(-_rows[i].ErrorRaw);
            var workspace = _workspacePreparation?.Workspace;
            var amounts = firstJointSolution is not null && _coupledFactor?.SolveGeneration == _firstJointSolveGeneration
                ? firstJointSolution : SolveRows(rhs);
            Apply(candidate, CombineRows(amounts, candidate.Length, workspace?.Combined, workspace?.Sums),_poseGuard,workspace?.Next, AngularClamps);
        }
        internal void CorrectContact(ContactBody[] candidate, RigidContact contact, PhysicsVector3 pointA, PhysicsVector3 pointB, long depth,long activationRaw=RigidContactWorld.SlopRaw)
        {
            using var workspaceUse = _workspacePreparation?.Workspace.Enter(_workspacePreparation, _workspaceGeneration);
            CheckIndices(candidate);
            if (depth > RigidContactWorld.MaximumOverlapRaw) throw new RigidBodyException("DYNAMICS_DEEP_OVERLAP");
            if (depth <= activationRaw) return;
            if (!_indices.TryGetValue(contact.BodyA, out int ai)) throw new RigidBodyException("DYNAMICS_POSITION_BODY");
            int bi = _indices.TryGetValue(contact.BodyB, out int bodyB) ? bodyB : -1; // A plane has zero mass and no generalized DOFs.
            var ra = pointA - candidate[ai].State.Position; var rb = bi < 0 ? default : pointB - candidate[bi].State.Position;
            var row = PointRow(ai, bi, ra, rb, contact.Normal, 0); var free = Response(row, _mass);
            var rhs = _rows.Select(r => Dot(r, free)).ToArray();
            var cancel = CombineRows(SolveRows(rhs), candidate.Length);
            var projected = new Motion[candidate.Length];
            for (int i = 0; i < projected.Length; i++) projected[i] = new(free[i].Linear - cancel[i].Linear, free[i].Angular - cancel[i].Angular);
            CheckCoupledNullspace(projected, rhs);
            long effective = Dot(row, projected);
            // A fully constrained component cannot resolve an active contact.
            // Reject the whole candidate rather than deferring its residual.
            if (effective <= PivotGuardRaw) throw new RigidBodyException("DYNAMICS_POSITION_EFFECTIVE_MASS");
            var lambda = Fix64.FromRaw(Math.Min(PoseCapRaw, depth)) / Fix64.FromRaw(effective);
            for (int i = 0; i < projected.Length; i++) projected[i] = new(projected[i].Linear * lambda, projected[i].Angular * lambda);
            Apply(candidate, projected,_poseGuard,_workspacePreparation?.Workspace.Next, AngularClamps);
        }
        private void CheckIndices(ContactBody[] candidate)
        {
            if (_workspacePreparation is not null && _workspacePreparation.Generation != _workspaceGeneration)
                throw new RigidBodyException("DYNAMICS_POSITION_WORKSPACE");
            if (candidate.Length != _ids.Length) throw new RigidBodyException("DYNAMICS_POSITION_BODY");
            for (int i = 0; i < candidate.Length; i++) if (candidate[i].State.Definition.Id != _ids[i]) throw new RigidBodyException("DYNAMICS_POSITION_BODY");
        }
    }

    private static Row PointRow(int a, int b, PhysicsVector3 ra, PhysicsVector3 rb, PhysicsVector3 n, long error) =>
        new(a, b, -n, -PhysicsVector3.Cross(ra, n), n, PhysicsVector3.Cross(rb, n), error);
    private static Row AngularRow(int a, int b, PhysicsVector3 axis, long error) => new(a, b, default, -axis, default, axis, error);
    private static PhysicsMatrix3 WorldInverse(ContactBody body)
    {
        var x = RigidContactSolver.WorldInverseInertia(body, PhysicsVector3.UnitX);
        var y = RigidContactSolver.WorldInverseInertia(body, PhysicsVector3.UnitY);
        var z = RigidContactSolver.WorldInverseInertia(body, PhysicsVector3.UnitZ);
        // Fixed rounding can make transposed entries differ by a few raw units.
        // Use one explicitly symmetric generalized mass metric for projection.
        long xy = DynamicsMath.Divide((Int128)x.YRaw + y.XRaw, 2), xz = DynamicsMath.Divide((Int128)x.ZRaw + z.XRaw, 2), yz = DynamicsMath.Divide((Int128)y.ZRaw + z.YRaw, 2);
        return new(x.XRaw, xy, xz, xy, y.YRaw, yz, xz, yz, z.ZRaw);
    }
    private static Motion[] Response(Row row, Mass[] mass)
    {
        var response = new Motion[mass.Length];
        response[row.A] = new(row.LinearA * mass[row.A].Linear, mass[row.A].Angular.Transform(row.AngularA));
        if (row.B >= 0) response[row.B] = new(row.LinearB * mass[row.B].Linear, mass[row.B].Angular.Transform(row.AngularB));
        return response;
    }
    private static long Dot(Row row, Motion[] motion)
    {
        Int128 sum = 0;
        void Add(PhysicsVector3 a, PhysicsVector3 b)
        { sum = checked(sum + (Int128)a.XRaw * b.XRaw); sum = checked(sum + (Int128)a.YRaw * b.YRaw); sum = checked(sum + (Int128)a.ZRaw * b.ZRaw); }
        Add(row.LinearA, motion[row.A].Linear); Add(row.AngularA, motion[row.A].Angular);
        if (row.B >= 0) { Add(row.LinearB, motion[row.B].Linear); Add(row.AngularB, motion[row.B].Angular); }
        return PhysicsMath.RoundProductSum(sum);
    }
    private static Motion[] Combine(Motion[][] response, long[] amounts, int bodyCount,Motion[]? scratch=null)
    {
        var result = scratch ?? new Motion[bodyCount];
        for (int body = 0; body < bodyCount; body++)
        {
            long Component(bool angular, int axis)
            {
                Int128 sum = 0;
                for (int row = 0; row < response.Length; row++)
                {
                    var v = angular ? response[row][body].Angular : response[row][body].Linear;
                    long value = axis == 0 ? v.XRaw : axis == 1 ? v.YRaw : v.ZRaw;
                    sum = checked(sum + (Int128)value * amounts[row]);
                }
                return PhysicsMath.RoundProductSum(sum);
            }
            result[body] = new(new(Component(false, 0), Component(false, 1), Component(false, 2)), new(Component(true, 0), Component(true, 1), Component(true, 2)));
        }
        return result;
    }
    private static long[] Solve(long[,] inverse, long[] rhs)
    {
        var result = new long[rhs.Length];
        for (int i = 0; i < rhs.Length; i++)
        {
            Int128 sum = 0;
            for (int j = 0; j < rhs.Length; j++) sum = checked(sum + (Int128)inverse[i, j] * rhs[j]);
            result[i] = PhysicsMath.RoundProductSum(sum);
        }
        return result;
    }
    private static bool PositiveMetric(long[,] matrix)
    {
        int n = matrix.GetLength(0); var l = new Fix64[n, n]; var diagonal = new Fix64[n];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < i; j++)
            {
                var value = Fix64.FromRaw(matrix[i, j]);
                for (int k = 0; k < j; k++) value -= l[i, k] * diagonal[k] * l[j, k];
                l[i, j] = value / diagonal[j];
            }
            var pivot = Fix64.FromRaw(matrix[i, i]);
            for (int k = 0; k < i; k++) pivot -= l[i, k] * diagonal[k] * l[i, k];
            if (pivot.Raw <= PivotGuardRaw) return false;
            diagonal[i] = pivot; l[i, i] = Fix64.One;
        }
        return true;
    }
    private static bool TryInverse(long[,] matrix, out long[,] inverse)
    {
        int n = matrix.GetLength(0); var m = new Fix64[n, 2 * n]; inverse = new long[n, n];
        for (int i = 0; i < n; i++) for (int j = 0; j < n; j++)
        { m[i, j] = Fix64.FromRaw(matrix[i, j]); m[i, n + j] = i == j ? Fix64.One : Fix64.Zero; }
        for (int column = 0; column < n; column++)
        {
            int pivot = column;
            for (int row = column + 1; row < n; row++) if (Abs(m[row, column].Raw) > Abs(m[pivot, column].Raw)) pivot = row;
            // Strict greater-than retains the lowest row index on an exact tie.
            if (Abs(m[pivot, column].Raw) <= PivotGuardRaw) return false;
            if (pivot != column) for (int j = 0; j < 2 * n; j++) (m[column, j], m[pivot, j]) = (m[pivot, j], m[column, j]);
            var divisor = m[column, column]; for (int j = 0; j < 2 * n; j++) m[column, j] /= divisor;
            for (int row = 0; row < n; row++) if (row != column)
            {
                var factor = m[row, column];
                for (int j = 0; j < 2 * n; j++) m[row, j] -= factor * m[column, j];
            }
        }
        for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) inverse[i, j] = m[i, n + j].Raw;
        for (int i = 0; i < n; i++) for (int j = 0; j < n; j++)
        {
            Int128 sum = 0; for (int k = 0; k < n; k++) sum = checked(sum + (Int128)matrix[i, k] * inverse[k, j]);
            if (Int128.Abs((Int128)PhysicsMath.RoundProductSum(sum) - (i == j ? S : 0)) > InverseResidualRaw) return false;
        }
        return true;
    }
    private static void Apply(ContactBody[] candidate, Motion[] motion,Action<ContactBody[],ContactBody[]>? poseGuard,ContactBody[]? scratch, AngularClampTracker? tracker)
    {
        long maximum = 0;
        foreach (var m in motion) maximum = Math.Max(maximum, Math.Max(RigidShapeGeometry.LengthCeiling(m.Linear), RigidShapeGeometry.LengthCeiling(m.Angular)));
        if (maximum > PoseCapRaw)
        {
            // A common exact rational scale preserves the joint nullspace.
            // One raw of inward guard accounts for final component RNE errors.
            PhysicsVector3 Scale(PhysicsVector3 v) => new(DynamicsMath.Divide((Int128)v.XRaw * (PoseCapRaw - 1), maximum),
                DynamicsMath.Divide((Int128)v.YRaw * (PoseCapRaw - 1), maximum), DynamicsMath.Divide((Int128)v.ZRaw * (PoseCapRaw - 1), maximum));
            for (int i = 0; i < motion.Length; i++) motion[i] = new(Scale(motion[i].Linear), Scale(motion[i].Angular));
        }
        var next = scratch is not null && poseGuard is null ? scratch : (ContactBody[])candidate.Clone();
        if (ReferenceEquals(next, scratch)) Array.Copy(candidate, next, candidate.Length);
        for (int i = 0; i < next.Length; i++)
        {
            if (next[i].IsStatic) continue;
            var state = next[i].State; var q = state.Orientation; var angle = motion[i].Angular;
            if (angle != default)
            {
                q += (new PhysicsQuaternion(angle.XRaw, angle.YRaw, angle.ZRaw, 0) * q) * Fix64.FromRaw(S / 2);
                if (!q.TryNormalize(out q)) throw new RigidBodyException("DYNAMICS_ORIENTATION"); q = q.Canonicalize();
            }
            next[i] = next[i] with { State = state with { Position = state.Position + motion[i].Linear, Orientation = q } };
        }
        // Pose changes enter the private candidate together; root World performs
        // all state/residual checks before committing the authoritative Tick.
        poseGuard?.Invoke(candidate,next);
        // A pose correction can rotate a non-spherical inertia tensor under
        // unchanged world momentum. Recheck only changed orientations.
        for (int i = 0; i < next.Length; i++)
            if (candidate[i].State.Orientation != next[i].State.Orientation)
                next[i] = RigidAngularLimit.Finish(next[i], tracker);
        Array.Copy(next, candidate, next.Length);
    }
    private static PhysicsVector3 Unit(PhysicsVector3 v)
    {
        long maximum = Math.Max(Abs(v.XRaw), Math.Max(Abs(v.YRaw), Abs(v.ZRaw)));
        if (maximum == 0) throw new RigidBodyException("DYNAMICS_POSITION_AXIS");
        var scaled = v / Fix64.FromRaw(maximum); return scaled / scaled.Length();
    }
    private static bool ActiveLimit(JointDefinition d, long angle, out long error)
    {
        error = 0;
        if (!d.LimitEnabled || d.LowerAngleRaw == -RigidJointSolver.PiRaw && d.UpperAngleRaw == RigidJointSolver.PiRaw) return false;
        if (d.LowerAngleRaw == d.UpperAngleRaw) { error = Wrap((Int128)angle - d.LowerAngleRaw); return true; }
        if (angle >= d.LowerAngleRaw && angle <= d.UpperAngleRaw) return false;
        long lower = Wrap((Int128)angle - d.LowerAngleRaw), upper = Wrap((Int128)angle - d.UpperAngleRaw);
        error = Abs(lower) <= Abs(upper) ? lower : upper; return true;
    }
    private static long Wrap(Int128 angle)
    {
        Int128 period = 2 * (Int128)RigidJointSolver.PiRaw; angle %= period;
        if (angle > RigidJointSolver.PiRaw) angle -= period; else if (angle < -RigidJointSolver.PiRaw) angle += period;
        return checked((long)angle);
    }
    private static long Abs(long value) => value < 0 ? checked(-value) : value;
}
