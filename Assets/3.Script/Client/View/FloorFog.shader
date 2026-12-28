Shader "GRAFTWAKE/Floor Fog"
{
    // 바닥 위에 깔리는 안개층. 판(이 머티리얼)을 바닥 위 _Height 높이에 두면
    // 판과 그 아래 표면 사이 두께(최대 _Height)만큼 안개가 쌓여 보임: 바닥·발은 짙고, 높은 곳은 맑음.
    Properties
    {
        _Color ("Fog", Color) = (0.07, 0.07, 0.08, 1)
        _HazeColor ("Haze (bright puffs)", Color) = (0.3, 0.29, 0.32, 1)
        _Height ("Layer height (m)", Range(0.1, 5)) = 1
        _Density ("Density", Range(0, 10)) = 2
        _MaxOpacity ("Max opacity", Range(0, 1)) = 0.8
        _Scale ("Puff size", Range(0.02, 1)) = 0.2
        _Drift ("Drift (m/s)", Range(0, 2)) = 0.35
        _AbyssOpacity ("Over abyss (x)", Range(0, 1)) = 0.35 // 바닥이 없는 곳(심연)은 옅게: 아래 Abyss Mist 가 보이도록
        _Puffiness ("Puff amount", Range(0, 1)) = 1 // 0: 결 없이 고른 안개
        _LightGlow ("Light glow", Range(0, 5)) = 1 // 스포트라이트 등 추가 조명이 안개를 비추는 세기
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-90" "RenderType"="Transparent" }
        Pass
        {
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color, _HazeColor;
                float _Height, _Density, _MaxOpacity, _Scale, _Drift, _AbyssOpacity, _Puffiness, _LightGlow;
            CBUFFER_END

            float4 _FogGaps[2]; // FogGap.cs: 누운 몸 자리(xyz)와 걷힌 정도(w)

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
                float3 surface = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
                float below = input.positionWS.y - surface.y;
                float thickness = clamp(below, 0.0, _Height); // 심연 위도 바닥과 같은 두께
                float abyss = lerp(1.0, _AbyssOpacity, smoothstep(_Height + 0.5, _Height + 3.0, below));

                float2 p = input.positionWS.xz * _Scale;
                float t = _Time.y * _Drift * _Scale;
                float big = Noise(p + float2(t, -0.6 * t));
                float mid = Noise(p * 2.3 + big * 1.5 + float2(-t, 0.8 * t));
                float fine = Noise(p * 5.1 + mid * 2.0 - 1.4 * t);
                float puff = 0.55 * big + 0.3 * mid + 0.15 * fine;
                float amount = lerp(1.0, lerp(0.45, 1.3, puff), _Puffiness);
                float haze = smoothstep(0.35, 0.85, puff) * _Puffiness;

                half3 glow = 0;
                #if defined(_ADDITIONAL_LIGHTS)
                    InputData inputData = (InputData)0; // LIGHT_LOOP_BEGIN(Forward+)이 읽음
                    inputData.normalizedScreenSpaceUV = uv;
                    inputData.positionWS = input.positionWS;
                    uint lightCount = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(lightCount)
                        Light light = GetAdditionalLight(lightIndex, input.positionWS);
                        glow += light.color * light.distanceAttenuation;
                    LIGHT_LOOP_END
                #endif

                float opacity = (1.0 - exp(-thickness * _Density * amount)) * _MaxOpacity * abyss;
                float clear = lerp(0.9, 0.25, smoothstep(_Height * 0.7, _Height * 0.92, below)); // 바닥보다 솟은 몸은 거의 걷고, 바닥은 조금만
                for (int i = 0; i < 2; i++)
                    opacity *= 1.0 - clear * _FogGaps[i].w * (1.0 - smoothstep(1.4, 3.2, distance(surface.xz, _FogGaps[i].xz)));
                return half4(lerp(_Color.rgb, _HazeColor.rgb, haze) + glow * _LightGlow, opacity);
            }
            ENDHLSL
        }
    }
}
