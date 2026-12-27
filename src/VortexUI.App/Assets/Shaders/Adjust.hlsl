// Bildkorrektur für Videohintergründe (ps_2_0). Rechnet genauso wie ImageAdjuster.Apply für Standbilder.
sampler2D Input : register(s0);

float4 Tone : register(c0);  // Helligkeit, Kontrast, Sättigung, Wärme
float4 Tint : register(c1);  // Farbe, Stärke
float Vignette : register(c2);

float4 main(float2 uv : TEXCOORD0) : COLOR0
{
    float4 s = tex2D(Input, uv);
    float3 c = s.rgb + Tone.x * 0.45;
    c = (c - 0.5) * (1 + Tone.y) + 0.5;
    float l = dot(c, float3(0.2126, 0.7152, 0.0722));
    c = l + (c - l) * (1 + Tone.z);
    c += float3(0.10, 0.01, -0.10) * Tone.w;
    c = lerp(c, Tint.rgb * (l * 1.25 + 0.08), Tint.a);
    float2 p = uv - 0.5;
    c *= 1 - Vignette * smoothstep(0.10, 0.52, dot(p, p));
    return float4(saturate(c) * s.a, s.a);
}
