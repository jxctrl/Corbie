namespace Vision.Desktop.Effects.Teleport.Crows;

internal static class CrowShaders
{
    public const string Source = """
cbuffer Frame : register(b0)
{
    float4 Proj;      // x 2F/W, y 2F/H, z near plane, w person depth
    float4 Timing;    // x t, y duration, z appearing, w grade
    float4 Light;     // xyz direction towards the key light, w key intensity
    float4 Scene;     // rgb average scene colour (RGB), w red flash
    float4 Screen;    // x W, y H, z 1/W, w 1/H
    float4 Dissolve;  // x edge width (s), y darkening lead (s), z darkening gain, w front noise (s)
};

Texture2D<float4> SceneTex  : register(t0);
Texture2D<float4> PersonTex : register(t1);
Texture2D<float>  MaskTex   : register(t2);
Texture2D<float>  TimeTex   : register(t3);
Texture2D<float4> CrowTex   : register(t4);
SamplerState Linear : register(s0);

float Hash(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float ValueNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3 - 2 * f);
    float a = Hash(i), b = Hash(i + float2(1, 0)), c = Hash(i + float2(0, 1)), d = Hash(i + float2(1, 1));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

// 1 = this pixel of the body is still there, 0 = it has become crows.
float Remain(float2 uv, float2 pix, out float dark)
{
    float T = TimeTex.SampleLevel(Linear, uv, 0);
    float n = ValueNoise(pix / 6.0) * 0.55 + ValueNoise(pix / 19.0) * 0.45;
    float jitter = (n - 0.5) * Dissolve.w;
    float t = Timing.x;
    dark = saturate((t - (T + jitter * 1.6 - Dissolve.y)) / Dissolve.y) * Dissolve.z;
    return saturate((T + jitter - t) / Dissolve.x);
}

struct VSIn
{
    float3 Pos   : POSITION;
    float3 Nrm   : NORMAL;
    float4 Wing  : TEXCOORD0;   // side, outer weight, span, part
    float4 R0    : INST0;
    float4 R1    : INST1;
    float4 R2    : INST2;
    float4 Anim  : INST3;       // phase, amplitude, fold, weight
    float4 Extra : INST4;       // sheen seed, body bob
};

struct VSOut
{
    float4 Pos   : SV_Position;
    float3 World : TEXCOORD0;
    float3 Nrm   : TEXCOORD1;
    float4 Info  : TEXCOORD2;   // weight, part, sheen, span
};

float3 RotZ(float3 p, float a) { float c = cos(a), s = sin(a); return float3(p.x * c - p.y * s, p.x * s + p.y * c, p.z); }
float3 RotY(float3 p, float a) { float c = cos(a), s = sin(a); return float3(p.x * c + p.z * s, p.y, -p.x * s + p.z * c); }

VSOut VSCrow(VSIn v)
{
    float3 p = v.Pos;
    float3 n = v.Nrm;
    float side = v.Wing.x;
    if (side != 0)
    {
        float phase = v.Anim.x, amp = v.Anim.y, fold = v.Anim.z;
        float outer = v.Wing.y;
        float beat = amp * (1 - fold);
        // Two-bone wing: the hand lags behind the arm, which gives the whip-like crow wing beat.
        float arm = beat * sin(phase) + 0.12 * (1 - fold) - fold * 0.35;
        float hand = (beat * 0.6 * sin(phase - 0.85) - fold * 0.25) * outer;
        const float3 wrist = float3(0.56, 0.02, 0.06);
        const float3 shoulder = float3(0.06, 0.02, 0.06);
        p = wrist + RotY(RotZ(p - wrist, hand), fold * 2.3 * outer);
        n = RotY(RotZ(n, hand), fold * 2.3 * outer);
        p = shoulder + RotY(RotZ(p - shoulder, arm), fold * 1.25);
        n = RotY(RotZ(n, arm), fold * 1.25);
        p.x *= side;
        n.x *= side;
    }
    p.y -= v.Extra.y * sin(v.Anim.x);

    float4 p4 = float4(p, 1);
    float3 world = float3(dot(v.R0, p4), dot(v.R1, p4), dot(v.R2, p4));
    float3 wn = float3(dot(v.R0.xyz, n), dot(v.R1.xyz, n), dot(v.R2.xyz, n));

    VSOut o;
    o.Pos = float4(world.x * Proj.x, world.y * Proj.y, (world.z - Proj.z) * 0.5, world.z);
    o.World = world;
    o.Nrm = wn;
    o.Info = float4(v.Anim.w, v.Wing.w, v.Extra.x, v.Wing.z);
    return o;
}

float4 PSCrow(VSOut i) : SV_Target
{
    float3 V = normalize(-i.World);
    float3 N = normalize(i.Nrm);
    if (dot(N, V) < 0) N = -N;

    float part = i.Info.y;
    float3 albedo = float3(0.016, 0.017, 0.022);
    if (part > 2.5 && part < 3.5) albedo = float3(0.03, 0.03, 0.034);   // beak
    if (part > 3.5) albedo = float3(0.022, 0.022, 0.026);               // loose feather

    float3 L = normalize(Light.xyz);
    float3 ambient = Scene.rgb;
    float lum = dot(ambient, float3(0.3, 0.59, 0.11));
    float ndl = saturate(dot(N, L));
    float3 color = albedo * (0.55 + 2.4 * lum * ndl) + albedo * ambient * 0.9;

    // Glossy plumage with the blue-violet iridescence of a crow.
    float3 H = normalize(L + V);
    float spec = pow(saturate(dot(N, H)), (part > 2.5 && part < 3.5) ? 48 : 18) * Light.w;
    float hue = frac(dot(N, V) * 1.4 + i.Info.z);
    float3 sheen = lerp(float3(0.13, 0.12, 0.20), float3(0.10, 0.15, 0.19), hue);
    color += sheen * spec * (0.25 + 0.6 * lum);
    float rim = pow(1 - saturate(dot(N, V)), 3);
    color += ambient * rim * 0.07;

    // Crows behind the person's plane are hidden by what is left of the body.
    float2 uv = i.Pos.xy * Screen.zw;
    float behind = saturate((i.World.z - Proj.w) / 0.04);
    float occlusion = 0;
    if (behind > 0)
    {
        float dark;
        occlusion = behind * MaskTex.SampleLevel(Linear, uv, 0) * Remain(uv, i.Pos.xy, dark);
    }

    float a = i.Info.x * (1 - occlusion);
    return float4(color * a, a);
}

struct FSOut
{
    float4 Pos : SV_Position;
    float2 Uv  : TEXCOORD0;
};

FSOut VSFull(uint id : SV_VertexID)
{
    FSOut o;
    float2 uv = float2((id << 1) & 2, id & 2);
    o.Uv = uv;
    o.Pos = float4(uv * float2(2, -2) + float2(-1, 1), 0, 1);
    return o;
}

float3 Grade(float3 c, float g)
{
    float l = dot(c, float3(0.299, 0.587, 0.114));
    float3 d = lerp(c, l.xxx, 0.78 * g);
    d = lerp(d, 1 - (1 - d) * (1 - d) * 0.92, 0.55 * g);
    d = lerp(d, d * float3(1.03, 0.985, 0.975), g);
    return saturate(d);
}

float4 PSComposite(FSOut i) : SV_Target
{
    float2 uv = i.Uv;
    float3 scene = SceneTex.SampleLevel(Linear, uv, 0).rgb;
    float3 person = PersonTex.SampleLevel(Linear, uv, 0).rgb;
    float mask = MaskTex.SampleLevel(Linear, uv, 0);

    float dark;
    float remain = Remain(uv, i.Pos.xy, dark);
    float3 ink = float3(0.02, 0.02, 0.03) + person * 0.05;
    float3 body = lerp(person, ink, saturate(dark));
    float3 color = lerp(scene, body, mask * remain);

    color = Grade(color, Timing.w);

    float flash = Scene.w;
    if (flash > 0.001)
    {
        float l = dot(color, float3(0.299, 0.587, 0.114));
        float3 red = lerp(float3(0.86, 0.04, 0.03), float3(0.63, 0.61, 0.61), smoothstep(0.42, 0.64, l));
        color = lerp(color, red, flash);
    }

    float4 acc = CrowTex.SampleLevel(Linear, uv, 0);
    float cover = saturate(acc.a);
    float3 crow = acc.rgb / max(acc.a, 1e-4);
    color = lerp(color, crow, cover);

    float2 d = uv - 0.5;
    color *= 1 - Timing.w * 0.45 * dot(d, d);
    return float4(color, 1);
}
""";
}
