Shader "Radian/HdriSky"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Include/RadianSky.hlsl"
            struct V { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };
            V vert (float4 v : POSITION) { V o; o.pos = TransformObjectToHClip(v.xyz); o.dir = v.xyz; return o; }
            float4 frag (V i) : SV_Target
            {
                float3 d = normalize(i.dir);
                // Match the mip to the pixel footprint, so small reflection captures don't alias on stars.
                float lod = max(0, log2(length(fwidth(d)) * 4096 * INV_TWO_PI));
                return float4(SkyRadiance(d, lod), 1);
            }
            ENDHLSL
        }
    }
}
