Shader "Hidden/Radian/Atmosphere"
{
    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
    #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
    #include "Include/RadianSky.hlsl"
    ENDHLSL
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off
        Pass
        {
            // Half resolution: light scattered towards the camera by haze in the beams, with real shadows in them.
            Name "Volumetric light"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment frag
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #define _ADDITIONAL_LIGHTS
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            float4 _RadianVolumetric;   // x steps, y light count, z strength, w furthest distance

            float Phase (float c) { const float g = 0.5; return (1 - g * g) / (4 * PI * pow(abs(1 + g * g - 2 * g * c), 1.5)); }

            half4 frag (Varyings i) : SV_Target
            {
                float depth = SampleSceneDepth(i.texcoord);
                float3 p = ComputeWorldSpacePosition(i.texcoord, depth, UNITY_MATRIX_I_VP), cam = _WorldSpaceCameraPos;
                float3 ray = p - cam;
                float len = length(ray);
                float3 d = ray / len;
                len = min(len, _RadianVolumetric.w);
                float begin = min(len, 6), stride = (len - begin) / _RadianVolumetric.x, jitter = FrameNoise(i.positionCS.xy);
                float3 sum = 0;
                [loop] for (int s = 0; s < (int)_RadianVolumetric.x; s++)
                {
                    float3 q = cam + d * (begin + (s + jitter) * stride);
                    float density = AirDensity(q.y) * stride;
                    [loop] for (int k = 0; k < (int)_RadianVolumetric.y; k++)
                    {
                        #if USE_STRUCTURED_BUFFER_FOR_LIGHT_DATA
                        if (_AdditionalLightsBuffer[k].position.w == 0) continue;
                        #else
                        if (_AdditionalLightsPosition[k].w == 0) continue;
                        #endif
                        Light l = GetAdditionalPerObjectLight(k, q);
                        float a = min(l.distanceAttenuation, 0.03);
                        if (a <= 1e-5) continue;
                        a *= AdditionalLightRealtimeShadow(k, q, l.direction);
                        sum += l.color * a * density * Phase(dot(l.direction, d));
                    }
                }
                return half4(sum * _RadianVolumetric.z, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "Haze"
            Blend One SrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment frag
            TEXTURE2D_X(_RadianBeams);
            float4 _RadianBeams_TexelSize;
            float _RadianBeamsOn;
            half4 frag (Varyings i) : SV_Target
            {
                float depth = LoadSceneDepth(i.positionCS.xy);
                float3 light = 0;
                if (_RadianBeamsOn > 0.5)
                {
                    // Four taps on the half-resolution buffer, favouring those at this pixel's depth.
                    float eye = LinearEyeDepth(depth, _ZBufferParams), total = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        float2 uv = i.texcoord + (float2(k & 1, k >> 1) - 0.5) * 2 * _ScreenSize.zw * 1.5;
                        float w = 1 / (0.05 + abs(LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams) - eye));
                        light += SAMPLE_TEXTURE2D_X_LOD(_RadianBeams, sampler_LinearClamp, uv, 0).rgb * w; total += w;
                    }
                    light /= total;
                }
                if (depth == UNITY_RAW_FAR_CLIP_VALUE) return half4(light, 1);
                float3 p = ComputeWorldSpacePosition(i.texcoord, depth, UNITY_MATRIX_I_VP);
                float t = AirTransmittance(_WorldSpaceCameraPos, p);
                return half4(SkyRadiance(normalize(p - _WorldSpaceCameraPos), 5) * (1 - t) + light, t);
            }
            ENDHLSL
        }
    }
}
