using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if(args.Length is <2 or >3||args.Length==3&&args[2]!="--self-test")throw new ArgumentException("shaders new-output [--self-test]");
string shaders=Path.GetFullPath(args[0]),output=Path.GetFullPath(args[1]);bool test=args.Length==3;GameFormat.NewDirectory(output);
var nativeBefore=WindowsTextRasterizer.NativeObservation();var cache=new TextAssetCache();var interaction=new UiInteraction();
Texture2DAsset Text(string s,int width=700,int height=150)=>cache.GetOrCook(s,new(FontSize:18,Width:width,Height:height)).Texture;
var doc=new UiDocument();var panel=doc.AddPanel("help",UiRectTransform.Fixed(20,20,660,165),new(.015f,.025f,.04f,.95f));
doc.AddImage("controls",UiRectTransform.Fixed(12,10,630,145),Text("Inventory / Item / Equipment   1～6:slot選択\nG:Chestから1個 / B:Chestへ1個 / L:近くのPotion取得\nJ:装備 / U:外す / V:使用 / M:空slotへ1個移動\nF:攻撃 / H:被弾 / P:停止 / R:Reset / F5保存・F9復元\n右drag・WASD/QE:Camera / F10終了",630,145),panel);
var hud=doc.AddPanel("hud",UiRectTransform.Anchored(Vector2.UnitX,Vector2.UnitX,new(550,300),new(-20,20)),new(.015f,.025f,.04f,.95f));var status=doc.AddImage("status",UiRectTransform.Fixed(12,10,520,280),Text("準備中",520,280),hud);
var keys=new Dictionary<string,string>{{"pickup","l"},{"loot","g"},{"return","b"},{"move","m"},{"equip","j"},{"unequip","u"},{"use","v"},{"attack","f"},{"hurt","h"},{"pause","p"},{"reset","r"},{"save","key-74"},{"load","key-78"},{"app.exit","key-79"}};
for(int i=1;i<=6;i++)keys.Add("slot"+i,i.ToString());var input=new InputActionMap(FreeCameraController.DefaultBindings.Concat(keys.Select(p=>new InputActionBinding(p.Key,InputSource.Keyboard,p.Value))));
using var window=new GameWindow(input,new("G6 Inventory | G loot L pickup J equip V use | RMB camera | F10 close"));
var world=new InventoryLabWorld();var free=new FreeCameraController(new(-7,6,9),new(-1,1,0));var authored=ForwardCamera.Create(new(-7,6,9),new(-1,1,0),new(-4,8,6),Vector3.Zero)with{Ambient=.5f};
string Shader(string name)=>Path.Combine(shaders,name);var paths=new ForwardShaderPaths(Shader("forward.vert.spv"),Shader("forward.frag.spv"),Shader("shadow.vert.spv"),Shader("ui.vert.spv"),Shader("ui.frag.spv"),Shader("forward.frag.spv.reflection.json")){MaterialPackage=MaterialShaderPackage.Load(Shader("material-default/package.json")),OverlayShaders=new(Shader("ui-overlay.vert.spv"),Shader("ui-overlay.frag.spv"))};
var renderer=new ForwardRenderer(paths,null,null,gpuPresentation:true);ForwardWindowPresenter? presenter=null;
var timer=Stopwatch.StartNew();double previous=timer.Elapsed.TotalSeconds;long sizeRevision=window.SizeRevision;int frame=0,selected=0,pauses=0,saves=0,loads=0,failed=0,rejected=0,uses=0,equips=0,moves=0,transfers=0,pickups=0;long healing=0,damage=0,dealt=0;bool restoredExactly=false,savedEquipped=false;
byte[]? saved=null;string lastStatus="",message="GでChestから装備を取得";var cameras=new HashSet<string>();var captures=new List<string>();var trace=new List<string>();var events=new List<string>();var updateMs=new List<double>();var presentMs=new List<double>();
try
{
    presenter=renderer.CreateWindowPresenter(window.Handle);
    while(window.IsOpen)
    {
        frame++;
        if(test)
        {
            FocusTestWindow();if(frame is 3 or 5 or 7 or 59)Tap(0x47);if(frame==9)Tap(0x4C);
            if(frame is 11 or 13 or 26 or 35 or 61){Tap(frame is 11?0x32u:frame is 13 or 61?0x33u:0x34u);Tap(0x4A);}
            if(frame is 15 or 37)Tap(0x46);if(frame is 17 or 41)Tap(0x48);
            if(frame is 19 or 43){Tap(0x31);Tap(0x56);}if(frame is 21 or 23)Tap(0x50);if(frame==24)Tap(0x74);if(frame==28)Tap(0x78);
            if(frame==39){Tap(0x33);Tap(0x55);}if(frame==45)Tap(0x4D);if(frame==47){Tap(0x32);Tap(0x42);}if(frame==49){Tap(0x31);Tap(0x4D);}if(frame==51){Tap(0x36);Tap(0x42);}if(frame is 53 or 55){Tap(0x32);Tap(0x56);}if(frame==57){Tap(0x35);Tap(0x56);}
            if(frame==110)free=new(new(1,3.3f,4),new(-2,1,0));if(frame is >=111 and <118)Key(0x44,true);if(frame==118)Key(0x44,false);if(frame is >=111 and <=118)Drag(6,0);if(frame==120)free=new(new(8,9,12),new(-1,1,0));
        }
        var snapshot=window.PumpEvents();window.TakePointerEvents();if(!window.IsOpen)break;if(snapshot["app.exit"].Pressed){window.Close();break;}
        if(window.Width==0||window.Height==0){Thread.Sleep(10);continue;}if(window.SizeRevision!=sizeRevision){presenter.Resize((uint)window.Width,(uint)window.Height);sizeRevision=window.SizeRevision;}
        for(int i=1;i<=6;i++)if(snapshot["slot"+i].Pressed)selected=i-1;
        if(snapshot["reset"].Pressed)world.Arena=new();if(snapshot["pause"].Pressed){world.Arena.Paused=!world.Arena.Paused;pauses++;}
        if(snapshot["save"].Pressed){saved=world.Arena.Save();savedEquipped=world.Arena.Bag.Equipment.Count==2&&world.Arena.Bag.Slots.Any(s=>s?.Item=="potion");File.WriteAllBytes(Path.Combine(output,"saved-arena.bin"),saved);File.WriteAllBytes(Path.Combine(output,"saved-inventory.bin"),world.Arena.Bag.Save());saves++;}
        bool restored=false;if(snapshot["load"].Pressed&&saved is not null){world.Arena=InventoryArena.Restore(saved);loads++;restored=true;restoredExactly=saved.SequenceEqual(world.Arena.Save());if(!restoredExactly||world.Arena.Events.Count!=0)throw new Exception("INVENTORY_RESTORE_CHANGED");message="装備・所持・HPを復元";}
        if(test&&frame is 95 or 96)
        {
            byte[] accepted=world.Arena.Save(),bad=accepted.ToArray();if(frame==95)bad[^1]^=1;
            else{using var reader=new BinaryReader(new MemoryStream(bad));reader.ReadBytes(9);for(int i=0;i<3;i++){int n=reader.ReadInt32();reader.BaseStream.Position+=n;}int length=reader.ReadInt32();bad[(int)reader.BaseStream.Position+length-1]^=1;SHA256.HashData(bad.AsSpan(0,bad.Length-32)).CopyTo(bad,bad.Length-32);}
            try{world.Arena=InventoryArena.Restore(bad);throw new Exception("BAD_SAVE_ACCEPTED");}catch(Exception e)when(e.Message=="INVENTORY_LAB_SNAPSHOT"||e is GameException g&&g.Code=="INVENTORY_SNAPSHOT"){failed++;}
            if(!accepted.SequenceEqual(world.Arena.Save()))throw new Exception("FAILED_RESTORE_MUTATED_DOMAINS");
        }
        long tickBefore=world.Arena.Physics.Tick;var update=Stopwatch.StartNew();
        if(!restored)
        {
            var accepted=world.Arena.Save();
            try{world.Arena=world.Arena.Step(new(selected,snapshot["pickup"].Pressed,snapshot["loot"].Pressed,snapshot["return"].Pressed,snapshot["move"].Pressed,snapshot["equip"].Pressed,snapshot["unequip"].Pressed,snapshot["use"].Pressed,snapshot["attack"].Pressed,snapshot["hurt"].Pressed));}
            catch(GameException e){if(!accepted.SequenceEqual(world.Arena.Save()))throw new Exception("FAILED_ACTION_CHANGED_ARENA");rejected++;message=e.Code;}
        }
        update.Stop();updateMs.Add(update.Elapsed.TotalMilliseconds);bool advanced=world.Arena.Physics.Tick!=tickBefore;
        if(advanced)
        {
            if(world.Arena.LastAction!="")message=world.Arena.LastAction;healing+=world.Arena.AppliedHealing;damage+=world.Arena.AppliedPlayerDamage;dealt+=world.Arena.AppliedEnemyDamage;
            foreach(var e in world.Arena.Events){events.Add($"{frame}:{world.Arena.Physics.Tick}:{e.Name}:{e.Phase}:{e.ValueRaw}:{e.Target?.Id}");if(e.Name=="inventory.use")uses++;if(e.Name=="inventory.equip")equips++;if(e.Name=="inventory.move")moves++;if(e.Name=="inventory.transfer")transfers++;if(e.Name=="inventory.add"&&e.ValueRaw==5)pickups++;}
        }
        world.Synchronize(advanced);double now=timer.Elapsed.TotalSeconds;free.Update(snapshot,test?.05f:(float)Math.Clamp(now-previous,0,.1));previous=now;var direction=free.Direction;
        var camera=new CameraLens(Far:100).Apply(authored,new(free.Position,direction,Vector3.Normalize(Vector3.UnitY-direction*Vector3.Dot(Vector3.UnitY,direction)),CameraRigMode.Orbit,true,false,1,1,1,false,false),window.Width/(float)window.Height);cameras.Add(free.Position+"/"+direction);
        var bag=world.Arena.Bag;var health=world.Arena.Health;string text=$"HP {world.Arena.Player.Read(health.Value)}/100 / Enemy {world.Arena.Enemy.Read(health.Value)}\n攻撃+{bag.Stats.AttackBonus} / 防御{bag.Stats.ArmorBonus} / Bag {bag.Slots.Count(s=>s is not null)}/6\n";
        for(int i=0;i<6;i++){var stack=bag.Slots[i];text+=(selected==i?"▶ ":"   ")+(i+1)+": "+(stack is null?"空":stack.Item+" ×"+stack.Count)+(bag.Equipment.Any(e=>e.InventorySlot==i)?" [装備]":"")+"\n";}
        text+=$"Chest {string.Join(" / ",world.Arena.Chest.Slots.Where(s=>s is not null).Select(s=>s!.Item+"×"+s.Count))}\n{message} / 保存{saves} 復元{loads} 停止{(world.Arena.Paused?1:0)}";
        if(text!=lastStatus){doc.SetImage(status,Text(text,520,280));lastStatus=text;}
        trace.Add($"{frame}:{world.Arena.Physics.Tick}:{bag.Revision}:{world.Arena.Player.Read(health.Value)}:{world.Arena.Enemy.Read(health.Value)}:{bag.Stats}:{selected}:{message}");
        string? capture=test?frame switch{2=>"initial",10=>"acquired",14=>"equipment",20=>"heal",24=>"saved",28=>"restore",38=>"swap",110=>"near",114=>"travel",120=>"far",170=>"final",_=>null}:null;
        var present=Stopwatch.StartNew();var presented=presenter.Present(world.Frame(camera,frame).ToForwardFrameInput()with{Overlay=doc.Layout(window.Width,window.Height).Draw(interaction)},capture is not null);present.Stop();presentMs.Add(present.Elapsed.TotalMilliseconds);
        if(presented.ImageReadbackBytes!=0||presented.CpuImageTransferBytes!=0)throw new Exception("ORDINARY_IMAGE_TRANSFER");if(capture is not null){Png.Write(Path.Combine(output,capture+".png"),presenter.CaptureDiagnosticRgba(),1920,1080);File.WriteAllBytes(Path.Combine(output,capture+"-arena.bin"),world.Arena.Save());captures.Add(capture);}
        if(test&&frame>=180){FocusTestWindow();Tap(0x79);if(!window.PumpEvents()["app.exit"].Pressed)throw new Exception("F10_EXIT_NOT_BOUND");window.Close();break;}
    }
}
finally{presenter?.Dispose();renderer.Dispose();}
var resources=renderer.Resources();var consumer=presenter!.Resources();var native=WindowsTextRasterizer.NativeObservation();
if(resources.Live!=0||resources.AllocationBytes!=0||consumer.Live!=0||consumer.AllocationBytes!=0||consumer.NtHandlesOpened!=consumer.NtHandlesClosed||native.Live!=nativeBefore.Live)throw new Exception("RESOURCE_RETAINED");
File.WriteAllBytes(Path.Combine(output,"arena.bin"),world.Arena.Save());File.WriteAllBytes(Path.Combine(output,"inventory.bin"),world.Arena.Bag.Save());File.WriteAllBytes(Path.Combine(output,"chest.bin"),world.Arena.Chest.Save());File.WriteAllBytes(Path.Combine(output,"physics.bin"),world.Arena.Physics.Save());File.WriteAllBytes(Path.Combine(output,"logic.bin"),world.Arena.Logic.Save());File.WriteAllBytes(Path.Combine(output,"combat.bin"),world.Arena.Combat.Save());File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));File.WriteAllText(Path.Combine(output,"events.txt"),string.Join('\n',events));
if(test&&(consumer.PresentCount!=180||world.Arena.Player.Read(world.Arena.Health.Value)!=100||world.Arena.Enemy.Read(world.Arena.Health.Value)!=58||world.Arena.Bag.Stats!=new ItemStats(14,6)||uses!=3||equips!=5||moves!=1||transfers!=6||pickups!=1||rejected!=3||healing!=75||damage!=30||dealt!=42||pauses!=2||saves!=1||loads!=1||failed!=2||!restoredExactly||!savedEquipped||captures.Count!=11||cameras.Count<8))throw new Exception($"INVENTORY_SELF_TEST frame={consumer.PresentCount};hp={world.Arena.Player.Read(world.Arena.Health.Value)};enemy={world.Arena.Enemy.Read(world.Arena.Health.Value)};stats={world.Arena.Bag.Stats};uses={uses};equip={equips};moves={moves};transfer={transfers};pickup={pickups};rejected={rejected};heal={healing};damage={damage};dealt={dealt};pauses={pauses};saves={saves};loads={loads};failed={failed};saved={savedEquipped};camera={cameras.Count}");
updateMs.Sort();presentMs.Sort();using(var stream=File.Create(Path.Combine(output,"inventory.json")))using(var w=new Utf8JsonWriter(stream,new(){Indented=true}))
{
    w.WriteStartObject();w.WriteString("status","passed");w.WriteNumber("frames",consumer.PresentCount);w.WriteNumber("uses",uses);w.WriteNumber("equips",equips);w.WriteNumber("moves",moves);w.WriteNumber("transfers",transfers);w.WriteNumber("pickups",pickups);w.WriteNumber("rejected",rejected);w.WriteNumber("healing",healing);w.WriteNumber("receivedDamage",damage);w.WriteNumber("dealtDamage",dealt);w.WriteNumber("hp",world.Arena.Player.Read(world.Arena.Health.Value));w.WriteNumber("enemyHp",world.Arena.Enemy.Read(world.Arena.Health.Value));w.WriteNumber("pauses",pauses);w.WriteNumber("saves",saves);w.WriteNumber("loads",loads);w.WriteNumber("failedCandidates",failed);w.WriteBoolean("savedEquipped",savedEquipped);w.WriteBoolean("restoredExactly",restoredExactly);w.WriteNumber("cameraCount",cameras.Count);
    w.WriteNumber("rendererCreated",resources.Created);w.WriteNumber("rendererDestroyed",resources.Destroyed);w.WriteNumber("presenterCreated",consumer.Created);w.WriteNumber("presenterDestroyed",consumer.Destroyed);w.WriteNumber("handlesOpened",consumer.NtHandlesOpened);w.WriteNumber("handlesClosed",consumer.NtHandlesClosed);w.WriteNumber("fontAcquired",native.Acquired-nativeBefore.Acquired);w.WriteNumber("fontReleased",native.Released-nativeBefore.Released);w.WriteNumber("peakAllocationBytes",resources.PeakAllocationBytes);w.WriteNumber("gameUpdateCpuMedianMs",updateMs[updateMs.Count/2]);w.WriteNumber("cpuPresentMedianMs",presentMs[presentMs.Count/2]);w.WriteNumber("ordinaryImageReadbackBytes",0);w.WriteNumber("cpuImageTransferBytes",0);w.WriteEndObject();
}
Console.WriteLine($"Inventory: {consumer.PresentCount} Present; uses={uses}; equip={equips}; transfer={transfers}; HP={world.Arena.Player.Read(world.Arena.Health.Value)}; renderer {resources.Created}/{resources.Destroyed}.");
void FocusTestWindow()
{
    for(int attempt=0;attempt<3;attempt++)
    {
        window.PumpEvents();window.TakePointerEvents();
        uint own=InventoryNative.CurrentThread(),other=InventoryNative.WindowThread(InventoryNative.Active(),out _);
        bool attached=other!=0&&other!=own&&InventoryNative.Attach(own,other,1)!=0;
        try
        {
            InventoryNative.Show(window.Handle,9);InventoryNative.Raise(window.Handle);InventoryNative.Foreground(window.Handle);
            if(!window.Focused)InventoryNative.Focus(0);InventoryNative.Focus(window.Handle);
        }
        finally{if(attached)InventoryNative.Attach(own,other,0);}
        if(!window.Focused)InventoryNative.Focus(0);InventoryNative.Focus(window.Handle);
        window.PumpEvents();window.TakePointerEvents();
        if(window.Focused&&InventoryNative.Active()==window.Handle)return;
    }
    throw new Exception($"SELF_TEST_WINDOW_FOCUS_REQUIRED focused={window.Focused} active={InventoryNative.Active()} handle={window.Handle}");
}
void Key(uint code,bool down)=>InventoryNative.Send(window.Handle,down?0x100u:0x101u,code,0);void Tap(uint code){Key(code,true);Key(code,false);}
void Mouse(uint message,nuint button,int x,int y)=>InventoryNative.Send(window.Handle,message,button,(nint)((y<<16)|(x&0xffff)));
void Drag(int dx,int dy){Mouse(0x204,2,600,350);Mouse(0x200,2,600+dx,350+dy);Mouse(0x205,0,600+dx,350+dy);}
internal static partial class InventoryNative
{
    [LibraryImport("kernel32.dll",EntryPoint="GetCurrentThreadId")]internal static partial uint CurrentThread();
    [LibraryImport("user32.dll",EntryPoint="GetWindowThreadProcessId")]internal static partial uint WindowThread(nint window,out uint process);
    [LibraryImport("user32.dll",EntryPoint="AttachThreadInput")]internal static partial int Attach(uint own,uint other,int attach);
    [LibraryImport("user32.dll",EntryPoint="ShowWindow")]internal static partial int Show(nint window,int command);
    [LibraryImport("user32.dll",EntryPoint="BringWindowToTop")]internal static partial int Raise(nint window);
    [LibraryImport("user32.dll",EntryPoint="GetForegroundWindow")]internal static partial nint Active();
    [LibraryImport("user32.dll",EntryPoint="SetFocus")]internal static partial nint Focus(nint window);
    [LibraryImport("user32.dll",EntryPoint="SetForegroundWindow")]internal static partial int Foreground(nint window);
    [LibraryImport("user32.dll",EntryPoint="SendMessageW")]internal static partial nint Send(nint window,uint message,nuint key,nint parameter);
}



