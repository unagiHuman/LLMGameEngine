using System.Runtime.InteropServices;

namespace MeatVolumePrototype;

// Match play-flow.ts. Only measurements, boolean facts and commands cross WASM.
[Flags] internal enum ViewInput { Released=1, Ready=2, Wild=4, Travel=8, Fast=16 }
[Flags] internal enum ViewEffect {
  Destination=7, StopFast=8, LowerSaw=16, ForgetLine=32, VisitDeer=64,
  ClearBoard=128, LeaveEditor=256, FullDeer=512, LowerKnife=1024, ResetSelection=2048
}
[Flags] internal enum TapHit { Deer=1, Rock=2, Dish=4, Fire=8, Nailed=16 }
[Flags] internal enum SceneFact {
  Flow=1, Flying=2, Board=4, Armed=8, Ready=16, Plan=32, Held=64, Turning=128,
  Chop=256, Tug=512, Rip=1024, Holding=2048, Placing=4096, LegHand=8192, LegCut=16384,
  Twist=32768, Drawing=65536, Roam=131072, Wild=262144, Fold=524288, Flay=1048576,
  Boning=2097152, Rounding=4194304, Dropping=8388608, Busy=16777216, Cutting=33554432
}
[Flags] internal enum StationFact {
  PitVisible=1, Opening=2, Covered=4, Hot=8, FoodVisible=16, Dragging=32, Digging=64,
  Selected=128, Loaded=256, RackHot=512, Kindling=1024, YardVisible=2048, Faced=4096,
  PoleFaced=8192, Occupied=16384, Auto=32768, Fast=65536
}
[Flags] internal enum StationAction {
  Oven=1, Yard=2, Fast=4, CheckView=8, RoastView=16, RackMenu=32,
  Create=64, Visit=128, YardMenu=256, Spin=512, StopSpin=1024, Normal=2048, CoveredPit=4096
}
[Flags] internal enum PlateFact { None=0, Raw=1, Pole=2, FitsPole=4, FitsNet=8 }
[Flags] internal enum PlateAction { Count=1, Offer=2, Rock=4, Pole=8, Net=16, Blocked=32 }
[Flags] internal enum PressFact {
  Direct=1, Served=2, Yard=4, Oven=8, OvenHit=16, Leaf=32, Ring=64, Pole=128,
  PoleVisible=256, OnRock=512, FreeYard=1024, YardHit=2048, Food=4096, PitHit=8192
}
[Flags] internal enum PressAction {
  Block=1, Pick=2, Yard=4, Oven=8, Plate=16, Ring=32, Shaft=64, RockDrag=128,
  Ignore=256, Leaf=512, Look=1024, Turn=2048, Beside=4096, Carry=8192, Arrive=16384
}
[Flags] internal enum CancelFact { Shin=1, Holding=2, Moving=4, Grain=8, Empty=16 }
[Flags] internal enum CancelAction { Shin=1, Carry=2, Grain=4 }
[Flags] internal enum GripFact {
  Flow=1, Tap=2, Nailed=4, FromDeer=8, CrowdedNet=16, Moving=64,
  Valid=128, Held=256, Fresh=512, CanPreview=1024, Turning=2048
}
[Flags] internal enum GripAction {
  Ignore=1, Deer=2, Fire=4, Select=8, Flip=16, Carry=32, Unpin=64,
  Fresh=128, Work=256, Center=512, Preview=1024, AutoDrop=2048
}
[Flags] internal enum DropFact {
  Flow=1, Lifted=2, Dish=4, Grate=8, Fire=16, Wide=32, NearBars=64, Rock=128,
  Shaft=256, Flat=512, Wild=1024, HasPole=2048, Goal=4096,
  OnBoard=8192, Carrying=16384, Inside=32768, OverDish=65536, OnNet=131072,
  Rotating=262144, Release=524288, Prepared=1048576, Oversize=2097152, FromNet=4194304, FullPlate=8388608
}
[Flags] internal enum DropAction {
  Cancel=1, Dish=2, Pole=4, Grate=8, TooWide=16, Rock=32, Settle=64, ReleaseHere=128,
  Quarter=256, Watch=512, Commit=1024, Plain=2048
}
[Flags] internal enum StepFact {
  Flow=1, Rack=2, Hide=4, Cutting=8, Nailed=16, Tracing=32, Solving=64, Plan=128,
  Peeling=256, Held=512, Dropping=1024, Dropped=2048, Serving=4096, Quick=8192,
  Rotating=16384, Turned=32768, OnPlate=65536, OnFire=131072
}
[Flags] internal enum StepAction {
  LowerSaw=1, Slip=2, Work=4, PrepareLeg=8, Release=16, Plate=32, DishView=64,
  Fire=128, DishMessage=256, InspectPole=512
}
[Flags] internal enum StrokeFact {
  Up=1, Done=2, Still=4, Tap=8, Handle=16, Meat=32, Rolling=64, Flow=128, Hide=256,
  Peeling=512, Pulling=1024, Ripping=2048, Ripped=4096, Head=8192, Moving=16384,
  Looking=65536, Roam=131072, Plan=262144, PreviousStill=524288,
  Air=1048576, Flank=2097152, Loose=8388608
}
[Flags] internal enum StrokeAction {
  Cancel=1, Pan=2, Roll=4, Spin=8, Select=16, Start=32, Finish=64, Flick=128,
  Wait=256, Aim=512, Reset=1024, Orbit=2048, Fold=4096, Stow=8192, Undo=16384
}
[Flags] internal enum RescueFact {
  Holding=1, Cutting=2, Solving=4, Placed=8, Nailed=16, Served=32, Pole=64,
  Trimming=128, Chosen=256, Solid=512, Asleep=1024, Net=2048, Dish=4096
}

[Flags] internal enum AimFact { Deer=1, Side=2, Hide=4, Portion=8, Raised=16, Beside=32, Shin=64, Hit=128, Detached=256,
    Start=512, Flow=1024, Tool=2048, Miss=4096, Near=8192 }
internal enum AimAction { Ignore, Trace, Edge, Pull, Consume, Tip, Carry, Look, Extend, Air }
internal static class WebPlay
{
    [DllImport("__Internal", EntryPoint = "web_hunt_aim")]
    internal static extern AimAction Aim(AimFact facts);
    [DllImport("__Internal", EntryPoint = "web_hunt_edge")]
    internal static extern int Edge(int open, int bare, int finger, int handle, float distance);
    [DllImport("__Internal", EntryPoint = "web_play_shaft")]
    internal static extern StrokeAction Shaft(StrokeFact f, float dx, float dy);
    [DllImport("__Internal", EntryPoint = "web_play_pull")]
    internal static extern StrokeAction Pull(StrokeFact f, float distance, int age);
    [DllImport("__Internal", EntryPoint = "web_play_peel")]
    internal static extern StrokeAction Peel(StrokeFact f, int age);
    [DllImport("__Internal", EntryPoint = "web_play_fold")]
    internal static extern StrokeAction Fold(StrokeFact f, int age);
    [DllImport("__Internal", EntryPoint = "web_play_drag")]
    internal static extern StrokeAction Drag(StrokeFact f, float distance);
    [DllImport("__Internal", EntryPoint = "web_play_canRecover")]
    internal static extern int CanRecover(SceneFact f, RescueFact hand);
    [DllImport("__Internal", EntryPoint = "web_play_recover")]
    internal static extern int Recover(RescueFact f, double grams, float x, float z, float aboveBoard, float aboveGround);
    [DllImport("__Internal", EntryPoint = "web_play_observe")]
    internal static extern int Observe(int view);
    [DllImport("__Internal", EntryPoint = "web_play_navigate")]
    internal static extern ViewEffect Navigate(int request, ViewInput f);
    [DllImport("__Internal", EntryPoint = "web_play_closer")]
    internal static extern int Closer(TapHit hit);
    [DllImport("__Internal", EntryPoint = "web_play_back")]
    internal static extern int Back(int nailed);
    [DllImport("__Internal", EntryPoint = "web_play_astray")]
    internal static extern int Astray(SceneFact f, float distance, float angle, float zoom);
    [DllImport("__Internal", EntryPoint = "web_play_plate")]
    internal static extern PlateAction Plate(SceneFact f, PlateFact food = 0);
    [DllImport("__Internal", EntryPoint = "web_play_oven")]
    internal static extern int Oven(SceneFact f, StationFact s);
    [DllImport("__Internal", EntryPoint = "web_play_station")]
    internal static extern StationAction Station(SceneFact f, StationFact s, float heat);
    [DllImport("__Internal", EntryPoint = "web_play_press")]
    internal static extern PressAction Press(SceneFact f, PressFact hit = 0);
    [DllImport("__Internal", EntryPoint = "web_play_grip")]
    internal static extern GripAction Grip(GripFact f, float offset = 0);
    [DllImport("__Internal", EntryPoint = "web_play_cancel")]
    internal static extern CancelAction Cancel(CancelFact f);
    [DllImport("__Internal", EntryPoint = "web_play_drop")]
    internal static extern DropAction Drop(DropFact f, float distance = 0);
    [DllImport("__Internal", EntryPoint = "web_play_step")]
    internal static extern StepAction Step(StepFact f);
    [DllImport("__Internal", EntryPoint = "web_play_settle")]
    internal static extern StepAction Settle(StepFact f, int frames, int duration, float distance);
    [DllImport("__Internal", EntryPoint = "web_play_landed")]
    internal static extern StepAction Landed(StepFact f);
}
