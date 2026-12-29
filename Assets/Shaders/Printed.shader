Shader "Radian/Printed"
{
    // Lettering, logos and dust that sit in the world. They take the same sky, lights, shadows and haze as the
    // surface they are on, instead of the flat unlit look of a normal UI or sprite shader.
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _Emission ("Self-lit", Range(0, 4)) = 0
        _SoftDepth ("Fade near surfaces (m)", Range(0, 2)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "CanUseSpriteAtlas" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha ZWrite Off Cull Off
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
            half4 _Color, _TextureSampleAdd;
            half _Emission, _SoftDepth;
            struct A { float4 pos : POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; float3 w : TEXCOORD1; };
            V vert (A i)
            {
                V o;
                o.w = TransformObjectToWorld(i.pos.xyz);
                o.pos = TransformWorldToHClip(o.w);
                o.color = i.color * _Color;
                o.uv = i.uv;
                return o;
            }
            half4 frag (V i) : SV_Target
            {
                half4 c = (SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv) + _TextureSampleAdd) * i.color;
                clip(c.a - 0.004);
                float3 n = normalize(cross(ddy(i.w), ddx(i.w)));
                if (dot(n, _WorldSpaceCameraPos - i.w) < 0) n = -n;
                Light key = GetMainLight(TransformWorldToShadowCoord(i.w));
                float3 light = SkyIrradiance(n) + key.color * saturate(dot(n, key.direction)) * key.shadowAttenuation;
                #if defined(_ADDITIONAL_LIGHTS)
                InputData inputData = (InputData)0;
                inputData.positionWS = i.w;
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.pos);
                #if USE_CLUSTER_LIGHT_LOOP
                for (uint k = 0; k < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); k++)
                {
                    Light l = GetAdditionalPerObjectLight(k, i.w);
                    light += l.color * saturate(dot(n, l.direction));
                }
                #endif
                uint count = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(count)
                    Light l = GetAdditionalLight(lightIndex, i.w, half4(1, 1, 1, 1));
                    light += l.color * l.distanceAttenuation * l.shadowAttenuation * saturate(dot(n, l.direction));
                LIGHT_LOOP_END
                #endif
                if (_SoftDepth > 0)
                    c.a *= saturate((LinearEyeDepth(LoadSceneDepth(i.pos.xy), _ZBufferParams) - i.pos.w) / _SoftDepth);
                return half4(ApplyAir(c.rgb * (light + _Emission), _WorldSpaceCameraPos, i.w), c.a);
            }
            ENDHLSL
        }
    }
}
