Shader "GRAFTWAKE/AshBody"
{
 SubShader
 {
  Tags { "Queue"="AlphaTest" "RenderType"="TransparentCutout" "DisableBatching"="True" }
  CGINCLUDE
   #pragma target 3.0
   #include "UnityCG.cginc"
   float4 _GWOrigin, _GWPush;
   float4x4 _GWUndo; // 지금 자세 -> 죽은 자세: 쓰러지는 동안 무늬가 몸에 붙어 있게
   float _GWT;
   sampler2D _GWBase;
   struct O {float4 pos:SV_POSITION;float3 q:TEXCOORD0;float3 n:TEXCOORD1;float2 uv:TEXCOORD2;};
   O vert(float4 vertex:POSITION,float3 n:NORMAL,float2 uv:TEXCOORD0){
    O o;
    float3 p=mul(unity_ObjectToWorld,vertex).xyz;
    o.q=(mul(_GWUndo,float4(p,1)).xyz-_GWOrigin.xyz)*_GWOrigin.w;
    o.uv=uv;
    o.n=UnityObjectToWorldNormal(n);
    o.pos=UnityWorldToClipPos(p);return o;
   }
   #include "GWAshField.cginc"
   float left(float3 p){ return gwTiming(p,gwField(p),_GWPush.xyz)-GW_FIRST-GW_SPAN*_GWT; }
   half4 fragDepth(O i):SV_Target { clip(left(i.q)); return 0; }
   half4 fragNormal(O i):SV_Target { clip(left(i.q)); return half4(normalize(i.n),0); }
   half4 frag(O i):SV_Target {
    float3 p=i.q;
    float f=gwField(p);
    float d=gwTiming(p,f,_GWPush.xyz)-GW_FIRST-GW_SPAN*_GWT;
    clip(d);
    float light=saturate(dot(i.n,float3(.42,.85,-.3))*.5+.5);
    float3 coal=float3(.017,.013,.016)+float3(.12,.087,.071)*light*f;
    float3 heat=lerp(float3(.30,.003,.007),float3(.74,.009,.022),1.-smoothstep(.0,.039,d));
    float glow=max(1.-smoothstep(.021,.096,d), (1.-smoothstep(.0,.23,_GWT))*(.18+.55*light));
    float3 skin=tex2D(_GWBase,i.uv).rgb*(.12+.38*light);
    float3 col=lerp(lerp(skin,coal,smoothstep(.05,.45,_GWT)),heat,glow); // 원래 몸 색에서 타들어 감
    #ifdef UNITY_COLORSPACE_GAMMA
    col=LinearToGammaSpace(col);
    #endif
    return half4(col,1);
   }
  ENDCG
  Pass
  {
   Cull Off ZWrite On
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   ENDCG
  }
  Pass // 깊이: 없으면 바닥 안개가 몸 위에 그려짐
  {
   Tags { "LightMode"="DepthOnly" }
   Cull Off ZWrite On ColorMask 0
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment fragDepth
   ENDCG
  }
  Pass // SSAO 용 깊이·법선
  {
   Tags { "LightMode"="DepthNormals" }
   Cull Off ZWrite On
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment fragNormal
   ENDCG
  }
  Pass // 그림자도 몸과 같이 흩어짐
  {
   Tags { "LightMode"="ShadowCaster" }
   Cull Off ZWrite On ColorMask 0
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment fragDepth
   ENDCG
  }
 }
}
