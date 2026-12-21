Shader "GRAFTWAKE/Abyss Mist"
{
    Properties
    {
        _DeepColor ("Abyss", Color) = (0.031, 0.02, 0.043, 1)
        _MistColor ("Ember mist", Color) = (0.24, 0.066, 0.085, 1)
        _FadeDepth ("Depth to opaque (m)", Range(0.5, 16)) = 9
        _Drift ("Drift (m/s)", Range(0, 1)) = 0.19
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-100" "RenderType"="Transparent" }
        Pass
        {
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _DeepColor, _MistColor;
                float _FadeDepth, _Drift;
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

            float MistNoise(float2 p)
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
                float surfaceY = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP).y;
                float below = input.positionWS.y - surfaceY;
                float2 p = input.positionWS.xz;
                float t = _Time.y * _Drift;
                float swirl = MistNoise(p * 0.13 + float2(t, -t) * 0.1);
                float mist = MistNoise(p * float2(0.16, 0.29) + swirl + float2(-t, t * 0.4) * 0.2);
                float wisps = MistNoise(p * float2(0.45, 0.7) + mist * 2.0 - t * 0.3);
                float glow = smoothstep(0.2, 0.95, 0.5 * swirl + 0.35 * mist + 0.15 * wisps);
                float opacity = smoothstep(0.0, _FadeDepth, below * (1.0 + 0.15 * glow));
                return half4(lerp(_DeepColor.rgb, _MistColor.rgb, glow * glow), opacity);
            }
            ENDHLSL
        }
    }
}
