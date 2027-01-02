// Wszystkie wymiary w "pikselach wzorca" (obraz 2000x1100) mnozone przez Px.
cbuffer Frame : register(b0) { float2 Res; float Px; float Time; };

struct Node { float2 pos; float r; float coc; float bright; float elong; float2 dir; };
struct Link { float2 a; float2 b; float ya; float yb; float alpha; float th; };
StructuredBuffer<Node> Nodes : register(t0);
StructuredBuffer<Link> Links : register(t1);
Texture2D<float4> Palette : register(t2);
SamplerState Smooth : register(s0);

// Srednica krazka rozproszenia dla "glebokosci" yd (0 = gora kadru, 1 = dol). To samo liczy Scene.Coc.
float Coc(float yd) { return max(0, yd - 0.855) * 165 + max(0, 0.435 - yd) * 290; }
// Mgla: im dalej, tym slabiej
float Fog(float yd) { return lerp(0.10, 1, smoothstep(0.18, 0.60, yd)) * lerp(1, 0.50, smoothstep(0.84, 1.02, yd)); }

float Hash(float2 p) { float3 q = frac(float3(p.xyx) * .1031); q += dot(q, q.yzx + 33.33); return frac((q.x + q.y) * q.z); }
float3 Dither(float2 p) { p += frac(Time * 7.13) * 61; return (float3(Hash(p), Hash(p + 17.7), Hash(p + 41.3)) + float3(Hash(p + 71.1), Hash(p + 97.9), Hash(p + 127.3)) - 1) / 255; }

// Barwa swiatla: lawendowa po lewej, blekitna w srodku, chlodna po prawej
float3 Tint(float x)
{
    float3 l = float3(.82, .76, 1), c = float3(.70, .84, 1), r = float3(.70, .79, 1);
    return x < .5 ? lerp(l, c, smoothstep(.05, .5, x)) : lerp(c, r, smoothstep(.5, .95, x));
}

// ---------- tlo ----------
float4 FullVS(uint id : SV_VertexID) : SV_Position { return float4(id == 1 ? 3 : -1, id == 2 ? 3 : -1, 0, 1); }

float3 Bicubic(float2 uv)
{
    float2 size; Palette.GetDimensions(size.x, size.y);
    float2 p = uv * size - .5, f = frac(p); p -= f;
    float2 w0 = (1 - f) * (1 - f) * (1 - f) / 6, w1 = (4 - 6 * f * f + 3 * f * f * f) / 6, w3 = f * f * f / 6, w2 = 1 - w0 - w1 - w3;
    float2 g0 = w0 + w1, g1 = w2 + w3, h0 = (p - .5 + w1 / g0) / size, h1 = (p + 1.5 + w3 / g1) / size;
    return g0.y * (g0.x * Palette.SampleLevel(Smooth, h0, 0).rgb + g1.x * Palette.SampleLevel(Smooth, float2(h1.x, h0.y), 0).rgb)
         + g1.y * (g0.x * Palette.SampleLevel(Smooth, float2(h0.x, h1.y), 0).rgb + g1.x * Palette.SampleLevel(Smooth, h1, 0).rgb);
}
float4 BackPS(float4 p : SV_Position) : SV_Target
{
    float2 uv = p.xy / Res;
    uv += float2(sin(Time * .11), cos(Time * .083)) * .008; // tlo ledwo zauwazalnie oddycha
    return float4(Bicubic(uv), 1);
}

// Obraz powstaje w 16 bitach na kanal; dithering tylko raz, na koncu, wiec gradienty nie maja paskow ani ziarna
Texture2D<float4> Picture : register(t3);
float4 FinalPS(float4 p : SV_Position) : SV_Target { return float4(Picture.Load(int3(p.xy, 0)).rgb + Dither(p.xy), 1); }

// ---------- linie ----------
struct LinkV { float4 pos : SV_Position; nointerpolation uint id : ID; };
LinkV LinkVS(uint v : SV_VertexID, uint i : SV_InstanceID)
{
    Link l = Links[i]; float2 c = float2(v == 1 || v == 2 || v == 4, v == 2 || v == 4 || v == 5);
    float2 d = l.b - l.a; d /= max(length(d), 1e-3); float2 n = float2(-d.y, d.x);
    float w = (max(Coc(l.ya), Coc(l.yb)) + l.th) * .9 * Px + 2;
    float2 p = lerp(l.a - d * w, l.b + d * w, c.x) + n * lerp(-w, w, c.y);
    LinkV o; o.pos = float4(p / Res * float2(2, -2) + float2(-1, 1), 0, 1); o.id = i; return o;
}
float4 LinkPS(LinkV i) : SV_Target
{
    Link l = Links[i.id]; float2 ab = l.b - l.a, ap = i.pos.xy - l.a;
    float t = saturate(dot(ap, ab) / max(dot(ab, ab), 1e-3)), d = length(ap - ab * t), yd = lerp(l.ya, l.yb, t);
    float w = l.th * Px, W = w + Coc(yd) * Px, hw = W * .9 + .6, x = saturate(d / hw), s = 1 - x * x;
    float a = l.alpha * Fog(yd) * s * s * pow(w / W, .95);
    return float4(saturate(Tint(i.pos.x / Res.x) * a), 1);
}

// ---------- wezly ----------
struct NodeV { float4 pos : SV_Position; float2 q : Q; nointerpolation uint id : ID; };
NodeV NodeVS(uint v : SV_VertexID, uint i : SV_InstanceID)
{
    Node n = Nodes[i]; float2 c = float2(v == 1 || v == 2 || v == 4, v == 2 || v == 4 || v == 5) * 2 - 1;
    float R = (n.r * 6 + n.coc) * Px + 2; float2 q = c * R;
    float2 p = n.pos + n.dir * q.x * n.elong + float2(-n.dir.y, n.dir.x) * q.y;
    NodeV o; o.pos = float4(p / Res * float2(2, -2) + float2(-1, 1), 0, 1); o.q = q; o.id = i; return o;
}
float4 NodePS(NodeV i) : SV_Target
{
    Node n = Nodes[i.id]; float d = length(i.q), r = n.r * Px, c = n.coc * Px, R = r + c * .5;
    float e = .8 + r * .16 + c * .36, disc = 1 - smoothstep(R - e, R + e, d);
    float amp = pow(r * r / (R * R), .62);
    float sharp = r / R, edge = saturate(1 - d / (r * 6 + c));
    float halo = (exp(-d / (r * 1.5 + c * .5)) * .34 + exp(-d * d / (r * r * 9 + c * c)) * .10) * sharp * edge;
    float3 tint = Tint(i.pos.x / Res.x), core = lerp(tint, 1, .72 * sharp * n.bright);
    return float4(saturate((core * disc * amp + tint * float3(.75, .85, 1) * halo) * n.bright), 1);
}
