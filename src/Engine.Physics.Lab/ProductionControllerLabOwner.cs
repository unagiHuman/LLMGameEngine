using System.Buffers.Binary;
using System.Security.Cryptography;
using Engine.Development;
using Engine.Physics.Session;
using Samples.PhysicsController;

namespace Engine.Physics.Lab;

/// <summary>Complete Game authority and Lab scheduling for fixed mirrors or explicitly editable ECS lifetimes.</summary>
internal sealed class ProductionControllerLabOwner
{
    internal const int MaximumSaveBytes=16*1024*1024;
    internal PhysicsControllerGame Game {get;private set;}
    internal int SelectedControllerIndex {get;private set;}
    internal CoupledControllerActorState SelectedController=>Game.Observe().CoupledControllers[SelectedControllerIndex];
    internal string SaveMagic=>Game.ControllerProfile switch
    {PhysicsControllerProfile.Material27=>"PHYLAB27",PhysicsControllerProfile.Coupled26=>"PHYLAB26",PhysicsControllerProfile.Route25=>"PHYLAB25",PhysicsControllerProfile.Integrated24=>"PHYLAB24",PhysicsControllerProfile.Locomotion23=>"PHYLAB23",_=>Game.SceneEditing?"PHYLAB22":"PHYLAB21"};
    private uint SaveVersion=>Game.ControllerProfile switch
    {PhysicsControllerProfile.Material27=>27u,PhysicsControllerProfile.Coupled26=>26u,PhysicsControllerProfile.Route25=>25u,PhysicsControllerProfile.Integrated24=>24u,PhysicsControllerProfile.Locomotion23=>23u,_=>Game.SceneEditing?22u:21u};
    internal ProductionControllerLabOwner(PhysicsControllerProfile profile=PhysicsControllerProfile.Dynamic16,bool stabilized=false,ControllerReplayHistory history=ControllerReplayHistory.Recent1Second,bool editableScene=false)
        :this(new PhysicsControllerGame(profile,stabilized,history,editableScene)){}
    private ProductionControllerLabOwner(PhysicsControllerGame game,int selectedControllerIndex=0)
    {Game=game;SelectedControllerIndex=selectedControllerIndex;if(selectedControllerIndex<0||(game.SupportsCoupledControllers?selectedControllerIndex>=game.Observe().CoupledControllers.Length:selectedControllerIndex!=0))throw new InvalidDataException("LAB_PRODUCTION_CONTROLLER_SELECTION");}
    internal RigidDynamicsWorld World=>Game.Observe().Physics;
    internal byte[] StateBytes=>Game.NumericBytes;
    internal ProductionControllerLabOwner Fork()=>new((PhysicsControllerGame)Game.Fork(),SelectedControllerIndex);
    internal void Execute(string action)=>Game.Execute(new DevelopmentCommand(action,[]),static(s,d)=>checked(s+d));
    internal void Execute(DevelopmentCommand command)=>Game.Execute(command,static(s,d)=>checked(s+d));
    internal void Step()=>Execute("step");
    internal void Reset()=>Execute("reset");
    internal void Walk(bool reverse)
    {if(Game.SupportsCoupledControllers){var selected=SelectedController;Execute(Game.ControllerInputCommand(selected.Entity,selected.Handle,new(new(reverse?-ControllerScene.S/256:ControllerScene.S/256,0,0))));}else Execute(reverse?"left":"right");}
    internal void Jump()
    {if(Game.SupportsCoupledControllers){var selected=SelectedController;Execute(Game.ControllerInputCommand(selected.Entity,selected.Handle,new(default,true)));}else Execute(PhysicsControllerGame.InputCommand(new(default,true)));}
    internal void SelectNextController()
    {if(!Game.SupportsCoupledControllers)throw new InvalidDataException("LAB_COUPLED_PROFILE");SelectedControllerIndex=(SelectedControllerIndex+1)%Game.Observe().CoupledControllers.Length;}
    internal void Clear(){Execute(Game.ControllerProfile==PhysicsControllerProfile.Yaw17?"clear-target":"clear-input");if(Game.SceneEditing)Execute("clear-commands");if(Game.Capabilities.TranslationPlatforms)Execute("clear-target");if(Game.SupportsCoupledControllers)Execute("clear-impulses");}
    internal void Yaw(bool reverse)=>Execute(reverse?"yaw-left":"yaw-right");
    internal void Replay()=>Game=PhysicsControllerGame.FromSave(Game.Save());
    internal byte[] Save(bool paused)
    {
        var game=Game.Save();using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
        writer.Write(System.Text.Encoding.ASCII.GetBytes(SaveMagic));writer.Write(SaveVersion);writer.Write(paused);if(Game.SupportsCoupledControllers)writer.Write(SelectedControllerIndex);writer.Write(game.Length);writer.Write(game);writer.Flush();
        var payload=stream.ToArray();if(payload.Length+32>MaximumSaveBytes)throw new InvalidDataException("LAB_PRODUCTION_CONTROLLER_SIZE");
        return[..payload,..SHA256.HashData(payload)];
    }
    internal static (ProductionControllerLabOwner Owner,bool Paused) Load(ReadOnlySpan<byte> bytes)
    {
        if(bytes.Length is <49 or >MaximumSaveBytes||!(bytes[..8].SequenceEqual("PHYLAB21"u8)&&BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..])==21||bytes[..8].SequenceEqual("PHYLAB22"u8)&&BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..])==22||bytes[..8].SequenceEqual("PHYLAB23"u8)&&BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..])==23||bytes[..8].SequenceEqual("PHYLAB24"u8)&&BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..])==24||bytes[..8].SequenceEqual("PHYLAB25"u8)&&BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..])==25||bytes[..8].SequenceEqual("PHYLAB26"u8)&&BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..])==26||bytes[..8].SequenceEqual("PHYLAB27"u8)&&BinaryPrimitives.ReadUInt32LittleEndian(bytes[8..])==27)||bytes[12]>1||!SHA256.HashData(bytes[..^32]).AsSpan().SequenceEqual(bytes[^32..]))throw new InvalidDataException("LAB_PRODUCTION_CONTROLLER_SAVE");
        bool coupled=bytes[..8].SequenceEqual("PHYLAB26"u8)||bytes[..8].SequenceEqual("PHYLAB27"u8);int header=coupled?21:17;
        if(bytes.Length<header+32||BinaryPrimitives.ReadInt32LittleEndian(bytes[(header-4)..])!=bytes.Length-header-32)throw new InvalidDataException("LAB_PRODUCTION_CONTROLLER_SAVE");
        var owner=new ProductionControllerLabOwner(PhysicsControllerGame.FromSave(bytes[header..^32]),coupled?BinaryPrimitives.ReadInt32LittleEndian(bytes[13..]):0);bool paused=bytes[12]!=0;
        if(!owner.Save(paused).AsSpan().SequenceEqual(bytes))throw new InvalidDataException("LAB_PRODUCTION_CONTROLLER_CANONICAL");return(owner,paused);
    }
}
