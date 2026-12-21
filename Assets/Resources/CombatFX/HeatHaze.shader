// 심연 위로 떠다니는 열기. 화면 왜곡 없이 아주 옅은 더하기 빛만 그립니다 (화면 복사 없음).
// 심연의 안개(AbyssMist)처럼 넓은 평면 하나에 씁니다: 뒤 표면이 평면 바로 아래(바닥)면 안 보이고, 깊이 떨어져 있을수록(심연) 보입니다.
Shader "GRAFTWAKE/Heat Haze"
{
    Properties
    {
        _HazeColor ("Heat", Color) = (1, 0.38, 0.12, 1)
        _Strength ("Strength", Range(0, 0.5)) = 0.11
        _FadeDepth ("Depth to full (m)", Range(0.2, 8)) = 2.5
        _Drift ("Drift (m/s)", Range(0, 2)) = 0.45
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-90" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            ZWrite Off
            Cull Off
            Blend SrcAlpha One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _HazeColor;
                float _Strength, _FadeDepth, _Drift;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            Varyings Vert(float3 positionOS : POSITION)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(positionOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                return output;
            }

            float HashCell(float2 cell)
            {
                float3 h = frac(cell.xyx * float3(0.1031, 0.1030, 0.0973));
                h += dot(h, h.yzx + 33.33);
                return frac((h.x + h.y) * h.z);
            }

            float Noise(float2 p)
            {
                float2 cell = floor(p);
                float2 w = smoothstep(0.0, 1.0, frac(p));
                return lerp(lerp(HashCell(cell), HashCell(cell + float2(1,0)), w.x),
                            lerp(HashCell(cell + float2(0,1)), HashCell(cell + 1), w.x), w.y);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float depth = SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
                #endif
                float below = input.positionWS.y - ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP).y;
                float2 p = input.positionWS.xz;
                float t = _Time.y * _Drift;
                // 한쪽으로 흐르는 가는 물결 + 느린 덩어리. 두 겹을 곱해 군데군데만 일렁임
                float warp = Noise(p * 0.21 + float2(t * 0.3, -t * 0.17));
                float ripple = Noise(p * float2(0.9, 2.6) + float2(t, warp * 3.0));
                float body = smoothstep(0.35, 0.85, Noise(p * 0.07 - t * 0.05) * 0.7 + warp * 0.3);
                float shimmer = body * smoothstep(0.45, 1.0, ripple);
                float alpha = shimmer * _Strength * saturate(below / _FadeDepth);
                return half4(_HazeColor.rgb, alpha);
            }
            ENDHLSL
        }
    }
}
