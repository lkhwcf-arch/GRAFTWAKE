Shader "GRAFTWAKE/MutedArmor" {
 Properties { _MainTex("Base Map",2D)="white"{} _Accent("Armor Accent",Float)=0 }
 SubShader {
 Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }

 HLSLINCLUDE
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 CBUFFER_START(UnityPerMaterial)
 float4 _MainTex_ST;
 float _Accent;
 CBUFFER_END
 ENDHLSL

 Pass {
 Name "MutedArmor"
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
 struct Input { float4 vertex:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; };
 struct Varyings { float4 pos:SV_POSITION; float2 body:TEXCOORD0; float3 normal:TEXCOORD1; float2 uv:TEXCOORD2; };
 Varyings vert(Input v){
  Varyings o;
  float3 world=TransformObjectToWorld(v.vertex.xyz);
  o.pos=TransformWorldToHClip(world);
  // Accent masks follow the character: height above its origin and side offset along its X axis,
  // in object units (mesh is 0.994 tall, feet at the origin), so moving/turning/scaling keeps them on the armor.
  // shortcut: assumes the import keeps object scale = transform scale (Player.fbx Convert Units on); re-tune if the rig changes it.
  float3 axisX=UNITY_MATRIX_M._m00_m10_m20;
  float scale=length(axisX);
  float3 rel=world-UNITY_MATRIX_M._m03_m13_m23;
  o.body=float2(rel.y,dot(rel,axisX/scale))/scale;
  o.normal=TransformObjectToWorldNormal(v.normal);
  o.uv=v.uv;
  return o;
 }
 float4 frag(Varyings v):SV_Target{
  float3 color=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,v.uv).rgb;
  float lightness=dot(color,float3(.2126,.7152,.0722));
  // Same bands as the original world-space values (1.70/1.78, 1.29/1.42, 1.67/1.72, .29/.39) divided by the test scale 2.0123641.
  float helmet=smoothstep(.8448,.8845,v.body.x);
  float chest=smoothstep(.6410,.7056,v.body.x)*(1-smoothstep(.8299,.8547,v.body.x))*(1-smoothstep(.1441,.1938,abs(v.body.y)));
  float metal=smoothstep(.026,.11,lightness);
  float amber=1-smoothstep(.045,.19,color.r-color.b);
  color=lerp(color,(.26+lightness*.72)*float3(1.0,.79,.52),saturate(max(helmet,chest)*metal*amber*_Accent));
  float3 n=normalize(v.normal);
  float key=saturate(dot(n,normalize(float3(-.45,.65,.75))));
  float fill=saturate(dot(n,normalize(float3(.7,.44,.5))));
  return float4(color*(.49+.8*key+.29*fill),1);
 }
 ENDHLSL
 }

 Pass {
 Name "ShadowCaster"
 Tags { "LightMode"="ShadowCaster" }
 ZWrite On ZTest LEqual ColorMask 0
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
 float3 _LightDirection;
 float3 _LightPosition;
 struct Input { float4 vertex:POSITION; float3 normal:NORMAL; };
 float4 vert(Input v):SV_POSITION{
  float3 world=TransformObjectToWorld(v.vertex.xyz);
  float3 normal=TransformObjectToWorldNormal(v.normal);
 #if _CASTING_PUNCTUAL_LIGHT_SHADOW
  float3 light=normalize(_LightPosition-world);
 #else
  float3 light=_LightDirection;
 #endif
  return ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(world,normal,light)));
 }
 half4 frag():SV_Target{ return 0; }
 ENDHLSL
 }

 Pass {
 Name "DepthOnly"
 Tags { "LightMode"="DepthOnly" }
 ZWrite On ColorMask R
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 float4 vert(float4 vertex:POSITION):SV_POSITION{ return TransformObjectToHClip(vertex.xyz); }
 half frag():SV_Target{ return 0; }
 ENDHLSL
 }

 Pass {
 Name "DepthNormals"
 Tags { "LightMode"="DepthNormals" }
 ZWrite On
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
 struct Input { float4 vertex:POSITION; float3 normal:NORMAL; };
 struct Varyings { float4 pos:SV_POSITION; float3 normal:TEXCOORD0; };
 Varyings vert(Input v){
  Varyings o;
  o.pos=TransformObjectToHClip(v.vertex.xyz);
  o.normal=TransformObjectToWorldNormal(v.normal);
  return o;
 }
 half4 frag(Varyings v):SV_Target{
 #if defined(_GBUFFER_NORMALS_OCT)
  float2 oct=saturate(PackNormalOctQuadEncode(normalize(v.normal))*.5+.5);
  return half4(PackFloat2To888(oct),0);
 #else
  return half4(NormalizeNormalPerPixel(v.normal),0);
 #endif
 }
 ENDHLSL
 }
 }
}
