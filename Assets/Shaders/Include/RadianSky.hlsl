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

float3 SkyRadiance(float3 d, float lod)
{
    // Below the horizon these images are a mirror of the sky, which reads as open water, so blur it into plain
    // haze. The blur eases in just above the horizon and is the same for sky and distant ground: no seam.
    lod = max(lod, d.y < 0 ? 5 + 2 * saturate(-d.y * 12) : 5 * saturate(1 - d.y * 20));
    // The centre of the lat-long image faces +Z.
    float2 uv = float2(atan2(d.x, d.z) * INV_TWO_PI + 0.5, asin(clamp(d.y, -1, 1)) * INV_PI + 0.5);
    float3 a = min(SAMPLE_TEXTURE2D_LOD(_RadianSkyA, sampler_RadianSkyA, float2(uv.x + _RadianSkyTintA.w, uv.y), lod).rgb, 60) * _RadianSkyTintA.rgb;
    float3 b = min(SAMPLE_TEXTURE2D_LOD(_RadianSkyB, sampler_RadianSkyB, float2(uv.x + _RadianSkyTintB.w, uv.y), lod).rgb, 60) * _RadianSkyTintB.rgb;
    float3 sky = lerp(a, b, _RadianSunDir.w);
    // Storm cloud greys and dims the sky. SkyLighting does much the same to the diffuse light.
    sky = lerp(sky, dot(sky, float3(0.2126, 0.7152, 0.0722)) * float3(0.36, 0.41, 0.52), _RadianOvercast * 0.88);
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
    return exp(-(_RadianAir.x * mean + _RadianAir.z) * t) * (1 - smoothstep(60, 215, t));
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
