// Liquid Glass for NovaDock, fitted to the real Dock of macOS 27.4 (dark mode, 2x screen).
// Sizes are in physical pixels: multiply the pt values in the comments by the monitor scale.
Texture2D Screen : register(t0);          // the strip of the monitor around the dock, WITHOUT the dock
SamplerState Linear : register(s0);       // bilinear, clamp

cbuffer Glass : register(b0)
{
    float4 Bar;       // left, top, right, bottom of the glass, in Screen pixels
    float2 ScreenSize;
    float  Radius;    // 21.5 pt
    float  BendWidth; // 13 pt: how far from the edge the picture is bent
    float  BendDepth; // 27 pt: how far inwards the very edge looks
    float  Blur;      // 0.5 pt between the samples
    float  Scale;     // pixels per pt
    float  RimLight;  // 0.24 in dark mode
    float4 Tint;      // rgb = 0.34, a = 0.22 in dark mode; light mode not measured yet
    float2 Offset;    // where the top left corner of the glass window lies in Screen
    float  White;     // 0: ordinary colours; above 0 (HDR screen): linear light, where this much is the white of ordinary programs
    float  Unused;
};

float4 corner(uint id : SV_VertexID) : SV_Position { return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1); } // one triangle over everything

float3 Sharp(float2 p)
{
    float3 c = Screen.SampleLevel(Linear, p / ScreenSize, 0).rgb; if (White <= 0) return c;
    c = saturate(c / White); return lerp(1.055 * pow(max(c, 0.0031308), 1 / 2.4) - 0.055, c * 12.92, step(c, 0.0031308)); // back to the colours programs draw with
}

float4 main(float4 pos : SV_Position) : SV_Target
{
    float2 p = pos.xy + Offset; // position in Screen pixels
    float2 c = (Bar.xy + Bar.zw) * 0.5, h = (Bar.zw - Bar.xy) * 0.5 - Radius;
    float2 d = p - c, s = float2(d.x < 0 ? -1 : 1, d.y < 0 ? -1 : 1), q = abs(d) - h;

    // signed distance to the rounded bar (negative inside) and the outward direction
    float dist; float2 n;
    if (q.x > 0 && q.y > 0) { float l = length(q); dist = l - Radius; n = s * q / max(l, 0.0001); }
    else if (q.x > q.y)     { dist = q.x - Radius; n = float2(s.x, 0); }
    else                    { dist = q.y - Radius; n = float2(0, s.y); }

    if (dist > 1.5) return 0;

    // refraction: a round glass edge, strongest at the rim, none past BendWidth
    float t = 1 - saturate(-dist / BendWidth);
    float2 from = p - n * BendDepth * (1 - sqrt(saturate(1 - t * t)));

    float3 sum = 0; float weight = 0;
    for (int j = -2; j <= 2; j++)
        for (int i = -2; i <= 2; i++)
        {
            float g = exp(-(i * i + j * j) * 0.5);
            sum += g * Sharp(from + float2(i, j) * Blur); weight += g;
        }
    float3 col = lerp(sum / weight, Tint.rgb, Tint.a);

    // light runs along the top and the bottom edge, hardly along the sides
    float depth = -dist / Scale;
    float rim = depth < 0.6 ? 1 : 0.22 * saturate(1 - depth / 4.5);
    col += abs(n.y) * RimLight * rim;

    float cover = saturate(0.5 - dist);                              // smooth edge
    float line_ = saturate(1.5 - dist) * (1 - cover) * 0.65;         // thin dark line just outside
    return float4(saturate(col) * cover, cover + line_);             // premultiplied alpha
}

// Did the picture under the bar change? Drawn with a counter of pixels: the same ones are thrown away.
Texture2D Before : register(t1);
float4 differs(float4 pos : SV_Position) : SV_Target
{
    int3 p = int3(pos.xy, 0); float3 d = abs(Screen.Load(p).rgb - Before.Load(p).rgb);
    if (max(d.r, max(d.g, d.b)) < 0.002) discard;
    return 1;
}
