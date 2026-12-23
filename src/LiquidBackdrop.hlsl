// The window background: folds of brushed, grainy silver on black that sway slowly and are pushed along by the pointer.
// build.ps1 also compiles it with LITE defined, for performance mode: the same folds without the pointer.
float4 Scene : register(c0);     // width, height, flow phase, 1 for the light theme
float4 Light : register(c1);     // pointer x, y in pixels, glow
float4 Quiet : register(c2);     // centre and half size, in pixels, of text that needs a calm ground
float4 Quiet2 : register(c3);    // a second one
float4 Flow[16] : register(c4);  // 8 x 4 points, two per register: how far the pointer has dragged the surface

static const int Folds = 6;

float Hash(float2 p) { p = frac(p * float2(0.1031, 0.1030)); p += dot(p, p.yx + 33.33); return frac((p.x + p.y) * p.x * 7.13 + p.y * 3.7); }

float Calm(float2 px, float4 area)
{
    // a wide, round falloff: a rectangle with soft corners would show as a box on the bright folds
    float2 q = (px - area.xy) / max(area.zw * 1.7 + 0.17 * Scene.y, 1);
    return exp(-dot(q, q)) * saturate((area.z + 300) / 300);
}

float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 px = uv * Scene.xy;
    float2 p = px / Scene.y;             // the window is one unit high
    float wide = Scene.x / Scene.y, t = Scene.z;

#ifndef LITE
    // drag: a smooth blend of the 8 x 4 points
    float2 grid = uv * float2(7, 3), drag = 0; float total = 0;
    for (int j = 0; j < 4; j++)
    {
        float wy = exp(-(grid.y - j) * (grid.y - j) * 1.4);
        for (int i = 0; i < 4; i++)
        {
            float2 dx = grid.x - float2(i * 2, i * 2 + 1), w = exp(-dx * dx * 1.4) * wy;
            float4 f = Flow[j * 4 + i];
            drag += f.xy * w.x + f.zw * w.y;
            total += w.x + w.y;
        }
    }
    p -= drag / total;
#endif

    // the folds lean a little, so that they cross a wide window
    float2 c = p - float2(wide * 0.5, 0.5);
    float2 q = float2(c.x * 0.93 + c.y * 0.36, c.y * 0.93 - c.x * 0.36);
    float spread = (wide + 0.5) / Folds;

    float dark = 1;
    for (int n = 0; n < Folds; n++)
    {
        float a = n * 2.4;
        float freq = 4.6 + 0.9 * sin(a * 1.7), size = 0.17 + 0.04 * sin(a * 2.3);
        float angle = q.y * freq + a + t * (0.30 + 0.06 * sin(a)) ;
        float bend, turn; sincos(angle, bend, turn);
        float x = q.x - (n - Folds * 0.5 + 0.5) * spread - size * bend - 0.04 * sin(q.y * 2.1 - t * 0.23 + a * 3);
        float slope = size * freq * turn;
        float s = x / sqrt(1 + slope * slope);

        // the side a fold curves around catches the light softly, the other side drops off sharply
        float side = s < 0 ? bend : -bend;
        float soft = saturate(side * 0.5 + 0.5);
        float width = 0.016 + 0.20 * soft * soft;
        float edge = sqrt(s * s + 0.00003);
        float power = 0.74 + 0.30 * sin(a * 1.3 + 0.9);
        float swell = 0.45 + 0.55 * bend * bend;           // bright in the bends, thin at the necks
        float light = power * (0.94 * swell * exp(-pow(edge / width, 1.35)) + 0.30 * exp(-edge / 0.007));
        dark *= 1 - saturate(light);
    }
    float shine = 1 - dark;

#ifndef LITE
    float2 to = (Light.xy - px) / Scene.y;
    shine *= 1 + 0.45 * Light.z * exp(-dot(to, to) * 14);
#endif
    shine *= 1 - 0.76 * (1 - (1 - Calm(px, Quiet)) * (1 - Calm(px, Quiet2)));   // the two melt into each other

    // sandblasted metal: dots that show most where the light fades
    float2 at = floor(px);
    float grain = Hash(at) * 0.55 + Hash(floor(px / 2) + 71) * 0.45 - 0.5;
    float mid = shine * (1.15 - 0.75 * saturate(shine));

    float night = 0.016 + 0.68 * saturate(shine) + grain * (0.020 + 0.32 * mid);
    float day = 0.745 + 0.115 * saturate(shine * 1.15) + grain * (0.024 + 0.07 * mid);
    float3 silver = lerp(float3(0.970, 0.988, 1.030), 1, Scene.w);
    return float4(saturate(lerp(night, day, Scene.w) * silver), 1);
}
