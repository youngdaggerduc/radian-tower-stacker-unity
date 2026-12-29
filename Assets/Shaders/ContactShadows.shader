Shader "Hidden/Radian/ContactShadows"
{
    // Stands in for URP's screen-space shadow resolve: the cascaded shadow map, then a short march through the
    // depth buffer towards the light. That picks up the small contacts a shadow map is too coarse to hold.
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "ContactShadows"
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma multi_compile _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma vertex Vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Include/RadianSky.hlsl"

            #define STEPS 14
            static const float Reach = 0.9, Thickness = 0.35;   // metres

            half4 frag (Varyings i) : SV_Target
            {
                float depth = LoadSceneDepth(i.positionCS.xy);
                if (depth == UNITY_RAW_FAR_CLIP_VALUE) return 1;
                float3 p = ComputeWorldSpacePosition(i.texcoord, depth, UNITY_MATRIX_I_VP);
                half shadow = MainLightRealtimeShadow(TransformWorldToShadowCoord(p));
                if (shadow < 0.01) return shadow;

                float eye = LinearEyeDepth(depth, _ZBufferParams);
                float bias = 0.012 + eye * 0.0011;
                float3 ray = _MainLightPosition.xyz * Reach;
                float jitter = FrameNoise(i.positionCS.xy);
                float4 c0 = TransformWorldToHClip(p), c1 = TransformWorldToHClip(p + ray);
                float hit = 0;
                for (int s = 0; s < STEPS; s++)
                {
                    float t = (s + 0.25 + jitter) / STEPS;
                    float4 c = lerp(c0, c1, t);
                    float2 uv = c.xy / c.w * 0.5 + 0.5;
                    #if UNITY_UV_STARTS_AT_TOP
                    uv.y = 1 - uv.y;
                    #endif
                    if (any(uv != saturate(uv))) break;
                    float gap = c.w - LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
                    if (gap > bias && gap < Thickness) { hit = 1 - t * t; break; }
                }
                // Contacts are sub-pixel by this distance; fade out rather than shimmer.
                hit *= saturate((75 - eye) / 25);
                return shadow * (1 - 0.85 * hit);
            }
            ENDHLSL
        }
    }
}
