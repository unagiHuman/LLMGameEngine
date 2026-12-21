using Engine.Rendering.Vulkan;
using Engine.Three.Addons;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Live;

public abstract partial class ThreePostModule<TScene> where TScene : THREE.IScene
{
    private const string Reflectors = """
        bool chosen() {
            vec3 packed = textureLod(normals,vUv,0.0).rgb-0.5;
            return dot(packed,packed)>0.14;
        }
        vec4 rgba8(vec4 c) {
            return floor(clamp(c,0.0,1.0)*255.0+0.5)/255.0;
        }

        """;

    private static RenderColor CookSsr(EffectStages stages, RenderColor input, SSRPass ssr)
    {
        var state = stages.State;
        var colors = stages.Colors;
        var depth = ColorSampleBinding.Depth(colors.SceneDepth);
        var normal = ColorSampleBinding.RenderViewInput(RenderViewPlane.Color, TextureFilter.Nearest);
        var previous = colors.History(state.History);
        colors.HistoryResetScope(previous, RenderHistoryResetScope.PreserveAppearance);
        var history = ColorSampleBinding.History(previous, TextureFilter.Nearest);
        var beauty = Read(colors.SceneColor);
        // Four consecutive pixels per iteration cover a 16384-pixel axis within the existing GLSL guards.
        const string step = """
            vec2 uvHit = (start+k*stridePx)/size;
            if (min(uvHit.x,uvHit.y)<0.0 || max(uvHit.x,uvHit.y)>1.0) {
                done = true;
                break;
            }
            float target = distanceAt(uvHit);
            if (target<clipInfo.y && 1.0/d+k*gradient<=1.0/target) {
                vec3 offset = pointAt(uvHit,target)-p;
                float spread = max(ray.z,6.0*target/(lens.x*size.x));
                if ((flags.z>0.0 || length(cross(offset,direction))<=spread) &&
                    dot(direction,orientation(uvHit))<0.0) {
                    float height = dot(offset,n);
                    if (height<=ray.y) {
                        float alpha = ray.x;
                        float factor = 1.0-height/ray.y;
                        if (flags.x>0.0) alpha *= factor*factor;
                        if (flags.y>0.0) alpha *= 0.5+0.5*dot(incoming,direction);
                        vec3 light = flags.w>0.0 ? textureLod(prior,uvHit,0.0).rgb : textureLod(beautyMap,uvHit,0.0).rgb;
                        result = rgba8(vec4(light,alpha));
                    }
                    done = true;
                    break;
                }
            }
            """;
        var raw = stages.Add(state.Trace, input, Geometry + Reflectors + $$"""
            void mainImage(out vec4 result, in vec2 pixel) {
                result = vec4(0.0);
                vec2 size = clipInfo.zw;
                vec2 start = floor(vUv*size)+0.5;
                vec2 q = start/size;
                if (ray.w>0.0 && ray.y>0.0 && chosen() && textureLod(depthMap,q,0.0).r<1.0) {
                    float d = distanceAt(q);
                    vec3 p = pointAt(q,d);
                    vec3 n = orientation(q);
                    vec3 incoming = normalize(p);
                    vec3 direction = reflect(incoming,n);
                    float reach = ray.y/max(1e-8,-dot(n,incoming));
                    if (direction.z*reach>d-clipInfo.x) reach = (d-clipInfo.x)/direction.z;
                    vec3 endPoint = p+reach*direction;
                    vec2 ndc = endPoint.xy*lens.xy/(-endPoint.z)-lens.zw;
                    vec2 path = (ndc*vec2(0.5,-0.5)+0.5)*size-start;
                    float lengthPx = max(abs(path.x),abs(path.y));
                    vec2 stridePx = path/max(lengthPx,1e-8);
                    float gradient = (-1.0/endPoint.z-1.0/d)/max(lengthPx,1e-8);
                    // Walk one dominant-axis pixel at a time, interpolating reciprocal view depth.
                    bool done = false;
                    for(float block=0.0; block<lengthPx; block+=8192.0) {
                        for(float first=block; first<min(block+8192.0,lengthPx); first+=4.0) {
                            { float k=first;
                              {{step}}
                            }
                            if (first+1.0>=lengthPx) break;
                            { float k=first+1.0;
                              {{step}}
                            }
                            if (first+2.0>=lengthPx) break;
                            { float k=first+2.0;
                              {{step}}
                            }
                            if (first+3.0>=lengthPx) break;
                            { float k=first+3.0;
                              {{step}}
                            }
                        }
                        if (done) break;
                    }
                }
            }
            """, ("depthMap", depth), ("normals", normal),
            ("beautyMap", beauty), ("prior", history));

        RenderColor Blur(string id, RenderColor source) => stages.Add(id, source, """
            vec4 tap(vec2 delta) {
                vec4 c = textureLod(imageMap,vUv+delta/kernel.xy,0.0);
                return vec4(c.rgb*c.a,c.a);
            }
            void mainImage(out vec4 result, in vec2 pixel) {
                result = vec4(0.0);
                if (kernel.z>0.0) {
                    vec4 sum = tap(vec2(0.0))+tap(vec2(1.0,0.0))+tap(vec2(-1.0,0.0))+
                               tap(vec2(0.0,1.0))+tap(vec2(0.0,-1.0));
                    result = floor(vec4(sum.rgb/max(sum.a,1e-8),sum.a*0.2)*255.0+0.5)/255.0;
                }
            }
            """, ("imageMap", Read(source)));
        var smooth = Blur(state.Blur, Blur(state.Filter, raw));
        const string composite = """
            vec4 over(vec4 base, vec4 layer) {
                return mix(base,vec4(layer.rgb,1.0),layer.a);
            }

            """;
        var next = stages.Add(state.History, input, composite + """
            void mainImage(out vec4 result, in vec2 pixel) {
                if (modeInfo.x==-3.0) {
                    if (modeInfo.z==0.0 && modeInfo.y>0.0) result = textureLod(filtered,vUv,0.0);
                    else result = textureLod(reflection,vUv,0.0);
                    return;
                }
                vec4 base = floor(clamp(textureLod(beautyMap,vUv,0.0),0.0,1.0)*255.0+0.5)/255.0;
                if (modeInfo.x==-2.0) {
                    result = base;
                    if (modeInfo.z==1.0 && modeInfo.y>0.0) result = textureLod(filtered,vUv,0.0);
                    return;
                }
                vec4 layer = vec4(0.0);
                if (modeInfo.w>=0.0) {
                    if (modeInfo.y>0.0 && modeInfo.x==0.0) layer = textureLod(filtered,vUv,0.0);
                    else layer = textureLod(reflection,vUv,0.0);
                }
                // SSR-only with blur stores sharp over soft, even when both are empty.
                if (modeInfo.y>0.0 && modeInfo.x==1.0) {
                    base = vec4(0.0);
                    if (modeInfo.w>=0.0) base = textureLod(filtered,vUv,0.0);
                }
                result = floor(over(base,layer)*255.0+0.5)/255.0;
            }
            """, ("beautyMap", beauty), ("reflection", Read(raw)), ("filtered", Read(smooth)));
        colors.StoreHistory(previous, next);
        return stages.Add(state.Id, input, Surface + Reflectors + composite + """
            void mainImage(out vec4 result, in vec2 pixel) {
                if (modeInfo.x==-2.0) { result = textureLod(beautyMap,vUv,0.0); return; }
                if (modeInfo.x<0.0) { result = textureLod(incomingMap,vUv,0.0); return; }
                if (modeInfo.x==4.0) { result = vec4(vec3(depthPreview(vUv)),1.0); return; }
                if (modeInfo.x==5.0) {
                    result = textureLod(depthMap,vUv,0.0).r<1.0 ? vec4(orientation(vUv)*0.5+0.5,1.0) : normalClear;
                    return;
                }
                if (modeInfo.x==7.0) {
                    result = vec4(0.0,0.0,0.0,1.0);
                    if (modeInfo.w>0.0 && chosen()) result.rgb = vec3(1.0);
                    return;
                }
                if (modeInfo.x==0.0 && modeInfo.z>0.0) { result = textureLod(bounceMap,vUv,0.0); return; }
                vec4 layer = vec4(0.0);
                if (modeInfo.w>=0.0 && (modeInfo.x==0.0 || modeInfo.x==1.0)) {
                    if (modeInfo.y>0.0) layer = textureLod(filtered,vUv,0.0);
                    else layer = textureLod(reflection,vUv,0.0);
                }
                if (modeInfo.x==1.0) { result = layer; return; }
                result = over(textureLod(beautyMap,vUv,0.0),layer);
            }
            """, ("depthMap", depth), ("normals", normal),
            ("incomingMap", stages.Incoming), ("beautyMap", beauty), ("reflection", Read(raw)),
            ("filtered", Read(smooth)), ("bounceMap", Read(next)));
    }
}
