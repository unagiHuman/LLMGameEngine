using Engine.Rendering.Vulkan;
using Engine.Three.Addons;
using THREE = Engine.Three.THREE;

namespace Engine.Rendering.Live;

public abstract partial class ThreePostModule<TScene> where TScene : THREE.IScene
{
    private static RenderColor CookGtao(EffectStages stages, RenderColor input, GTAOPass ao)
    {
        var state = stages.State;
        var colors = stages.Colors;
        var depth = ColorSampleBinding.RenderViewInput(RenderViewPlane.Depth, TextureFilter.Nearest);
        var normal = ColorSampleBinding.RenderViewInput(RenderViewPlane.Color, TextureFilter.Nearest);
        var angles = colors.DataTexture(state.Id + "-angles", 5, 5, SliceRotations(), TextureFilter.Nearest, TextureAddress.Repeat);
        var offsets = colors.DataTexture(state.Id + "-offsets", 64, 64, DiskNoise(), TextureFilter.Nearest, TextureAddress.Repeat);
        int directions = ao.Samples < 30 ? 3 : 5;
        int steps = (ao.Samples - 1) / directions + 1;
        var horizon = SampleLoop("stepIndex", steps, directions, $$"""
            float k = float(stepIndex+1);
            float w = mix(1.0,2.0/(k+1.0),aoSampling.x);
            vec2 delta = travel*pow(k/{{steps}}.0,aoShape.y);
            plus = advanceHorizon(origin,eye,q+delta,plus,w);
            minus = advanceHorizon(origin,eye,q-delta,minus,w);
            """);
        var raw = stages.Add(state.Trace, input, Geometry + $$"""
            float advanceHorizon(vec3 origin, vec3 eye, vec2 q, float boundary, float weight) {
                vec3 gap = pointAt(q,distanceAt(q))-origin;
                float candidate = dot(eye,gap)*inversesqrt(max(1e-20,dot(gap,gap)));
                return boundary + (abs(gap.z)<aoShape.z ? max(weight*(candidate-boundary),0.0) : 0.0);
            }
            void mainImage(out vec4 result, in vec2 pixel) {
                vec2 size = clipInfo.zw;
                vec2 q = (floor(vUv*size)+0.5)/size;
                result = vec4(1.0);
                if (aoSampling.z>0.0 && textureLod(depthMap,q,0.0).x<1.0) {
                    float d = distanceAt(q);
                    vec3 origin = pointAt(q,d);
                    vec3 eye = normalize(-origin);
                    vec3 n = orientation(q);
                    vec2 frame = textureLod(rotations,vec2(q.x,1.0-q.y)*size/5.0,0.0).xy;
                    float span = aoShape.x;
                    if (aoSampling.y>0.0) span *= d*(200.0/size.x+lens.z)/lens.x;
                    float integral = 0.0;
                    for(int slice=0; slice<{{directions}}; ++slice) {
                        float turn = 3.141592654*float(slice)/{{directions}}.0;
                        vec2 along = frame*cos(turn)+vec2(-frame.y,frame.x)*sin(turn);
                        vec3 plane = normalize(cross(vec3(along,0.0),eye));
                        vec3 projected = normalize(n-plane*dot(n,plane));
                        float side = dot(projected,cross(plane,eye));
                        float front = dot(projected,eye);
                        float plus = side;
                        float minus = -side;
                        vec2 travel = along*lens.xy*vec2(0.5,-0.5)*(span/d);
                        {{horizon}}
                        vec2 h = clamp(vec2(plus,minus),-1.0,1.0);
                        vec2 arcs = acos(h)-h*sqrt(max(vec2(0.0),1.0-h*h));
                        integral += side*(arcs.y-arcs.x)+front*(2.0-dot(h,h));
                    }
                    float visibility = pow(clamp(integral/{{2*directions}}.0,0.0,1.0),aoShape.w);
                    result = vec4(vec3(visibility),1.0);
                }
            }
            """, ("depthMap", depth), ("normals", normal), ("rotations", ColorSampleBinding.DataTexture(angles)));

        var taps = SampleLoop("tap", ao.pdSamples, 1, $$"""
            float phase = 6.283185307*float(tap)*pdDisk.x/{{ao.pdSamples}}.0;
            float r = mix(1.0,pdPhi.w,pow(float(tap)/{{Math.Max(1, ao.pdSamples-1)}}.0,pdDisk.y));
            vec2 local = vec2(cos(phase),sin(phase))*r/size;
            // r174 uses the same sine in both columns. Flip Y for the host texture.
            vec2 neighbor = q + basis*vec2(local.x+local.y,local.x-local.y);
            vec3 other = pointAt(neighbor,distanceAt(neighbor));
            float value = textureLod(signal,neighbor,0.0).x;
            vec2 error = vec2(abs(center-value),abs(dot(other-p,n)));
            vec2 gate = max(vec2(0.0),1.0-error/max(pdPhi.xy,vec2(1e-12)));
            float weight = gate.x*gate.y*pow(max(0.0,dot(n,orientation(neighbor))),pdPhi.z);
            weighted += vec2(value,1.0)*weight;
            """);
        var filtered = stages.Add(state.Filter, raw, Geometry + $$"""
            void mainImage(out vec4 result, in vec2 pixel) {
                vec2 size = clipInfo.zw;
                vec2 q = (floor(vUv*size)+0.5)/size;
                result = vec4(1.0);
                if (pdDisk.z>0.0 && textureLod(depthMap,q,0.0).x<1.0) {
                    vec3 n = orientation(q);
                    vec3 p = pointAt(q,distanceAt(q));
                    float center = textureLod(signal,q,0.0).x;
                    vec2 weighted = vec2(center,1.0);
                    float a = textureLod(jitter,vec2(q.x,1.0-q.y)*size/64.0,0.0).x*6.283185307;
                    vec2 basis = vec2(sin(a),cos(a));
                    {{taps}}
                    result = vec4(vec3(weighted.x/weighted.y),1.0);
                }
            }
            """, ("depthMap", depth), ("normals", normal), ("signal", ColorSampleBinding.Color(raw)),
            ("jitter", ColorSampleBinding.DataTexture(offsets)));

        return stages.Add(state.Id, input, Surface + """
            void mainImage(out vec4 result, in vec2 pixel) {
                if (aoOutput.x==-2.0) { result = textureLod(diffuse,vUv,0.0); return; }
                if (aoOutput.x==-3.0) {
                    float factor = mix(1.0,textureLod(denoised,vUv,0.0).r,aoOutput.y);
                    result = vec4(vec3(factor),1.0);
                    return;
                }
                vec4 base = textureLod(diffuse,vUv,0.0);
                vec4 clean = textureLod(denoised,vUv,0.0);
                result = base;
                if (aoOutput.x==0.0) result = vec4(base.rgb*mix(1.0,clean.r,aoOutput.y),base.a);
                if (aoOutput.x==2.0) result = vec4(vec3(depthPreview(vUv)),1.0);
                if (aoOutput.x==3.0) {
                    vec3 encoded = textureLod(depthMap,vUv,0.0).x<1.0 ? orientation(vUv)*0.5+0.5 : normalClear.rgb;
                    result = vec4(encoded,1.0);
                }
                if (aoOutput.x==4.0) result = textureLod(unfiltered,vUv,0.0);
                if (aoOutput.x==5.0) result = clean;
            }
            """, ("depthMap", depth), ("normals", normal), ("diffuse", stages.Incoming),
            ("unfiltered", ColorSampleBinding.Color(raw)), ("denoised", Read(filtered)));
    }

    // Batch adjacent samples when the requested disk or slice would exhaust the
    // GLSL loop guards. Keep the taps in order: each horizon depends on the previous one.
    private static string SampleLoop(string index, int count, int slices, string body)
    {
        int iterations = Math.Min(ShaderGlslControl.MaximumIterations, ShaderGlslControl.InvocationIterationLimit / slices - 1);
        int batch = (count - 1) / iterations + 1;
        if (batch == 1) return $"for(int {index}=0; {index}<{count}; ++{index}) {{\n{body}\n}}";
        var code = new System.Text.StringBuilder();
        code.AppendLine($"for(int group=0; group<{count}; group+={batch}) {{");
        for (int i = 0; i < batch; i++)
        {
            code.AppendLine($"if(group+{i}<{count}) {{ int {index}=group+{i};");
            code.AppendLine(body);
            code.AppendLine("}");
        }
        return code.AppendLine("}").ToString();
    }

    private static float[] SliceRotations()
    {
        // Five diagonals of the order-five magic square, quantized like a byte rotation map.
        var data = new float[100];
        for (int group = 0; group < 5; group++)
        for (int step = 0; step < 5; step++)
        {
            int row = (7 + group - step) % 5, col = (9 - 2 * group + step) % 5;
            double angle = Math.Tau * (5 * group + step + 1) / 25;
            var v = System.Numerics.Vector2.Normalize(new(
                (int)((Math.Cos(angle) + 1) * 127.5) - 127.5f,
                (int)((Math.Sin(angle) + 1) * 127.5) - 127.5f));
            int index = (row * 5 + col) * 4;
            data[index] = v.X;
            data[index + 1] = v.Y;
        }
        return data;
    }

    private static float[] DiskNoise()
    {
        // Seed the two-dimensional simplex field once per Cook for repeatable captures.
        var permutation = new byte[256];
        new Random(106).NextBytes(permutation);
        var data = new float[64 * 64 * 4];
        double skew = (Math.Sqrt(3) - 1) / 2, unskew = (3 - Math.Sqrt(3)) / 6;
        for (int x = 0; x < 64; x++)
        for (int y = 0; y < 64; y++)
        {
            int i = (int)(x + (x+y)*skew), j = (int)(y + (x+y)*skew);
            double u = x-i+(i+j)*unskew, v = y-j+(i+j)*unskew;
            double noise = Corner(0,0) + (u > v ? Corner(1,0) : Corner(0,1)) + Corner(1,1);
            data[(x * 64 + y) * 4] = (int)Math.Clamp(127.5 * (1 + 70 * noise), 0, 255) / 255f;

            double Corner(int a, int b)
            {
                double s = u-a+(a+b)*unskew, t = v-b+(a+b)*unskew;
                double weight = Math.Max(0, .5-s*s-t*t);
                int g = permutation[(i+a+permutation[(j+b)&255])&255] % 12;
                double gx = g >= 8 ? 0 : (g & 1) == 0 ? s : -s;
                double gy = g < 4 ? ((g & 2) == 0 ? t : -t) : g < 8 ? 0 : (g & 1) == 0 ? t : -t;
                return weight*weight*weight*weight*(gx+gy);
            }
        }
        return data;
    }
}
