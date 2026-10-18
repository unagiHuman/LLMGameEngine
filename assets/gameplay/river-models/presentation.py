"""After author.py, run via Blender MCP. Saves a separate editable scene and portable GLBs."""
import bpy, io_scene_gltf2
from pathlib import Path
from mathutils import Vector

out=Path(__file__).resolve().parent
body=bpy.data.objects['Ayu | body and fins'];tail=bpy.data.objects['Ayu | tail']
stones=[bpy.data.objects['Stone | '+n] for n in ('granite','slate','greenstone','sandstone')]
backup=[(o,o.matrix_world.copy()) for o in [body,tail]+stones]
fmt=next(i[0] for i in io_scene_gltf2.get_format_items(None,bpy.context) if i[0]=='GLB')
try:
    for obj in (body,tail):obj.location=(0,0,0);obj.scale=(.0295,.0295,.0295)
    for obj in stones:obj.location=(0,0,0);obj.scale=(1,1,1)
    bpy.context.view_layer.update()
    for objects,name in [([body,tail],'ayu-game.glb'),(stones,'river-stones.glb')]:
        bpy.ops.object.select_all(action='DESELECT')
        for obj in objects:obj.select_set(True)
        bpy.ops.export_scene.gltf(filepath=str(out/name),export_format=fmt,use_selection=True,export_yup=True,export_apply=True,export_animations=False)
finally:
    for obj,matrix in backup:obj.matrix_world=matrix
for obj in (body,tail):obj.scale=(.0885,.0885,.0885)
scene=bpy.context.scene
world=bpy.data.worlds.new('River asset soft studio');world.use_nodes=True
background=next(n for n in world.node_tree.nodes if n.type=='BACKGROUND')
background.inputs[0].default_value=(.16,.18,.21,1);background.inputs[1].default_value=.35;scene.world=world
for name,location,power,size in [('River key',(-2,-3,4),450,4),('River fill',(2,1,2),200,3)]:
    data=bpy.data.lights.new(name,'AREA');data.energy=power;data.size=size
    obj=bpy.data.objects.new(name,data);scene.collection.objects.link(obj);obj.location=location
    obj.rotation_euler=(-obj.location).to_track_quat('-Z','Y').to_euler()
data=bpy.data.cameras.new('River asset catalog');obj=bpy.data.objects.new('River asset catalog',data);scene.collection.objects.link(obj)
obj.location=(0,-3.4,3.5);obj.rotation_euler=(Vector((0,-.15,0))-obj.location).to_track_quat('-Z','Y').to_euler();data.type='ORTHO';data.ortho_scale=3.6;scene.camera=obj
try:scene.render.engine='CYCLES'
except TypeError:raise RuntimeError('Cycles is required for the documented review render.')
scene.cycles.samples=32;scene.cycles.device='CPU';scene.render.resolution_x=1600;scene.render.resolution_y=900;scene.render.resolution_percentage=100
scene.render.filepath=str(out/'river-assets-preview.png')
bpy.ops.wm.save_as_mainfile(filepath=str(out/'river-assets.blend'),copy=True,compress=True)
bpy.ops.render.render(write_still=True)
