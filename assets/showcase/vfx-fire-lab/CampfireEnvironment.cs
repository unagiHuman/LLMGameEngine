using System;
using System.Numerics;
using Engine.Rendering;

namespace Samples.VfxFire;

/// <summary>Ordinary game-side meshes frame the effect with standing fuel, embers and a dark woodland.</summary>
public static class CampfireEnvironment
{
    public static void Add(RenderSceneBuilder scene)
    {
        scene.AddMesh(CampfireFuel.Log()).AddMesh(CampfireFuel.Coal()).AddMesh(CampfireFuel.Stone()).AddMesh(CampfireFuel.Trunk());
        scene.AddMesh(ForwardGeometry.Cube("camp-night-backdrop"))
            .AddInstance("camp-night-backdrop","camp-night-backdrop","camp-night",
                Matrix4x4.CreateScale(20,12,.10f)*Matrix4x4.CreateTranslation(0,4,-8),290,false);
        // Five leaning pieces leave dark air gaps between the bright flame sheets.
        for(int i=0;i<5;i++)
        {
            float angle=.22f+i*MathF.Tau/5,baseRadius=.245f+.018f*MathF.Sin(i*2.4f);
            var bottom=new Vector3(MathF.Cos(angle)*baseRadius,.062f,MathF.Sin(angle)*baseRadius);
            var top=new Vector3(MathF.Cos(angle+.17f)*.035f,.83f+.055f*MathF.Sin(i*2.7f),MathF.Sin(angle+.17f)*.035f);
            var delta=top-bottom;
            var direction=Vector3.Normalize(delta);
            var axis=Vector3.Normalize(Vector3.Cross(Vector3.UnitX,direction));
            var rotate=Matrix4x4.CreateFromAxisAngle(axis,MathF.Acos(Math.Clamp(direction.X,-1,1)));
            float thickness=.050f+.008f*(.5f+.5f*MathF.Sin(i*1.9f));
            scene.AddInstance("camp-standing-log-"+i,"camp-log","camp-wood",
                Matrix4x4.CreateScale(delta.Length()*.5f,thickness,thickness*.83f)*rotate*Matrix4x4.CreateTranslation((bottom+top)*.5f),
                (uint)(100+i),false);
        }
        // A dense, irregular bed reaches under the log feet, with several darker gaps for contrast.
        for(int i=0;i<42;i++)
        {
            float angle=i*2.39996323f,radius=.315f*MathF.Sqrt((i+.5f)/42);
            float size=.023f+.023f*(.5f+.5f*MathF.Sin(i*2.13f));
            scene.AddInstance("camp-coal-"+i,"camp-coal","camp-coals",
                Matrix4x4.CreateScale(size,.013f+.006f*(.5f+.5f*MathF.Sin(i*3.1f)),size*.76f)
                *Matrix4x4.CreateRotationY(angle)*Matrix4x4.CreateTranslation(MathF.Cos(angle)*radius,.022f,MathF.Sin(angle)*radius),
                (uint)(120+i),false);
        }
        for(int i=0;i<14;i++)
        {
            float angle=i*MathF.Tau/14+.070f*MathF.Sin(i*3.6f),radius=.445f+.042f*MathF.Sin(i*2.8f);
            float size=.067f+.056f*(.5f+.5f*MathF.Sin(i*2.3f+.4f));
            float height=.033f+.031f*(.5f+.5f*MathF.Sin(i*3.9f));
            float breadth=.70f+.29f*(.5f+.5f*MathF.Sin(i*4.7f+.8f));
            scene.AddInstance("camp-ring-stone-"+i,"camp-stone","camp-stone",
                Matrix4x4.CreateScale(size,height,size*breadth)*Matrix4x4.CreateRotationZ(.12f*MathF.Sin(i*2.4f))
                *Matrix4x4.CreateRotationY(angle+.7f)*Matrix4x4.CreateTranslation(MathF.Cos(angle)*radius,height*.7f,MathF.Sin(angle)*radius),
                (uint)(180+i),false);
        }
        // A few loose stones stop the ring from reading as a perfectly repeated prop.
        for(int i=0;i<6;i++)
        {
            float angle=.34f+i*2.1f,radius=.57f+.15f*(.5f+.5f*MathF.Sin(i*2.9f));
            scene.AddInstance("camp-loose-stone-"+i,"camp-stone","camp-stone",
                Matrix4x4.CreateScale(.023f+.009f*(i%3),.013f,.020f)*Matrix4x4.CreateRotationY(angle)
                *Matrix4x4.CreateTranslation(MathF.Cos(angle)*radius,.009f,MathF.Sin(angle)*radius),
                (uint)(210+i),false);
        }
        (float X,float Z,float Radius,float Height,float Lean)[] trees=[
            (-1.8f,-1.4f,.20f,4.8f,-.018f),(1.55f,-1.8f,.16f,4.7f,.025f),
            (-.86f,-2.7f,.13f,5.0f,-.022f),(.72f,-3.1f,.15f,5.8f,.017f),
            (-2.6f,-3.5f,.17f,5.4f,.012f),(2.75f,-3.4f,.19f,5.3f,-.019f),
            (-3.5f,-5.2f,.16f,6.0f,.009f),(-1.6f,-5.5f,.11f,5.8f,-.011f),
            (.12f,-5.9f,.10f,5.5f,.014f),(1.85f,-5.3f,.14f,6.1f,-.016f)];
        for(int i=0;i<trees.Length;i++)
        {
            var tree=trees[i];
            scene.AddInstance("camp-forest-trunk-"+i,"camp-tree-trunk","camp-tree",
                Matrix4x4.CreateScale(tree.Radius,tree.Height,tree.Radius)
                *Matrix4x4.CreateRotationZ(tree.Lean)*Matrix4x4.CreateTranslation(tree.X,-.008f,tree.Z),
                (uint)(240+i),false);
        }
    }
}
