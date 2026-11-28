// LLMGameEngine's versioned GLSL noise library. Original implementation.
// The fixed float moduli keep the intermediate integer products below 2^24.

float llmgeHashLane(vec3 p, vec3 weights, float seed, float period) {
    vec3 cell = mod(floor(p), vec3(period));
    float n = mod(dot(cell, weights) + seed, period);
    n = mod(n*n + seed, period);
    return mod(n*n, period);
}

float llmgeHash(vec3 p, float seed) {
    float a = llmgeHashLane(p, vec3(59.0, 131.0, 193.0), seed, 4093.0);
    float b = llmgeHashLane(p, vec3(107.0, 73.0, 233.0), seed+41.0, 4091.0);
    return fract(a*(1.0/4093.0) + b*(1.0/4091.0));
}

float hash12(vec2 p) { return llmgeHash(vec3(p, 0.0), 17.0); }
float hash13(vec3 p) { return llmgeHash(p, 17.0); }
vec2 hash22(vec2 p) {
    return vec2(hash12(p), llmgeHash(vec3(p, 0.0), 197.0));
}
vec3 hash32(vec2 p) {
    return vec3(hash22(p), llmgeHash(vec3(p, 0.0), 449.0));
}
vec3 hash33(vec3 p) {
    return vec3(hash13(p), llmgeHash(p, 197.0), llmgeHash(p, 449.0));
}

vec2 llmgeFade2(vec2 f) { return f*f*f*(f*(f*6.0-15.0)+10.0); }
vec3 llmgeFade3(vec3 f) { return f*f*f*(f*(f*6.0-15.0)+10.0); }

float valueNoise2(vec2 p) {
    vec2 i = floor(p);
    vec2 u = llmgeFade2(fract(p));
    float a = mix(hash12(i), hash12(i+vec2(1.0,0.0)), u.x);
    float b = mix(hash12(i+vec2(0.0,1.0)), hash12(i+vec2(1.0)), u.x);
    return clamp(mix(a,b,u.y),0.0,1.0);
}
float llmgeValuePlane(vec3 i, vec2 u) {
    float a = mix(hash13(i),hash13(i+vec3(1.0,0.0,0.0)),u.x);
    float b = mix(hash13(i+vec3(0.0,1.0,0.0)),hash13(i+vec3(1.0,1.0,0.0)),u.x);
    return mix(a,b,u.y);
}
float valueNoise3(vec3 p) {
    vec3 i = floor(p);
    vec3 u = llmgeFade3(fract(p));
    return clamp(mix(llmgeValuePlane(i,u.xy),llmgeValuePlane(i+vec3(0.0,0.0,1.0),u.xy),u.z),0.0,1.0);
}

float llmgeGradient2(vec2 i, vec2 d) { return dot(hash22(i)*2.0-1.0,d); }
float llmgeGradient3(vec3 i, vec3 d) { return dot(hash33(i)*2.0-1.0,d); }
float gradientNoise2(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    vec2 u = llmgeFade2(f);
    vec2 x = vec2(1.0,0.0);
    vec2 y = vec2(0.0,1.0);
    float a = mix(llmgeGradient2(i,f),llmgeGradient2(i+x,f-x),u.x);
    float b = mix(llmgeGradient2(i+y,f-y),llmgeGradient2(i+1.0,f-1.0),u.x);
    return clamp(mix(a,b,u.y)*1.5,-1.0,1.0);
}
float llmgeGradientPlane(vec3 i, vec3 f, vec2 u) {
    vec3 x = vec3(1.0,0.0,0.0);
    vec3 y = vec3(0.0,1.0,0.0);
    float a = mix(llmgeGradient3(i,f),llmgeGradient3(i+x,f-x),u.x);
    float b = mix(llmgeGradient3(i+y,f-y),llmgeGradient3(i+x+y,f-x-y),u.x);
    return mix(a,b,u.y);
}
float gradientNoise3(vec3 p) {
    vec3 i = floor(p);
    vec3 f = fract(p);
    vec3 u = llmgeFade3(f);
    vec3 z = vec3(0.0,0.0,1.0);
    return clamp(mix(llmgeGradientPlane(i,f,u.xy),llmgeGradientPlane(i+z,f-z,u.xy),u.z)*1.5,-1.0,1.0);
}

// Skew the coordinate grid so integer cells index equilateral triangles or tetrahedra.
float llmgeSimplexCorner2(vec2 i, vec2 d) {
    float w = max(0.5-dot(d,d),0.0);
    w *= w;
    return w*w*llmgeGradient2(i,d);
}
float snoise2(vec2 p) {
    vec2 i = floor(p + (p.x+p.y)*0.3660254038);
    vec2 d = (p-i)+(i.x+i.y)*0.2113248654;
    float first = step(d.y,d.x);
    vec2 offset = vec2(first,1.0-first);
    float a = llmgeSimplexCorner2(i,d);
    float b = llmgeSimplexCorner2(i+offset,d-offset+0.2113248654);
    float c = llmgeSimplexCorner2(i+1.0,d-1.0+0.4226497308);
    return clamp(65.0*(a+b+c),-1.0,1.0);
}
float llmgeSimplexCorner3(vec3 i, vec3 d) {
    float w = max(0.6-dot(d,d),0.0);
    w *= w;
    return w*w*llmgeGradient3(i,d);
}
float snoise3(vec3 p) {
    vec3 i = floor(p + (p.x+p.y+p.z)*(1.0/3.0));
    vec3 d = (p-i)+(i.x+i.y+i.z)*(1.0/6.0);
    // Rank the coordinates, breaking ties in x, y, z order.
    float xy = step(d.y,d.x);
    float xz = step(d.z,d.x);
    float yz = step(d.z,d.y);
    vec3 rank = vec3(xy+xz,1.0-xy+yz,2.0-xz-yz);
    vec3 next = step(vec3(1.5),rank);
    vec3 last = step(vec3(0.5),rank);
    float a = llmgeSimplexCorner3(i,d);
    float b = llmgeSimplexCorner3(i+next,d-next+(1.0/6.0));
    float c = llmgeSimplexCorner3(i+last,d-last+(1.0/3.0));
    float e = llmgeSimplexCorner3(i+1.0,d-0.5);
    return clamp(28.0*(a+b+c+e),-1.0,1.0);
}

vec2 llmgeOctave2(vec2 p) {
    return vec2(1.6*p.x-1.2*p.y,1.2*p.x+1.6*p.y)+vec2(17.0,31.0);
}
vec3 llmgeOctave3(vec3 p) {
    return vec3(1.6*p.y-1.2*p.z,1.2*p.y+1.6*p.z,2.0*p.x)+vec3(17.0,31.0,47.0);
}
float fbm4_2(vec2 p) {
    float sum = 0.0;
    float amplitude = 0.5;
    for (int i=0; i<4; i++) {
        sum += amplitude*snoise2(p);
        p = llmgeOctave2(p);
        amplitude *= 0.5;
    }
    return sum*(16.0/15.0);
}
float fbm4_3(vec3 p) {
    float sum = 0.0;
    float amplitude = 0.5;
    for (int i=0; i<4; i++) {
        sum += amplitude*snoise3(p);
        p = llmgeOctave3(p);
        amplitude *= 0.5;
    }
    return sum*(16.0/15.0);
}
float fbm6_2(vec2 p) {
    float sum = 0.0;
    float amplitude = 0.5;
    for (int i=0; i<6; i++) {
        sum += amplitude*snoise2(p);
        p = llmgeOctave2(p);
        amplitude *= 0.5;
    }
    return sum*(64.0/63.0);
}
float fbm6_3(vec3 p) {
    float sum = 0.0;
    float amplitude = 0.5;
    for (int i=0; i<6; i++) {
        sum += amplitude*snoise3(p);
        p = llmgeOctave3(p);
        amplitude *= 0.5;
    }
    return sum*(64.0/63.0);
}

vec2 worley(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    vec2 nearest = vec2(4.0);
    // A cell outside this window is at distance >= 2, beyond the second closest point.
    for (int y=-2; y<3; y++) {
        for (int x=-2; x<3; x++) {
            vec2 cell = vec2(float(x),float(y));
            vec2 delta = cell + hash22(i+cell) - f;
            float dist2 = dot(delta,delta);
            nearest = vec2(min(nearest.x,dist2),min(nearest.y,max(nearest.x,dist2)));
        }
    }
    return sqrt(nearest);
}

vec2 domainWarp2(vec2 p, float strength) {
    return p + strength*vec2(fbm4_2(p),fbm4_2(p+vec2(19.0,47.0)));
}
vec3 domainWarp3(vec3 p, float strength) {
    return p + strength*vec3(fbm4_3(p),fbm4_3(p+vec3(19.0,47.0,11.0)),fbm4_3(p+vec3(31.0,13.0,53.0)));
}

vec2 llmgeTileUv(vec2 uv, vec2 cell) {
    vec3 seed = hash32(cell);
    float angle = seed.z*6.2831853072;
    float c = cos(angle);
    float s = sin(angle);
    return vec2(c*uv.x-s*uv.y,s*uv.x+c*uv.y) + seed.xy;
}
vec4 textureNoTile(sampler2D map, vec2 uv) {
    vec2 dx = dFdx(uv);
    vec2 dy = dFdy(uv);
    vec2 cell = floor(uv*0.5);
    vec2 f = fract(uv*0.5);
    float upper = step(1.0,f.x+f.y);
    vec3 low = vec3(1.0-f.x-f.y, f.x, f.y);
    vec3 high = vec3(f.x+f.y-1.0, 1.0-f.y, 1.0-f.x);
    vec3 weights = clamp(mix(low,high,upper),0.0,1.0);
    weights = weights*weights;
    weights /= weights.x+weights.y+weights.z;
    vec4 a = textureGrad(map,llmgeTileUv(uv,cell+upper),dx,dy);
    vec4 b = textureGrad(map,llmgeTileUv(uv,cell+vec2(1.0,0.0)),dx,dy);
    vec4 c = textureGrad(map,llmgeTileUv(uv,cell+vec2(0.0,1.0)),dx,dy);
    return a*weights.x+b*weights.y+c*weights.z;
}

float aastep(float edge, float value) {
    float width = max(0.5*fwidth(value),0.000001);
    return smoothstep(-width,width,value-edge);
}

// The three projections share derivatives of p, evaluated before any divergent branch.
vec4 llmgeProjectedNoTile(sampler2D map, vec2 uv, vec2 dx, vec2 dy) {
    vec2 cell = floor(uv*0.5);
    vec2 f = fract(uv*0.5);
    float upper = step(1.0,f.x+f.y);
    vec3 low = vec3(1.0-f.x-f.y, f.x, f.y);
    vec3 high = vec3(f.x+f.y-1.0, 1.0-f.y, 1.0-f.x);
    vec3 weights = clamp(mix(low,high,upper),0.0,1.0);
    weights = weights*weights;
    weights /= weights.x+weights.y+weights.z;
    vec4 a = textureGrad(map,llmgeTileUv(uv,cell+upper),dx,dy);
    vec4 b = textureGrad(map,llmgeTileUv(uv,cell+vec2(1.0,0.0)),dx,dy);
    vec4 c = textureGrad(map,llmgeTileUv(uv,cell+vec2(0.0,1.0)),dx,dy);
    return a*weights.x+b*weights.y+c*weights.z;
}

vec4 triplanarNoTile(sampler2D map, vec3 p, vec3 axisWeights) {
    vec3 dx = dFdx(p);
    vec3 dy = dFdy(p);
    vec3 weights = clamp(axisWeights,0.0,1.0);
    float total = dot(weights,vec3(1.0));
    weights = total > 0.000001 ? weights/max(total,0.000001) : vec3(0.0,1.0,0.0);
    weights *= smoothstep(vec3(0.01),vec3(0.02),weights);
    weights /= dot(weights,vec3(1.0));

    vec4 result = vec4(0.0);
    // A one-iteration runtime block keeps the texture reads inside GPU branches.
    do {
        if (weights.x > 0.0) result += weights.x*llmgeProjectedNoTile(map,p.zy,dx.zy,dy.zy);
        if (weights.y > 0.0) result += weights.y*llmgeProjectedNoTile(map,p.xz,dx.xz,dy.xz);
        if (weights.z > 0.0) result += weights.z*llmgeProjectedNoTile(map,p.xy,dx.xy,dy.xy);
    } while (false);
    return result;
}
