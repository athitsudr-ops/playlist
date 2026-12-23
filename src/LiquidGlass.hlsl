// One pane of liquid glass. Samples the live backdrop (s1): blurred in the middle, bent like a thick lens at the rim.
// build.ps1 also compiles it with LITE defined, for performance mode: half the samples and no ripples.
#ifdef LITE
#define SAMPLES 8
#else
#define SAMPLES 16
#endif
sampler2D Back : register(s1);
float4 Panel : register(c0);   // x, y, width, height inside the backdrop
float4 Scene : register(c1);   // backdrop width, height, corner radius, time
float4 Light : register(c2);   // pointer x, y inside the panel, glow, tint
float4 Ripple : register(c3);  // centre x, y inside the panel, ring radius, strength
float4 Tone : register(c4);    // glass grey, how much of it covers the backdrop, lift, 1 for the light theme

float3 Look(float2 p) { return tex2Dlod(Back, float4(saturate((Panel.xy + p) / Scene.xy), 0, 0)).rgb; }

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 p = uv * Panel.zw, h = Panel.zw * 0.5, c = p - h;
    float r = min(Scene.z, min(h.x, h.y));
    float2 q = abs(c) - h + r;
    float d = length(max(q, 0)) + min(max(q.x, q.y), 0) - r;   // distance to the rounded edge, negative inside
    float2 corner = max(q, 0.0001);
    float2 axis = q.x > q.y ? float2(1, 0) : float2(0, 1);
    float2 n = sign(c + 0.0001) * (max(q.x, q.y) > 0 ? normalize(corner) : axis);

    float t = saturate(1 + d / 20);
    float lens = t * t * t;
    float time = Scene.w;
    float2 bend = -n * lens * 46;
    bend += 5 * float2(sin(p.y * 0.021 + time * 0.9) + sin(p.x * 0.013 - time * 0.6), cos(p.x * 0.018 + time * 0.7));

#ifdef LITE
    float wave = 0;
#else
    float2 away = p - Ripple.xy;
    float dist = length(away) + 0.001;
    float ring = (dist - Ripple.z) / 34;
    float wave = exp(-ring * ring) * Ripple.w;
    bend += away / dist * wave * cos(ring * 3) * 22;
#endif

    float spread = lerp(22, 2, saturate(lens * 1.4));
    float3 col = 0;
    for (int i = 0; i < SAMPLES; i++)
    {
        float a = i * 2.39996, s = sqrt((i + 0.5) / SAMPLES) * spread;
        col += Look(p + bend + s * float2(cos(a), sin(a)));
    }
    col /= SAMPLES;

    // one flat grey over the whole pane; only the edge catches light
    col = lerp(col, Tone.x, Tone.y * (1 - 0.55 * lens)) + Tone.z;

    float2 dir = normalize(lerp(float2(-0.55, -0.83), normalize(Light.xy - h + 0.001), 0.75 * Light.z) + 0.0001);
    float facing = dot(n, dir);
    float rim = exp(d / 1.1);
    float glint = 0.14 + 0.62 * pow(saturate(facing), 3) + 0.26 * pow(saturate(-facing), 4);
    col += rim * glint * (1 - 0.45 * Tone.w);
    col -= Tone.w * rim * 0.22 * saturate(0.35 - facing);   // white glass on a light ground needs a shaded side
    col += wave * lerp(0.10, -0.08, Tone.w);
    float alpha = saturate(0.5 - d);
    return float4(saturate(col) * alpha, alpha);
}
