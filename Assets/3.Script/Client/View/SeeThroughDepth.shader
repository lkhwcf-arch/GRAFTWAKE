// SeeThrough가 반투명하게 바꾼 물체의 깊이만 먼저 그립니다. 색은 쓰지 않습니다.
Shader "GW/See Through Depth"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-1" }
        Pass
        {
            ColorMask 0
            ZWrite On

            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float4 Vertex(Attributes input) : SV_POSITION
            {
                UNITY_SETUP_INSTANCE_ID(input);
                return GetVertexPositionInputs(input.positionOS.xyz).positionCS;
            }

            half4 Fragment() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
