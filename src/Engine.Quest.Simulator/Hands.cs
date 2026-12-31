using Silk.NET.OpenXR;
using T = Silk.NET.OpenXR.StructureType;
using XAction = Silk.NET.OpenXR.Action;

unsafe partial class Simulator
{
    sealed class Hands : IDisposable
    {
        ActionSet set;
        XAction aim, trigger, pulse;
        readonly Space[] spaces = new Space[2];
        readonly ulong[] paths = new ulong[2];
        readonly bool[] pressed = new bool[2];

        static ulong PathId(string value)
        {
            ulong id;
            Check(x.StringToPath(inst, value, &id), value);
            return id;
        }
        XAction Create(string name, ActionType type)
        {
            fixed (ulong* ids = paths)
            {
                var info = new ActionCreateInfo { Type = T.ActionCreateInfo, ActionType = type, CountSubactionPaths = 2, SubactionPaths = ids };
                var bytes = System.Text.Encoding.UTF8.GetBytes(name);
                bytes.CopyTo(new Span<byte>(info.ActionName, 64));
                bytes.CopyTo(new Span<byte>(info.LocalizedActionName, 128));
                XAction result;
                Check(x.CreateAction(set, &info, &result), name);
                return result;
            }
        }
        public void Attach(Session session)
        {
            var info = new ActionSetCreateInfo { Type = T.ActionSetCreateInfo };
            "game"u8.CopyTo(new Span<byte>(info.ActionSetName, 64));
            "Game"u8.CopyTo(new Span<byte>(info.LocalizedActionSetName, 128));
            Check(x.CreateActionSet(inst, &info, ref set), "create action set");
            string[] users = ["/user/hand/left", "/user/hand/right"];
            for (int i = 0; i < 2; i++) paths[i] = PathId(users[i]);
            aim = Create("aim", ActionType.PoseInput);
            trigger = Create("trigger", ActionType.FloatInput);
            pulse = Create("pulse", ActionType.VibrationOutput);
            var bindings = stackalloc ActionSuggestedBinding[6];
            for (int i = 0; i < 2; i++)
            {
                bindings[3 * i] = new(aim, PathId(users[i] + "/input/aim/pose"));
                bindings[3 * i + 1] = new(trigger, PathId(users[i] + "/input/trigger/value"));
                bindings[3 * i + 2] = new(pulse, PathId(users[i] + "/output/haptic"));
            }
            var suggested = new InteractionProfileSuggestedBinding
            {
                Type = T.InteractionProfileSuggestedBinding,
                InteractionProfile = PathId("/interaction_profiles/oculus/touch_controller"),
                CountSuggestedBindings = 6,
                SuggestedBindings = bindings
            };
            Check(x.SuggestInteractionProfileBinding(inst, &suggested), "Touch bindings");
            var local = set;
            var attach = new SessionActionSetsAttachInfo { Type = T.SessionActionSetsAttachInfo, CountActionSets = 1, ActionSets = &local };
            Check(x.AttachSessionActionSets(session, &attach), "attach");
            for (int i = 0; i < 2; i++)
            {
                var ci = new ActionSpaceCreateInfo { Type = T.ActionSpaceCreateInfo, Action = aim, SubactionPath = paths[i], PoseInActionSpace = new() { Orientation = new() { W = 1 } } };
                Check(x.CreateActionSpace(session, &ci, ref spaces[i]), "aim space");
            }
        }
        public float[]?[] Read(Session s, Space origin, long time, bool focused, int frame)
        {
            var data = new float[]?[2];
            if (!focused) { Array.Clear(pressed); return data; }
            var active = new ActiveActionSet { ActionSet = set };
            var sync = new ActionsSyncInfo { Type = T.ActionsSyncInfo, CountActiveActionSets = 1, ActiveActionSets = &active };
            var result = x.SyncAction(s, &sync);
            Check(result, "sync");
            if (result != Result.Success) { Array.Clear(pressed); return data; }
            for (int i = 0; i < 2; i++)
            {
                var loc = new SpaceLocation { Type = T.SpaceLocation };
                Check(x.LocateSpace(spaces[i], origin, time, &loc), "locate hand");
                if (((int)loc.LocationFlags & 3) != 3) { pressed[i] = false; continue; }
                var get = new ActionStateGetInfo { Type = T.ActionStateGetInfo, Action = trigger, SubactionPath = paths[i] };
                var state = new ActionStateFloat { Type = T.ActionStateFloat };
                Check(x.GetActionStateFloat(s, &get, &state), "trigger");
                bool down = state.IsActive != 0 && state.CurrentState > .5f;
                if (mode == "exercise")
                {
                    down = i == 0 ? frame >= 5 && frame < 15 : frame >= 10 && frame < 20;
                    loc.Pose.Position.Y += .1f * MathF.Sin(frame * .15f + i);
                }
                if (down && !pressed[i])
                {
                    var h = new HapticActionInfo { Type = T.HapticActionInfo, Action = pulse, SubactionPath = paths[i] };
                    var vibration = new HapticVibration { Type = T.HapticVibration, Duration = 30000000, Amplitude = .4f };
                    Console.WriteLine($"pulse hand={i} result={x.ApplyHapticFeedback(s, &h, (HapticBaseHeader*)&vibration)}");
                }
                pressed[i] = down;
                var p = loc.Pose.Position; var q = loc.Pose.Orientation;
                data[i] = [p.X, p.Y, p.Z, q.X, q.Y, q.Z, q.W, down ? 1 : 0];
            }
            return data;
        }
        public void Dispose()
        {
            foreach (var space in spaces) if (space.Handle != 0) x.DestroySpace(space);
            if (set.Handle != 0) x.DestroyActionSet(set);
        }
    }
}
