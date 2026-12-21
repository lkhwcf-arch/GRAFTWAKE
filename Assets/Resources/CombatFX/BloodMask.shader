// 흑백 피 텍스처(흰 = 피)의 빨강 채널을 투명도로 써서 _Color 로 칠합니다. 바닥 피 자국(월드 사각형)과 화면 피(Graphics.DrawTexture) 둘 다 씁니다.
// 조명 없는 패스(SRPDefaultUnlit)라 URP 에서 그대로 그려집니다. 화면용은 _ZTest = 8(Always), _Edge = 1(가운데 비움).
Shader "GRAFTWAKE/Blood Mask"
{
    Properties
    {
        _MainTex ("Blood (R = amount)", 2D) = "black" {}
        _Color ("Color", Color) = (0.32, 0.01, 0.015, 0.9)
        _Edge ("Clear center", Range(0, 1)) = 0
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-50" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            ZWrite Off
            ZTest [_ZTest]
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half _Edge, _ZTest;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                output.color = input.color;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half amount = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv).r;
                // 화면용: 가운데(조준 영역)는 비우고, 가장자리 띠(부드러운 붉은 테두리) + 그 안쪽까지 번진 피 무늬
                float2 d = abs(frac(input.uv) - 0.5) * 2.0;
                half rim = smoothstep(0.55, 1.0, max(d.x, d.y));           // 사각 테두리 띠
                half reach = smoothstep(0.25, 0.75, length(d) * 0.75);     // 무늬는 가운데 25% 밖부터
                half screenAlpha = saturate(rim * 0.55 + amount * reach * 0.9);
                half alpha = lerp(amount, screenAlpha, _Edge) * _Color.a * input.color.a;
                half shade = lerp(0.65 + 0.35 * amount, 0.85 + 0.15 * amount, _Edge);
                return half4(_Color.rgb * input.color.rgb * shade, alpha);
            }
            ENDHLSL
        }
    }
}
