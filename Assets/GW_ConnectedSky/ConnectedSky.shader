Shader "GRAFTWAKE/Connected Sky"
{
 Properties {
 _SkyA ("Panorama A", 2D) = "black" {}
 _SkyB ("Panorama B", 2D) = "black" {}
 _Mix ("Blend", Range(0,1)) = 0
 _Tint ("Color balance", Color) = (1,1,1,1)
 _Exposure ("Exposure", Range(0,2)) = 1
 [HideInInspector] _Travel ("Travel", Float) = 0
 [HideInInspector] _NextA ("Destination A", 2D) = "black" {}
 [HideInInspector] _NextB ("Destination B", 2D) = "black" {}
 [HideInInspector] _NextMix ("Destination Blend", Float) = 0
 [HideInInspector] _NextTint ("Destination Tint", Color) = (1,1,1,1)
 [HideInInspector] _NextExposure ("Destination Exposure", Float) = 1
 }
 SubShader {
 Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
 Cull Off ZWrite Off
 Pass {
 CGPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #include "UnityCG.cginc"
 sampler2D _SkyA, _SkyB;
 float _Mix, _Exposure;
 float4 _Tint, _NextTint;
 sampler2D _NextA, _NextB;
 float _Travel, _NextMix, _NextExposure;
 struct Varyings { float4 position : SV_POSITION; float3 direction : TEXCOORD0; };
 Varyings vert(float4 vertex : POSITION) {
 Varyings o;
 o.position = UnityObjectToClipPos(vertex);
 o.direction = vertex.xyz;
 return o;
 }
 half4 frag(Varyings i) : SV_Target {
 float3 d = normalize(i.direction);
 float2 uv = float2(0.5 - atan2(d.z,d.x) * 0.159154943, 0.5 + asin(clamp(d.y,-1,1)) * 0.318309886);
 float3 sky = lerp(tex2D(_SkyA,uv).rgb,tex2D(_SkyB,uv).rgb,_Mix)*_Tint.rgb*_Exposure;
 if (_Travel > 0) {
 float3 arrival = lerp(tex2D(_NextA,uv).rgb,tex2D(_NextB,uv).rgb,_NextMix)*_NextTint.rgb*_NextExposure;
 sky = lerp(sky,arrival,saturate(_Travel));
 }
 return half4(sky,1);
 }
 ENDCG
 }
 }
}
