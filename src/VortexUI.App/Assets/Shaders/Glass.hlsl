// Liquid Glass (ps_3_0). Übersetzen: dotnet run --project tools/AssetGen -- shaders src/VortexUI.App/Assets/Shaders
// Eingang ist der Hintergrundausschnitt hinter der Fläche. Der Rand wirkt wie eine geschliffene Linse:
// Er bricht den Hintergrund nach innen, zerlegt ihn leicht in Farben und fängt Licht ein.
// Mit BAR entsteht GlassBar.ps für die Taskleiste: Die Fläche wölbt sich an einer Stelle nach innen,
// und hinter dem Symbol liegt eine zweite, kleine Glaslinse mit Leuchtkante.

sampler2D Backdrop : register(s0);

float2 Size    : register(c0);  // Breite, Höhe in DIP
float2 Shape   : register(c1);  // Eckenradius, Breite der gewölbten Randzone
float4 Optics  : register(c2);  // Brechung in DIP, Farbsaum, Körnung, Sättigung
float4 Tint    : register(c3);  // Farbe, Deckkraft
float4 Accent  : register(c4);  // Farbe, Stärke des Leuchtens am unteren Rand
float4 Rim     : register(c5);  // Farbe, Stärke der Lichtkante
float4 Surface : register(c6);  // Reflexion, Glanz, Innenschatten, Pixel je DIP
float2 Light   : register(c7);  // Lichtquelle, 0 bis 1 innerhalb der Fläche, auch außerhalb erlaubt
float  Sweep   : register(c8);  // Position des wandernden Glanzstreifens
#ifdef BAR
float4 Area    : register(c9);  // Mitte der Leiste gegen die Mitte des Elements, halbe Größe
float4 Bulge   : register(c10); // Mitte entlang der Leiste, Höhe, halbe Breite, -
float2 Inward  : register(c11); // Richtung zur Bildschirmmitte
float4 Tile    : register(c12); // Mitte und halbe Größe der Fläche hinter dem Symbol
float4 Look    : register(c13); // Radius, Deckkraft des Glases, Stärke der Leuchtkante, Breite des Scheins
float4 Neon    : register(c14); // Farbe, Stärke des wandernden Lichts
float2 Beam    : register(c15); // Richtung des wandernden Lichts
#endif

float Box(float2 p, float2 h, float r)
{
    float2 q = abs(p) - h + r;
    return min(max(q.x, q.y), 0) + length(max(q, 0)) - r;
}

float Hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

float4 main(float2 uv : TEXCOORD0) : COLOR0
{
    float2 o = (uv - 0.5) * Size; // Lage im Element, danach richtet sich der Hintergrund
#ifdef BAR
    float2 h = Area.zw;
    float2 p = o - Area.xy;
    float v = dot(p, Inward), hv = dot(h, abs(Inward));
    float u = (dot(p, abs(Inward.yx)) - Bulge.x) / Bulge.z;
    float hill = saturate(1 - u * u);
    hill *= hill * Bulge.y;
    // Die Leiste wird an dieser Stelle gedehnt. Brechung, Kante und Glanz folgen dadurch von selbst.
    p -= Inward * hill * saturate((v + hv) / (2 * hv + hill));
    float2 at01 = p / (2 * h) + 0.5;
#else
    float2 h = Size * 0.5;
    float2 p = o;
    float2 at01 = uv;
#endif
    float d = Box(p, h, Shape.x);

    // Randprofil: t läuft von 0 (eben) bis 1 (Kante), n zeigt nach außen.
    float soft = min(max(Shape.x, Shape.y * 1.3), min(h.x, h.y));
    float2 q = max(abs(p) - h + soft, 0);
    float len = length(q);
    float t = saturate((len - soft) / Shape.y + 1);
    float2 n = q / max(len, 0.001) * (p < 0 ? -1 : 1);
    float bend = 1 - sqrt(saturate(1 - t * t));

    // Brechung, Streuung und Farbsaum
    float2 jitter = (float2(Hash(p), Hash(p.yx + 17.3)) - 0.5) * Optics.z * 6;
    float2 at = o - n * bend * Optics.x + jitter;
#ifdef BAR
    // Linse hinter dem Symbol: vergrößert leicht und bricht am Rand
    float2 tp = o - Tile.xy;
    float td = Box(tp, Tile.zw, Look.x);
    float inside = saturate(0.5 - td * Surface.w) * Look.y;
    float te = saturate(td / 9 + 1);
    float2 tn = normalize(max(abs(tp) - Tile.zw + max(Look.x, 6), 0) + 0.0001) * (tp < 0 ? -1 : 1);
    at -= inside * (tp * 0.16 + tn * te * te * 11);
#endif
    float2 split = n * (bend * 0.30 + t * t * 0.05) * Optics.x * Optics.y;
    float3 c;
    c.r = tex2D(Backdrop, (at - split) / Size + 0.5).r;
    c.g = tex2D(Backdrop, at / Size + 0.5).g;
    c.b = tex2D(Backdrop, (at + split) / Size + 0.5).b;
    c = lerp(dot(c, float3(0.2126, 0.7152, 0.0722)), c, 1 + Optics.w);
    c += (Hash(p * 1.7) - 0.5) * (Optics.z * 0.05 + 0.006); // Der kleine feste Anteil verhindert Farbstufen.

#ifdef BAR
    c = lerp(c, Tint.rgb, Tint.a * (1 - inside * 0.45)); // Die Linse ist klarer als die Leiste.
#else
    c = lerp(c, Tint.rgb, Tint.a);
#endif
    float2 g = float2((at01.x - 0.5) / 0.75, (at01.y - 1.05) / 0.6);
    c += Accent.rgb * Accent.a * saturate(1 - length(g));

    // Spiegelungen: Umgebung am Rand, zwei schräge Lichtbahnen auf der Fläche
    float2 towards = normalize((Light - 0.5) * h * 2 + 0.001);
    float facing = dot(n, towards);
    float fresnel = t * t * t;
    float3 mirror = tex2D(Backdrop, 1 - uv).rgb;
    c = lerp(c, mirror * 1.1 + 0.10, fresnel * Surface.x * 0.45);
    float s = (p.x * 0.86 + p.y * 0.5) / (h.x + h.y);
    float bands = smoothstep(0.13, 0, abs(s + 0.40)) * 0.060 + smoothstep(0.035, 0, abs(s + 0.17)) * 0.045;
    c += bands * Surface.x * (1 - at01.y * 0.8);

    // Glanz: weicher Schein von oben, Lichtfleck an der Lichtquelle, wandernder Streifen
    float top = saturate(1 - at01.y * h.y * 2 / min(h.y * 1.1, 110));
    float spot = saturate(1 - length((at01 - Light) * h * 2) / (max(h.x, h.y) * 1.1));
    c += (top * top * 0.085 + spot * spot * 0.15) * Surface.y;
#ifndef BAR
    float k = (p.x * 0.9 + p.y * 0.35) / (h.x * 0.9 + h.y * 0.35) * 0.5 + 0.5 - Sweep;
    c += exp(-k * k * 90) * 0.15 * (0.35 + Surface.y);
#endif

    // Materialtiefe: Schatten auf der lichtabgewandten Seite
    c *= 1 - fresnel * saturate(0.35 - facing) * Surface.z;

    // Lichtkante, je Farbkanal minimal versetzt
    float3 edge = saturate(1 - abs(d + 0.85 + float3(-0.55, 0, 0.55) * Optics.y) / 0.95);
    float lit = 0.20 + 0.95 * pow(saturate(facing), 1.5) + 0.45 * pow(saturate(-facing), 3);
    c += Rim.rgb * (edge + pow(t, 7) * 0.20) * lit * Rim.a;

#ifdef BAR
    // Glasfläche: heller zur Oberkante, feine Lichtkante oben, Schatten unten
    float ty = saturate(tp.y / (2 * Tile.w) + 0.5);
    c += inside * (0.075 * (1 - ty) + 0.03 + Neon.rgb * 0.06);
    c += inside * te * te * te * (0.30 * saturate(-tn.y + 0.15) - 0.10 * saturate(tn.y));
    // Leuchtkante mit weichem Schein. Das wandernde Licht hellt sie an einer Stelle auf.
    float beam = saturate(dot(normalize(tp / Tile.zw + 0.0001), Beam));
    beam *= beam; beam *= beam * beam;
    float ring = exp(-td * td * 1.1);
    float glow = exp(-abs(td) / Look.w) * (td > 0 ? 1 : 0.6);
    float power = Look.z * (0.62 + beam * Neon.a * 1.9);
    c += Neon.rgb * (ring * 0.95 + glow * 0.30) * power;
    c += ring * ring * power * (0.10 + 0.35 * beam * Neon.a);
    // Die Kante der Leiste nimmt an der Wölbung etwas von der Leuchtfarbe an.
    c += Neon.rgb * edge.g * saturate(1 - u * u) * Look.z * 0.55;

    float mask = saturate(0.5 - d * Surface.w);
#else
    float mask = Shape.x <= 0 ? 1 : saturate(0.5 - d * Surface.w);
#endif
    return float4(saturate(c) * mask, mask);
}