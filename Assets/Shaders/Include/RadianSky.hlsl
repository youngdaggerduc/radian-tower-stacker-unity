#ifndef RADIAN_SKY_INCLUDED
#define RADIAN_SKY_INCLUDED
// The HDRI sky and the air in front of it. Every shader that needs sky light or haze goes through here,
// so distant ground, clouds and lettering all dissolve into exactly the sky that is drawn behind them.

TEXTURE2D(_RadianSkyA); SAMPLER(sampler_RadianSkyA);
TEXTURE2D(_RadianSkyB); SAMPLER(sampler_RadianSkyB);
float4 _RadianSkyTintA, _RadianSkyTintB;   // rgb exposure and grade, w rotation in turns
float4 _RadianAir;                         // x ground haze density, y haze height, z background density, w clear distance
float4 _RadianSunDir;                      // xyz towards the sun or moon, w sky blend A to B
float4 _RadianSunColor;
float _RadianFrame;
float _RadianOvercast;                     // 0 clear to 1 storm
float4 _RadianFlash;                       // lightning: xyz direction, w brightness
float _RadianSpace;                        // 0 inside the air to 1 above it

float3 RadianHash3(float3 p)
{
    p = frac(p * float3(0.1031, 0.1030, 0.0973));
    p += dot(p, p.yxz + 33.33);
    return frac((p.xxy + p.yxx) * p.zyx);
}

float RadianNoise(float3 p)
{
    float3 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
    #define N(o) RadianHash3(i + o).x
    return lerp(lerp(lerp(N(float3(0,0,0)), N(float3(1,0,0)), f.x), lerp(N(float3(0,1,0)), N(float3(1,1,0)), f.x), f.y),
                lerp(lerp(N(float3(0,0,1)), N(float3(1,0,1)), f.x), lerp(N(float3(0,1,1)), N(float3(1,1,1)), f.x), f.y), f.z);
    #undef N
}

/// Space: stars, a faint purple nebula, and the edge of the Earth curving away below. A high lod asks for a blurred
/// answer, for haze and reflections, and skips everything fine.
float3 SpaceRadiance(float3 d, float lod)
{
    const float3 earth = float3(0, -0.9205, 0.3907);   // towards its middle; its rim is 58 degrees away
    float below = acos(clamp(dot(d, earth), -1, 1)) - 1.0123;   // radians outside the rim, negative on the disc
    float blur = 0.003 + 0.02 * lod;
    float disc = 1 - smoothstep(-blur, blur, below);
    float3 sky = float3(0.004, 0.005, 0.011);
    if (lod < 3)
    {
        float cloud = RadianNoise(d * 2.6 + 4) * RadianNoise(d * 6.1);
        sky += float3(0.10, 0.03, 0.15) * cloud * cloud + float3(0.02, 0.035, 0.08) * RadianNoise(d * 3.3 + 9) * 0.4;
        // One star at most in each small block of directions.
        float3 p = d * 105, cell = floor(p), h = RadianHash3(cell);
        float3 star = normalize(cell + 0.3 + 0.4 * RadianHash3(cell + 7.7)) * 105;
        float size = 0.11 + 0.13 * h.z * h.z;
        sky += step(0.90, h.x) * (0.25 + 5 * pow(h.y, 6)) * lerp(float3(0.65, 0.8, 1), float3(1, 0.85, 0.7), h.z) * saturate(1.4 - length(p - star) / size);
    }
    // Day on the side of the sun, night on the other, with cloud over the sea.
    float day = saturate(0.55 + 0.9 * d.x);
    float3 ground = float3(0.012, 0.05, 0.13);
    if (lod < 3)
    {
        float3 q = d * float3(5, 13, 5);
        float c = RadianNoise(q * 1.7 + 3) * 0.55 + RadianNoise(q * 4.3) * 0.3 + RadianNoise(q * 9.7) * 0.15;
        ground += float3(0.20, 0.23, 0.27) * smoothstep(0.5, 0.78, c);
    }
    ground *= lerp(0.12, 0.85, day) * lerp(0.45, 1, exp(below * 5));
    float3 c = lerp(sky, ground, disc);
    // The thin bright line of air.
    float rim = exp(-abs(below) / (0.009 + blur * 0.5)) * 0.9 + exp(-max(below, 0) / 0.05) * (1 - disc) * 0.30 + exp(min(below, 0) / 0.10) * disc * 0.28;
    return c + rim * lerp(float3(0.10, 0.22, 0.75), float3(0.34, 0.70, 1.35), day);
}

float3 SkyRadiance(float3 d, float lod)
{
    // Below the horizon these images are a mirror of the sky, which reads as open water, so blur it into plain
    // haze. The blur eases in just above the horizon and is the same for sky and distant ground: no seam.
    float sharp = lod;
    lod = max(lod, d.y < 0 ? 5 + 2 * saturate(-d.y * 12) : 5 * saturate(1 - d.y * 20));
    // The centre of the lat-long image faces +Z.
    float2 uv = float2(atan2(d.x, d.z) * INV_TWO_PI + 0.5, asin(clamp(d.y, -1, 1)) * INV_PI + 0.5);
    float3 a = min(SAMPLE_TEXTURE2D_LOD(_RadianSkyA, sampler_RadianSkyA, float2(uv.x + _RadianSkyTintA.w, uv.y), lod).rgb, 60) * _RadianSkyTintA.rgb;
    float3 b = min(SAMPLE_TEXTURE2D_LOD(_RadianSkyB, sampler_RadianSkyB, float2(uv.x + _RadianSkyTintB.w, uv.y), lod).rgb, 60) * _RadianSkyTintB.rgb;
    float3 sky = lerp(a, b, _RadianSunDir.w);
    // Storm cloud greys and dims the sky. SkyLighting does much the same to the diffuse light.
    sky = lerp(sky, dot(sky, float3(0.2126, 0.7152, 0.0722)) * float3(0.36, 0.41, 0.52), _RadianOvercast * 0.88);
    if (_RadianSpace > 0) sky = lerp(sky, SpaceRadiance(d, sharp), _RadianSpace);
    return sky + _RadianFlash.w * float3(0.62, 0.74, 1) * (0.10 + 0.9 * pow(saturate(dot(d, _RadianFlash.xyz)), 5));
}

/// Cheap diffuse sky light for things that have no light probe data, such as lettering and particles.
float3 SkyIrradiance(float3 n) { return SkyRadiance(n, 9); }

float AirDensity(float y) { return _RadianAir.x * exp(-max(y, 0) / _RadianAir.y) + _RadianAir.z; }

/// Fraction of light that survives the trip from the camera, through haze that thins out with height.
float AirTransmittance(float3 from, float3 to)
{
    float3 ray = to - from;
    float t = length(ray);
    float3 d = ray / max(t, 1e-4);
    from += d * min(_RadianAir.w, t);
    t = max(0, t - _RadianAir.w);
    float y0 = max(from.y, 0), y1 = max(to.y, 0), dy = y1 - y0;
    float mean = abs(dy) < 0.05 ? exp(-y0 / _RadianAir.y) : (exp(-y0 / _RadianAir.y) - exp(-y1 / _RadianAir.y)) * _RadianAir.y / dy;
    // Nothing survives to the edge of the ground, so it can never show as a line.
    float clear = exp(-(_RadianAir.x * mean + _RadianAir.z) * t) * (1 - smoothstep(60, 215, t));
    return lerp(clear, 1, _RadianSpace);
}

float3 ApplyAir(float3 color, float3 camera, float3 position)
{
    return lerp(SkyRadiance(normalize(position - camera), 5), color, AirTransmittance(camera, position));
}

/// Interleaved gradient noise that moves every frame; temporal anti-aliasing averages it away.
float FrameNoise(float2 pixel)
{
    pixel += 5.588238 * fmod(_RadianFrame, 64);
    return frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715))));
}
#endif
