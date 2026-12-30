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

            #define WAKES 32
            #define WAKE_SECONDS 1.6 // 갈라졌다 다시 덮일 때까지
            #define WAKE_SPREAD 3.6 // 쐐기 한쪽이 벌어지는 속도 (m/s). 클수록 넓은 V
            #define WAKE_CLEAR 0.6 // 쐐기 안이 가장 많이 걷힌 정도
            float4 _FogWakeFrom[WAKES], _FogWakeTo[WAKES]; // FogWake.cs: 지나온 선분의 양 끝(xz)과 시각. From.w 1 = 쓰는 칸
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

                // 지나간 자리: 발밑을 꼭짓점으로 벌어지는 쐐기. 밀린 안개는 두 변에 옅게 쌓이고, 오래될수록 변이 풀어짐
                float edge = 1e3, total = 0.0, wakeAge = 0.0; // edge: 쐐기 변까지의 거리 (안쪽 음수)
                float2 push = 0.0;
                for (int w = 0; w < WAKES; w++)
                {
                    float2 from = _FogWakeFrom[w].xy, path = _FogWakeTo[w].xy - from, away = surface.xz - from;
                    float along = saturate(dot(away, path) / max(dot(path, path), 1e-4));
                    float seconds = _Time.y - lerp(_FogWakeFrom[w].z, _FogWakeTo[w].z, along);
                    if (_FogWakeFrom[w].w <= 0.0 || seconds < 0.0 || seconds >= WAKE_SECONDS) continue;
                    away -= path * along;
                    float far = length(away), gap = far - 0.25 - WAKE_SPREAD * seconds;
                    float weight = exp(-3.0 * min(gap, 20.0)); // 가까운 선분 위주로 섞음: 방향을 틀 때 이음매가 보이지 않게
                    edge = min(edge, gap);
                    total += weight;
                    wakeAge += weight * seconds / WAKE_SECONDS;
                    push += weight * away / max(far, 0.01);
                }
                wakeAge = total > 0.0 ? wakeAge / total : 1.0;
                push = total > 0.0 ? push / total : 0.0;
                float fade = smoothstep(0.0, 1.0, 1.0 - wakeAge), soft = lerp(0.4, 2.0, wakeAge);
                float open = (1.0 - smoothstep(-soft, 0.5 * soft, edge)) * fade;
                float rim = 0.6 * smoothstep(-soft, 0.5 * soft, edge) * (1.0 - smoothstep(0.5 * soft, 0.5 * soft + 1.8, edge)) * fade * smoothstep(0.0, 0.2, wakeAge); // 꼭짓점 앞에는 쌓이지 않음
                push *= exp(-0.7 * abs(edge)) * fade;

                // 안개 전체가 한쪽으로 천천히 흐르고 (_Drift), 잔결은 조금 더 빨라 흐르는 동안 모양이 바뀜
                float2 p = (input.positionWS.xz - push * 1.2) * _Scale;
                float t = _Time.y * _Drift * _Scale;
                float2 wind = float2(0.86, 0.5) * t;
                p += 0.3 * float2(sin(1.7 * p.y + 0.8 * t), cos(1.5 * p.x - 0.7 * t));
                float big = Noise(p - wind);
                float mid = Noise(2.3 * (p - 1.3 * wind) + big * 1.5);
                float fine = Noise(5.1 * (p - 1.7 * wind) + mid * 2.0);
                float puff = 0.55 * big + 0.3 * mid + 0.15 * fine;
                float amount = lerp(1.0, lerp(0.45, 1.3, puff), _Puffiness);
                amount *= 1.0 + rim;
                float haze = saturate(smoothstep(0.35, 0.85, puff) * _Puffiness + 0.7 * rim);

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
                opacity *= 1.0 - WAKE_CLEAR * open * lerp(1.0, 0.75, puff);
                float clear = lerp(0.9, 0.25, smoothstep(_Height * 0.7, _Height * 0.92, below)); // 바닥보다 솟은 몸은 거의 걷고, 바닥은 조금만
                for (int i = 0; i < 2; i++)
                    opacity *= 1.0 - clear * _FogGaps[i].w * (1.0 - smoothstep(1.4, 3.2, distance(surface.xz, _FogGaps[i].xz)));
                return half4(lerp(_Color.rgb, _HazeColor.rgb, haze) + glow * _LightGlow, opacity);
            }
            ENDHLSL
        }
    }
}
