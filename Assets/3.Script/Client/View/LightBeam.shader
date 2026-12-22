Shader "GRAFTWAKE/Light Beam"
{
    // 스포트라이트 빛기둥 (원뿔 메시용, 더하기 합성). uv.y: 0 = 광원, 1 = 끝.
    // 가운데(시선과 마주 보는 면)는 진하고 윤곽 쪽은 옅어져 부피감이 나고, 바닥·캐릭터와 닿는 곳은 부드럽게 사라짐.
    Properties
    {
        _Color ("Color", Color) = (1, 0.35, 0.3, 1)
        _Intensity ("Intensity", Range(0, 2)) = 0.25
        _EdgeSoftness ("Edge softness", Range(0.1, 4)) = 1.2
        _EndFade ("Fade toward end", Range(0, 1)) = 0.5
        _DepthFade ("Soft contact (m)", Range(0.01, 3)) = 0.6
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            ZWrite Off
            Cull Off
            Blend One One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Intensity, _EdgeSoftness, _EndFade, _DepthFade;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float along : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.along = input.uv.y;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 view = normalize(GetWorldSpaceViewDir(input.positionWS));
                float facing = pow(saturate(abs(dot(normalize(input.normalWS), view))), _EdgeSoftness);
                float along = smoothstep(0.0, 0.08, input.along) * lerp(1.0, 1.0 - _EndFade, input.along);

                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float scene = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
                float self = LinearEyeDepth(input.positionCS.z, _ZBufferParams);
                float contact = saturate((scene - self) / _DepthFade);

                return half4(_Color.rgb * (_Intensity * facing * along * contact), 0);
            }
            ENDHLSL
        }
    }
}
