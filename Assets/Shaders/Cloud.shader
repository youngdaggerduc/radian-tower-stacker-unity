Shader "Radian/Cloud"
{
    // Soft cloud: opaque heart, wispy silhouette broken up by noise. Lit by the HDRI sky and the sun or moon behind it.
    Properties { _Opacity ("Opacity", Range(0, 1)) = 0.9 }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-50" "RenderType" = "Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha ZWrite Off Cull Back
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Include/RadianSky.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half _Opacity;
            CBUFFER_END
            struct A { float4 pos : POSITION; float3 n : NORMAL; };
            struct V { float4 pos : SV_POSITION; float3 n : TEXCOORD0; float3 w : TEXCOORD1; float3 o : TEXCOORD2; };

            float hash (float3 p) { p = frac(p * 0.3183099 + 0.1); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
            float noise (float3 p)
            {
                float3 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
                return lerp(lerp(lerp(hash(i), hash(i + float3(1,0,0)), f.x), lerp(hash(i + float3(0,1,0)), hash(i + float3(1,1,0)), f.x), f.y),
                            lerp(lerp(hash(i + float3(0,0,1)), hash(i + float3(1,0,1)), f.x), lerp(hash(i + float3(0,1,1)), hash(i + float3(1,1,1)), f.x), f.y), f.z);
            }
            V vert (A i)
            {
                V o;
                o.w = TransformObjectToWorld(i.pos.xyz);
                o.pos = TransformWorldToHClip(o.w);
                o.n = TransformObjectToWorldNormal(i.n);
                o.o = i.pos.xyz;
                return o;
            }
            half4 frag (V i) : SV_Target
            {
                float3 n = normalize(i.n), v = normalize(GetWorldSpaceViewDir(i.w)), l = _RadianSunDir.xyz;
                float puff = noise(i.o * 0.9) * 0.5 + noise(i.o * 2.3) * 0.3 + noise(i.o * 5.1) * 0.2;
                float facing = saturate(dot(n, v));
                float edge = facing + (puff - 0.5) * 0.8;
                half alpha = smoothstep(0.1, 0.9, edge) * _Opacity;
                float3 bent = normalize(n + (puff - 0.5) * 0.9);
                // Sky from all round, light wrapping through the body, and the bright rim of forward scatter.
                float wrap = saturate(dot(bent, l) * 0.6 + 0.4);
                float rim = pow(saturate(dot(-v, l)), 5) * saturate(1.15 - edge);
                float3 c = SkyIrradiance(bent) * lerp(0.55, 1.05, puff) + _RadianSunColor.rgb * (wrap * 0.32 + rim * 0.9);
                return half4(ApplyAir(c, _WorldSpaceCameraPos, i.w), alpha);
            }
            ENDHLSL
        }
    }
}
