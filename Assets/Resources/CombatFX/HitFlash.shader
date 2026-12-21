// 맞은 몸 위에 한 번 더 그리는 붉은 더하기 빛 (HitFlash 가 렌더러 재질 배열 끝에 잠깐 붙임). 몸 셰이더와 상관없이 어두운 피부에도 보입니다.
// 세기는 _FlashAmount (렌더러별 MaterialPropertyBlock). 몸 재질이 쓰지 않는 이름이라 원래 재질에는 영향 없음.
Shader "GRAFTWAKE/Hit Flash"
{
    Properties
    {
        _FlashColor ("Color", Color) = (1, 0.06, 0.03, 1)
        _FlashAmount ("Amount", Range(0, 2)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            ZWrite Off
            ZTest LEqual
            Blend One One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _FlashColor;
                half _FlashAmount;
            CBUFFER_END

            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float3 viewWS : TEXCOORD1; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewWS = GetWorldSpaceViewDir(positionWS);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // 전체를 붉게 + 윤곽을 더 밝게
                half rim = 1.0 - saturate(dot(normalize(input.normalWS), normalize(input.viewWS)));
                return half4(_FlashColor.rgb * _FlashAmount * (0.55 + 0.9 * rim * rim), 1);
            }
            ENDHLSL
        }
    }
}
