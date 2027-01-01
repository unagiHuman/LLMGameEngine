using Silk.NET.OpenXR;
using T = Silk.NET.OpenXR.StructureType;
using XAction = Silk.NET.OpenXR.Action;

namespace Engine.XR.OpenXR;

public sealed unsafe partial class OpenXRHost
{
    sealed class Hands : IDisposable
    {
        ActionSet set;
        XAction aim, trigger, pulse, grip, squeeze, stick, primary, secondary, click;
        readonly Space[] spaces = new Space[4];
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
            grip = Create("grip", ActionType.PoseInput);
            squeeze = Create("squeeze", ActionType.FloatInput);
            stick = Create("stick", ActionType.Vector2fInput);
            primary = Create("primary", ActionType.BooleanInput);
            secondary = Create("secondary", ActionType.BooleanInput);
            click = Create("stick_click", ActionType.BooleanInput);
            var bindings = stackalloc ActionSuggestedBinding[18];
            int count = 0;
            for (int i = 0; i < 2; i++)
            {
                string root = users[i] + "/input/";
                bindings[count++] = new(aim, PathId(root + "aim/pose"));
                bindings[count++] = new(grip, PathId(root + "grip/pose"));
                bindings[count++] = new(trigger, PathId(root + "trigger/value"));
                bindings[count++] = new(squeeze, PathId(root + "squeeze/value"));
                bindings[count++] = new(stick, PathId(root + "thumbstick"));
                bindings[count++] = new(click, PathId(root + "thumbstick/click"));
                bindings[count++] = new(primary, PathId(root + (i == 0 ? "x" : "a") + "/click"));
                bindings[count++] = new(secondary, PathId(root + (i == 0 ? "y" : "b") + "/click"));
                bindings[count++] = new(pulse, PathId(users[i] + "/output/haptic"));
            }
            var suggested = new InteractionProfileSuggestedBinding
            {
                Type = T.InteractionProfileSuggestedBinding,
                InteractionProfile = PathId("/interaction_profiles/oculus/touch_controller"),
                CountSuggestedBindings = (uint)count,
                SuggestedBindings = bindings
            };
            Check(x.SuggestInteractionProfileBinding(inst, &suggested), "Touch bindings");
            var local = set;
            var attach = new SessionActionSetsAttachInfo { Type = T.SessionActionSetsAttachInfo, CountActionSets = 1, ActionSets = &local };
            Check(x.AttachSessionActionSets(session, &attach), "attach");
            for (int i = 0; i < 2; i++)
            {
                var ci = new ActionSpaceCreateInfo { Type = T.ActionSpaceCreateInfo, Action = aim, SubactionPath = paths[i], PoseInActionSpace = new() { Orientation = new() { W = 1 } } };
                Check(x.CreateActionSpace(session, &ci, ref spaces[i]), "aim space"); ci.Action = grip; Check(x.CreateActionSpace(session, &ci, ref spaces[i + 2]), "grip space");
                Console.WriteLine($"owned-spaces={spaces[i].Handle:X16},{spaces[i + 2].Handle:X16}");
            }
        }
        float Button(Session session, int hand, XAction action)
        {
            var get = new ActionStateGetInfo { Type = T.ActionStateGetInfo, Action = action, SubactionPath = paths[hand] };
            var b = new ActionStateBoolean { Type = T.ActionStateBoolean };
            Check(x.GetActionStateBoolean(session, &get, &b), "button");
            return b.IsActive != 0 && b.CurrentState != 0 ? 1 : 0;
        }
        public XRController?[] Read(Session s, Space origin, long time, bool focused, int frame)
        {
            var data = new XRController?[2];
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
                float value = state.IsActive != 0 ? state.CurrentState : 0;
                get.Action = squeeze;
                Check(x.GetActionStateFloat(s, &get, &state), "squeeze");
                float held = state.IsActive != 0 ? state.CurrentState : 0;
                get.Action = stick;
                var axis = new ActionStateVector2f { Type = T.ActionStateVector2f };
                Check(x.GetActionStateVector2(s, &get, &axis), "stick");
                float sx = axis.IsActive != 0 ? axis.CurrentState.X : 0, sy = axis.IsActive != 0 ? -axis.CurrentState.Y : 0;
                var handle = new SpaceLocation { Type = T.SpaceLocation };
                Check(x.LocateSpace(spaces[i + 2], origin, time, &handle), "locate grip");
                var pose = ((int)handle.LocationFlags & 3) == 3 ? handle.Pose : loc.Pose;
                float a = Button(s, i, primary), b = Button(s, i, secondary), thumb = Button(s, i, click);
                if (mode is "exercise" or "restart")
                {
                    value = i == 1 && frame is >= 42 and < 46 || i == 0 && frame is >= 50 and < 54 ? 1 : 0;
                    held = i == 1 && frame is >= 8 and < 26 ? 1 : 0;
                    sy = i == 0 && frame is >= 30 and < 38 ? -1 : 0;
                    sx = 0; thumb = 0; a = 0; b = i == 0 && frame == 39 ? 1 : 0;
                    float lift = Math.Clamp((frame - 10) * .025f, 0, .4f);
                    loc.Pose.Position = new(i == 0 ? -.3f : .3f, -.3f, -.55f);
                    loc.Pose.Orientation = new(0, 0, 0, 1);
                    if (i == 1 && frame is >= 40 and < 49) loc.Pose.Position = new(.85f, -.05f, -.55f);
                    pose = loc.Pose;
                    if (i == 1 && frame < 30) pose.Position = new(.3f, -.3f + lift, -.55f - lift);
                }
                bool down = value > .5f;
                if (down && !pressed[i])
                {
                    var h = new HapticActionInfo { Type = T.HapticActionInfo, Action = pulse, SubactionPath = paths[i] };
                    var vibration = new HapticVibration { Type = T.HapticVibration, Duration = 30000000, Amplitude = .4f };
                    Console.WriteLine($"pulse hand={i} result={x.ApplyHapticFeedback(s, &h, (HapticBaseHeader*)&vibration)}");
                }
                pressed[i] = down;
                data[i] = new(ToPose(loc.Pose), ToPose(pose), value, held, new(sx, sy), a != 0, b != 0, thumb != 0);
            }
            return data;
        }
        public void Vibrate(Session session, int i, (float Amplitude, int Milliseconds) request)
        {
            if (request.Milliseconds <= 0) return;
            var info = new HapticActionInfo { Type = T.HapticActionInfo, Action = pulse, SubactionPath = paths[i] };
            var effect = new HapticVibration { Type = T.HapticVibration, Duration = request.Milliseconds * 1_000_000L, Amplitude = request.Amplitude };
            // Haptics are optional. Missing output cannot interrupt rendering.
            var result = x.ApplyHapticFeedback(session, &info, (HapticBaseHeader*)&effect);
            if ((int)result < 0) Console.WriteLine($"haptic hand={i} result={result}");
        }
        public void Dispose()
        {
            foreach (var space in spaces) DestroySpace(space);
            if (set.Handle != 0) Cleanup(x.DestroyActionSet(set), "destroy action set");
        }
    }
}
