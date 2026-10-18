"""Run through Blender MCP in the existing ayu scene. Never overwrites the source ayu.
The game copy uses Blender metres/Z-up; export maps (-X, Z, Y) to game +X/Y-up.
"""
import bpy, bmesh, math, json, struct, hashlib
from pathlib import Path
from mathutils import Vector, Matrix
from mathutils.noise import noise_vector
import numpy as np

ROOT = Path(r'C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/lantern-trail-gpu-view')
OUT = ROOT / 'assets/gameplay/river-models'
DATA = ROOT / 'src/Samples.LanternTrail/Assets/River'
OUT.mkdir(parents=True, exist_ok=True)
DATA.mkdir(parents=True, exist_ok=True)
SOURCE = Path(bpy.data.filepath)
assert SOURCE.name == 'ayu.blend', 'Open the existing ayu; do not recreate it.'
assert bpy.data.collections.get('RIVER | game assets') is None, 'Use an explicitly named new revision.'
collection = bpy.data.collections.new('RIVER | game assets')
bpy.context.scene.collection.children.link(collection)
depsgraph = bpy.context.evaluated_depsgraph_get()

def link(obj):
    for c in list(obj.users_collection): c.objects.unlink(obj)
    collection.objects.link(obj)
    return obj

def pbr(name, color, metallic, roughness):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    p = next(n for n in m.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    p.inputs['Base Color'].default_value = (*color, 1)
    p.inputs['Metallic'].default_value = metallic
    p.inputs['Roughness'].default_value = roughness
    return m

# A separate, evaluated copy: original topology, materials and packed maps stay untouched.
fish_collection = bpy.data.collections['AYU | 鮎 · editable model']
copies = []
for original in fish_collection.objects:
    if original.type not in {'MESH', 'CURVE'}: continue
    copy = original.copy()
    copy.data = original.data.copy()
    collection.objects.link(copy)
    copy.name = 'Game ayu | ' + original.name
    copy.hide_set(False)
    copy.hide_render = False
    if copy.type == 'CURVE':
        copy.data.resolution_u = 3
        copy.data.bevel_resolution = 0
    for mod in list(copy.modifiers):
        if mod.type == 'SUBSURF': copy.modifiers.remove(mod)
    # Bake the copied curves and fin thickness, with smooth split normals.
    bpy.context.view_layer.objects.active = copy
    bpy.ops.object.select_all(action='DESELECT')
    copy.select_set(True)
    bpy.ops.object.convert(target='MESH')
    ratio = .32 if original.name.startswith('Ayu') else .15 if any(s in original.name for s in ('Eye', 'Orbital', 'Nostril')) else .65
    if len(copy.data.polygons) > 90:
        mod = copy.modifiers.new('Game simplification', 'DECIMATE')
        mod.ratio = ratio
        bpy.ops.object.modifier_apply(modifier=mod.name)
    for face in copy.data.polygons: face.use_smooth = True
    copies.append((copy, original.name))

# One 512x512 opaque atlas: original 2:1 skin in the lower half, fin/eye/seam tiles above.
atlas = np.ones((512,512,4), dtype=np.float32)
skin = bpy.data.images['ayu_skin_basecolor']
pixels = np.array(skin.pixels[:], dtype=np.float32).reshape(skin.size[1],skin.size[0],4)
# Image buffers contain linear shader samples. Average in linear space before sRGB export.
atlas[:256] = pixels.reshape(256,4,512,4,4).mean(axis=(1,3))
slots = {}
materials = sorted({m for obj,_ in copies for m in obj.data.materials if m}, key=lambda m:m.name)
for n,mat in enumerate(materials):
    if 'Skin |' in mat.name: continue
    x,y = (n%8)*64,256+(n//8)*64
    assert y+64 <= 512
    p = next(node for node in mat.node_tree.nodes if node.type == 'BSDF_PRINCIPLED')
    color = list(p.inputs['Base Color'].default_value)
    for row in range(64):
        for col in range(64):
            # Restrained ray-like modulation, no transparent shader or baked studio highlights.
            variation = 1 + (.055*math.sin(col*.72+row*.08) if 'Fin' in mat.name else 0)
            atlas[y+row,x+col,:3] = np.clip(np.array(color[:3])*variation,0,1)
    slots[mat.name] = (x,y)
atlas[:,:,3] = 1
ayu_image = bpy.data.images.new('River game ayu atlas',512,512,alpha=False)
ayu_image.pixels.foreach_set(atlas.ravel())
ayu_image.pack()
ayu_mat = pbr('River | ayu baked base / no baked lighting', (1,1,1), .4, .31)
node = ayu_mat.node_tree.nodes.new('ShaderNodeTexImage'); node.image = ayu_image
ayu_mat.node_tree.links.new(node.outputs['Color'], next(n for n in ayu_mat.node_tree.nodes if n.type=='BSDF_PRINCIPLED').inputs['Base Color'])
for obj,original_name in copies:
    if not obj.data.uv_layers: obj.data.uv_layers.new()
    uv = obj.data.uv_layers.active.data
    for face in obj.data.polygons:
        mat = obj.data.materials[face.material_index]
        for loop in face.loop_indices:
            if 'Skin |' in mat.name: uv[loop].uv.y *= .5
            else:
                x,y = slots[mat.name]
                v = obj.data.vertices[obj.data.loops[loop].vertex_index].co
                uv[loop].uv = ((x+8+48*(v.x/.23+.5)%48)/512,(y+8+48*(v.z/.07+.5)%48)/512)
        face.material_index = 0
    obj.data.materials.clear(); obj.data.materials.append(ayu_mat)

def join_objects(items, name):
    bpy.ops.object.select_all(action='DESELECT')
    for obj in items: obj.select_set(True)
    bpy.context.view_layer.objects.active=items[0]
    bpy.ops.object.join()
    result=bpy.context.object; result.name=name
    return result

tail = join_objects([o for o,n in copies if n.startswith('Forked caudal')], 'Ayu | tail')
body = join_objects([o for o,n in copies if not n.startswith('Forked caudal')], 'Ayu | body and fins')
mod=body.modifiers.new('Final portable budget','DECIMATE');mod.ratio=.80
bpy.context.view_layer.objects.active=body
bpy.ops.object.modifier_apply(modifier=mod.name)
# No resculpting: the model remains its authored 22 cm in Blender; game uses a documented 3x scale.
body['source_blend_sha256']=hashlib.sha256(SOURCE.read_bytes()).hexdigest()
tail['tail_pivot_blender_m']=[.084,0,0]

# Four distinct rounded, asymmetric cobbles. Broad worn facets, not displacement spikes.
stone_names=['granite','slate','greenstone','sandstone']
stone_colors=[(.26,.265,.25),(.115,.14,.16),(.13,.175,.14),(.31,.235,.16)]
stones=[]
for k,name in enumerate(stone_names):
    bpy.ops.mesh.primitive_uv_sphere_add(segments=48,ring_count=25,radius=1)
    obj=link(bpy.context.object); obj.name='Stone | '+name
    for v in obj.data.vertices:
        p=v.co.copy()
        n=noise_vector(p*1.7+Vector((k*5.13,3.1,-2.8)))
        # Low-frequency asymmetry retains rounded edges and a stable seat.
        factor=1 + .08*n.x + .045*n.y + .025*math.sin(p.x*4+p.z*2+k)
        p*=factor
        p.x += .055*p.z*p.z-.035*p.y
        p.y += .035*p.x*p.z
        p.z=max(-.78,min(.88,p.z))
        v.co=p
    # One smoothing/subdivision restores curvature at worn flat faces.
    mod=obj.modifiers.new('Worn rounded edges','SUBSURF');mod.levels=1
    bpy.ops.object.modifier_apply(modifier=mod.name)
    # Normalize around collider centre; the visible boulder remains within its conservative proxy.
    minima=Vector(tuple(min(v.co[a] for v in obj.data.vertices) for a in range(3)))
    maxima=Vector(tuple(max(v.co[a] for v in obj.data.vertices) for a in range(3)))
    for v in obj.data.vertices:
        for a in range(3): v.co[a]=2*(v.co[a]-minima[a])/(maxima[a]-minima[a])-1
    radius=max(v.co.length for v in obj.data.vertices)
    aspect=[(1,.87,1),(1,.88,.43),(1,.82,.82),(.90,1,.67)][k]
    for v in obj.data.vertices:
        v.co=Vector(tuple(v.co[a]*aspect[a]/radius for a in range(3)))
    for face in obj.data.polygons: face.use_smooth=True
    # Tile-local UVs, gutters prevent mip bleeding between rocks.
    for l in obj.data.uv_layers.active.data:
        l.uv=(Vector((k%2,k//2))+Vector((.025+.95*l.uv.x,.025+.95*l.uv.y)))*.5
    mod=obj.modifiers.new('Portable cobble budget','DECIMATE');mod.ratio=.22
    bpy.ops.object.modifier_apply(modifier=mod.name)
    stones.append(obj)

# Texture generated in Blender from 3D mineral fields, using the same spherical chart as the mesh.
rock_atlas=np.ones((512,512,4),dtype=np.float32)
for k in range(4):
    for y in range(256):
        for x in range(256):
            u=(x+.5-6.4)/243.2;v=(y+.5-6.4)/243.2
            p=Vector((math.cos(u*math.tau)*math.sin(v*math.pi),math.sin(u*math.tau)*math.sin(v*math.pi),-math.cos(v*math.pi)))
            n=noise_vector(p*3.7+Vector((k*13.1,1,4)))
            grain=noise_vector(p*105+Vector((1,k*3,7))).x
            mineral=noise_vector(p*27+Vector((k*7,1,8))).y
            band=math.sin((p.x*.3+p.y*.7+p.z)*17+n.y*2)
            quartz=math.exp(-((p.x*.53+p.y*.82+p.z*.28+.15*n.z-.2)/.026)**2) if k in (0,2) else 0
            strength=.94+.16*n.x+.10*mineral+.055*grain+(.10*band if k==1 else .025*band)
            color=np.array(stone_colors[k])*strength
            color=color*(1-.35*quartz)+np.array((.48,.46,.40))*.35*quartz
            rock_atlas[(k//2)*256+y,(k%2)*256+x,:3]=np.clip(color,0,1)
rock_image=bpy.data.images.new('River stone mineral atlas',512,512,alpha=False)
rock_image.pixels.foreach_set(rock_atlas.ravel());rock_image.pack()
rock_mat=pbr('River | river-worn mineral stone', (1,1,1),0,.44)
tex=rock_mat.node_tree.nodes.new('ShaderNodeTexImage');tex.image=rock_image
principled=next(n for n in rock_mat.node_tree.nodes if n.type=='BSDF_PRINCIPLED')
rock_mat.node_tree.links.new(tex.outputs['Color'],principled.inputs['Base Color'])
for obj in stones: obj.data.materials.append(rock_mat)

def export_texture(image, name):
    rgba=np.array(image.pixels[:],dtype=np.float32).reshape(image.size[1],image.size[0],4)
    linear=rgba[:,:,:3]
    srgb=np.where(linear<=.0031308,linear*12.92,1.055*np.power(np.maximum(0,linear),1/2.4)-.055)
    result=np.empty_like(rgba,dtype=np.uint8);result[:,:,:3]=np.rint(np.clip(srgb,0,1)*255).astype(np.uint8);result[:,:,3]=255
    (DATA/(name+'.rgba')).write_bytes(result.tobytes())
    image.filepath_raw=str(OUT/(name+'.png'));image.file_format='PNG';image.save()
export_texture(ayu_image,'ayu');export_texture(rock_image,'stones')

def export_mesh(obj,name,scale=1,pivot=None):
    mesh=obj.data;mesh.update();mesh.calc_loop_triangles()
    uv=mesh.uv_layers.active.data
    vertices=[];indices=[];lookup={}
    transform=Matrix(((-1,0,0),(0,0,1),(0,1,0)))
    pivot=Vector(pivot or (0,0,0))
    for triangle in mesh.loop_triangles:
        points=[mesh.vertices[i].co for i in triangle.vertices]
        face_normal=(points[1]-points[0]).cross(points[2]-points[0])
        if face_normal.length_squared<1e-18: continue
        for li in triangle.loops:
            loop=mesh.loops[li];p=transform@(obj.matrix_world@mesh.vertices[loop.vertex_index].co-pivot)*scale
            source_normal=mesh.corner_normals[li].vector
            if source_normal.length_squared<1e-12:source_normal=face_normal.normalized()
            normal=(transform@obj.matrix_world.to_3x3().inverted().transposed()@source_normal).normalized()
            key=tuple(round(float(a),7) for a in (*p,*normal,*uv[li].uv))
            if key not in lookup:lookup[key]=len(vertices);vertices.append(key)
            indices.append(lookup[key])
    assert len(vertices)<=16384 and len(indices)<=49152,(name,len(vertices),len(indices))
    payload=b'FMV1'+struct.pack('<ii',len(vertices),len(indices))+b''.join(struct.pack('<8f',*v) for v in vertices)+struct.pack('<'+'I'*len(indices),*indices)
    assert len(payload)<=1024*1024
    (DATA/(name+'.mesh')).write_bytes(payload)
    return dict(name=name,vertices=len(vertices),triangles=len(indices)//3,bytes=len(payload),sha256=hashlib.sha256(payload).hexdigest(),bounds=[list(map(min,zip(*(v[:3] for v in vertices)))),list(map(max,zip(*(v[:3] for v in vertices))))])

meshes=[export_mesh(body,'ayu-body',3),export_mesh(tail,'ayu-tail',3,(.084,0,0))]
meshes += [export_mesh(o,'stone-'+n) for o,n in zip(stones,stone_names)]
# Keep the original portrait scene intact; inspect the authored copies in another scene.
bpy.context.scene.collection.children.unlink(collection)
review=bpy.data.scenes.new('River assets | review')
review.collection.children.link(collection)
bpy.context.window.scene=review
for obj in collection.objects:obj.hide_set(False);obj.hide_render=False
# Display layout only; canonical game meshes were exported before these presentation transforms.
for i,obj in enumerate(stones):
    obj.location=((i-1.5)*.9,0,0);obj.scale=(.35,.35,.35)
body.location=(0,-.75,.15);tail.location=(0,-.75,.15)
bpy.data.libraries.write(str(OUT/'river-assets.blend'),{collection},fake_user=True,compress=True)
manifest=dict(schema=1,sourceAyu=str(SOURCE),sourceAyuSha256=hashlib.sha256(SOURCE.read_bytes()).hexdigest(),coordinates='FMV1: +X head, +Y up; metres; tail pivot (-.252,0,0)',ayuGameScale=3,ayuModelLengthMetres=.21987436,meshes=meshes,textures=[dict(name=n,width=512,height=512,encoding='RGBA8 sRGB; row0=UV.y0; opaque',sha256=hashlib.sha256((DATA/(n+'.rgba')).read_bytes()).hexdigest()) for n in ('ayu','stones')],limitations=['Static source; separate tail animated by game. No skeletal rig.','Opaque fin fallback in the current common Windows/Web material profile.','Large rock uses a conservative ellipsoid physics proxy.'])
(OUT/'manifest.json').write_text(json.dumps(manifest,ensure_ascii=False,indent=2),encoding='utf-8')
print(json.dumps(manifest,ensure_ascii=False))
