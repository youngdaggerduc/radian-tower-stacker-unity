Shader "Hidden/Radian/ScreenSpaceReflections"
{
    // Traces the depth buffer along each mirror direction and swaps the reflection-probe term for what is really
    // there, weighted by the same BRDF the lighting pass used. Rougher surfaces read blurrier mips of the scene.
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "Trace"
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment frag
            #define _GBUFFER_NORMALS_OCT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/ImageBasedLighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Include/RadianSky.hlsl"
            TEXTURE2D_X(_RadianG0); TEXTURE2D_X(_RadianG1); TEXTURE2D_X(_RadianG2);
            float _RadianSsrSteps;
            static const float Reach = 45, Thickness = 0.6;

            float3 Normal (half4 g) { return normalize(UnpackNormalOctQuadEncode(Unpack888ToFloat2(g.xyz) * 2 - 1)); }
            float2 ClipToUv (float4 c)
            {
                float2 uv = c.xy / c.w * 0.5 + 0.5;
                #if UNITY_UV_STARTS_AT_TOP
                uv.y = 1 - uv.y;
                #endif
                return uv;
            }

            half4 frag (Varyings i) : SV_Target
            {
                uint2 px = i.positionCS.xy;
                float depth = LoadSceneDepth(px);
                if (depth == UNITY_RAW_FAR_CLIP_VALUE) discard;
                half4 g2 = LOAD_TEXTURE2D_X(_RadianG2, px);
                half rough = 1 - g2.a;
                half reach = smoothstep(0.62, 0.42, rough);
                if (reach <= 0) discard;

                float3 p = ComputeWorldSpacePosition(i.texcoord, depth, UNITY_MATRIX_I_VP);
                float3 n = Normal(g2), v = normalize(_WorldSpaceCameraPos - p);
                float3 r = reflect(-v, n);
                float eye = LinearEyeDepth(depth, _ZBufferParams);
                // Stop short of the camera plane when the ray comes back towards the viewer.
                float towards = -dot(r, -UNITY_MATRIX_V[2].xyz);
                float len = towards > 0.001 ? min(Reach, (eye - 0.6) / towards * 0.95) : Reach;
                float3 start = p + n * (0.02 + eye * 0.0012);
                float4 c0 = TransformWorldToHClip(start), c1 = TransformWorldToHClip(start + r * len);
                // Device depth is linear across the screen, so the march is a straight line in (uv, depth).
                float3 a = float3(ClipToUv(c0), c0.z / c0.w), b = float3(ClipToUv(c1), c1.z / c1.w);
                float3 span = b - a;
                float2 toEdge = (step(0, span.xy) - a.xy) / (abs(span.xy) < 1e-5 ? 1e-5 : span.xy);
                span *= min(1, min(toEdge.x, toEdge.y));
                int steps = (int)_RadianSsrSteps;
                float jitter = FrameNoise(px), hit = 0, last = 0;
                [loop] for (int s = 0; s < steps; s++)
                {
                    // Finer steps close to the surface, where contact reflections need them.
                    float t = (s + 0.2 + 0.8 * jitter) / steps; t *= t;
                    float3 q = a + span * t;
                    float ray = LinearEyeDepth(q.z, _ZBufferParams), scene = LinearEyeDepth(SampleSceneDepth(q.xy), _ZBufferParams);
                    float before = LinearEyeDepth(a.z + span.z * last, _ZBufferParams);
                    if (ray > scene && ray - scene < Thickness + abs(ray - before)) { hit = t; break; }
                    last = t;
                }
                if (hit <= 0) discard;
                float lo = last, hi = hit;
                for (int k = 0; k < 5; k++)
                {
                    float m = (lo + hi) * 0.5;
                    float3 q = a + span * m;
                    if (LinearEyeDepth(q.z, _ZBufferParams) > LinearEyeDepth(SampleSceneDepth(q.xy), _ZBufferParams)) hi = m; else lo = m;
                }
                float3 at = a + span * hi;
                float sceneDepth = SampleSceneDepth(at.xy);
                if (sceneDepth == UNITY_RAW_FAR_CLIP_VALUE || abs(LinearEyeDepth(at.z, _ZBufferParams) - LinearEyeDepth(sceneDepth, _ZBufferParams)) > Thickness) discard;
                float3 hitN = Normal(SAMPLE_TEXTURE2D_X_LOD(_RadianG2, sampler_PointClamp, at.xy, 0));
                float3 hitP = ComputeWorldSpacePosition(at.xy, sceneDepth, UNITY_MATRIX_I_VP);
                float2 edge = smoothstep(0, 0.09, min(at.xy, 1 - at.xy));
                float confidence = edge.x * edge.y * reach * saturate((0.15 - dot(hitN, r)) * 5) * (1 - pow(saturate(distance(hitP, p) / Reach), 4));

                float cone = rough * rough * 0.55 * distance(hitP, p) / max(LinearEyeDepth(sceneDepth, _ZBufferParams), 0.1);
                float mip = clamp(log2(max(1, cone * _ScreenParams.y * UNITY_MATRIX_P._m11 * sign(UNITY_MATRIX_P._m11))), 0, 6);
                float3 traced = min(SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, at.xy, mip).rgb, 12);
                float3 probe = DecodeHDREnvironment(SAMPLE_TEXTURECUBE_LOD(_GlossyEnvironmentCubeMap, sampler_GlossyEnvironmentCubeMap, r, PerceptualRoughnessToMipmapLevel(rough)), _GlossyEnvironmentCubeMap_HDR);

                half4 g1 = LOAD_TEXTURE2D_X(_RadianG1, px);
                half3 f0 = lerp(0.04, LOAD_TEXTURE2D_X(_RadianG0, px).rgb, g1.r);
                half fresnel = Pow4(1 - saturate(dot(n, v)));
                half r2 = rough * rough;
                half3 brdf = lerp(f0, saturate(g2.a + lerp(0.04, 1, g1.r)), fresnel) / (r2 * r2 + 1);
                float3 scene = LOAD_TEXTURE2D_X_LOD(_BlitTexture, px, 0).rgb;
                return half4(max(0, scene + (traced - probe) * brdf * g1.a * confidence), 1);
            }
            ENDHLSL
        }
    }
}
