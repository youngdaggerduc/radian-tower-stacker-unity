Shader "Radian/Smoke"
{
    // Dust and smoke. The sheet stores which way each bit of a puff faces, so the sun, the
    // floodlights and the sky all shade it like a solid cloud, with some light passing through from behind.
    Properties
    {
        _MainTex ("Direction (RG), light (B), density (A)", 2D) = "white" {}
        _SoftDepth ("Fade near surfaces (m)", Range(0.01, 3)) = 0.25
        _Through ("Light passing through", Range(0, 1)) = 0.35
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Include/RadianSky.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            half _SoftDepth, _Through;
            struct A { float4 pos : POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; float3 w : TEXCOORD1; };
            V vert (A i)
            {
                V o;
                o.w = TransformObjectToWorld(i.pos.xyz);
                o.pos = TransformWorldToHClip(o.w);
                o.color = i.color;
                o.uv = i.uv;
                return o;
            }
            float Wrap (float3 n, float3 l) { float d = dot(n, l); return lerp(saturate(d * 0.6 + 0.4), saturate(-d), _Through * 0.5); }
            half4 frag (V i) : SV_Target
            {
                half4 t = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                // Ageing eats a puff away from its thin parts instead of fading it evenly.
                float a = smoothstep(0, 0.5, t.a - (1 - i.color.a) * 0.12) * i.color.a;
                a *= saturate((LinearEyeDepth(LoadSceneDepth(i.pos.xy), _ZBufferParams) - i.pos.w) / _SoftDepth);
                a *= saturate((i.pos.w - 1) / 4);   // never a wall of dust right in front of the camera
                clip(a - 0.003);

                // Directions along the sheet's u and v, from how the texture lies on screen; this follows particle spin.
                float3 dx = ddx(i.w), dy = ddy(i.w); float2 ux = ddx(i.uv), uy = ddy(i.uv);
                float det = ux.x * uy.y - ux.y * uy.x, s = det < 0 ? -1 : 1;
                float3 right = normalize((dx * uy.y - dy * ux.y) * s + 1e-9), up = normalize((dy * ux.x - dx * uy.x) * s + 1e-9);
                float3 view = normalize(_WorldSpaceCameraPos - i.w);
                float2 q = t.rg * 2 - 1;
                float3 n = normalize(right * q.x + up * q.y + view * sqrt(saturate(1 - dot(q, q))));

                Light key = GetMainLight(TransformWorldToShadowCoord(i.w));
                float3 light = SkyIrradiance(n) + key.color * Wrap(n, key.direction) * key.shadowAttenuation;
                #if defined(_ADDITIONAL_LIGHTS)
                InputData inputData = (InputData)0;
                inputData.positionWS = i.w;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.pos);
                #if USE_CLUSTER_LIGHT_LOOP
                for (uint k = 0; k < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); k++)
                {
                    Light l = GetAdditionalPerObjectLight(k, i.w);
                    light += l.color * Wrap(n, l.direction);
                }
                #endif
                uint count = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(count)
                    Light l = GetAdditionalLight(lightIndex, i.w, half4(1, 1, 1, 1));
                    light += l.color * min(l.distanceAttenuation, 0.05) * l.shadowAttenuation * Wrap(n, l.direction);
                LIGHT_LOOP_END
                #endif
                return half4(ApplyAir(i.color.rgb * light * t.b, _WorldSpaceCameraPos, i.w) * a, a);
            }
            ENDHLSL
        }
    }
}
