// 광폭화 단계에 따라 몸 윤곽을 밝히는 더하기 빛 (RageAura 가 렌더러 재질 배열 끝에 붙임). HitFlash.shader 와 같은 방식이고 윤곽 위주입니다.
// 세기는 _RageAmount (렌더러별 MaterialPropertyBlock). 몸 재질이 쓰지 않는 이름이라 원래 재질에는 영향 없음.
Shader "GRAFTWAKE/Rage Glow"
{
    Properties
    {
        _RageColor ("Color", Color) = (1, 0.06, 0.03, 1)
        _RageAmount ("Amount", Range(0, 2)) = 0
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
                half4 _RageColor;
                half _RageAmount;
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
                // 몸은 살짝, 윤곽은 밝게
                half rim = 1.0 - saturate(dot(normalize(input.normalWS), normalize(input.viewWS)));
                return half4(_RageColor.rgb * _RageAmount * (0.06 + 1.3 * rim * rim), 1);
            }
            ENDHLSL
        }
    }
}
