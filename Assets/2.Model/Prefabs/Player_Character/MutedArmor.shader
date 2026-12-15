Shader "GRAFTWAKE/MutedArmor" {
 Properties { _MainTex("Base Map",2D)="white"{} _Accent("Armor Accent",Float)=0 }
 SubShader { Pass {
 HLSLPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #include "UnityCG.cginc"
 sampler2D _MainTex;
 float _Accent;
 struct Input { float4 vertex:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0; };
 struct Varyings { float4 pos:SV_POSITION; float3 world:TEXCOORD0; float3 normal:TEXCOORD1; float2 uv:TEXCOORD2; };
 Varyings vert(Input v){
  Varyings o;
  o.pos=UnityObjectToClipPos(v.vertex);
  o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
  o.normal=UnityObjectToWorldNormal(v.normal);
  o.uv=v.uv;
  return o;
 }
 float4 frag(Varyings v):SV_Target{
  float3 color=tex2D(_MainTex,v.uv).rgb;
  float lightness=dot(color,float3(.2126,.7152,.0722));
  float helmet=smoothstep(1.70,1.78,v.world.y);
  float chest=smoothstep(1.29,1.42,v.world.y)*(1-smoothstep(1.67,1.72,v.world.y))*(1-smoothstep(.29,.39,abs(v.world.x-.98)));
  float metal=smoothstep(.026,.11,lightness);
  float amber=1-smoothstep(.045,.19,color.r-color.b);
  color=lerp(color,(.26+lightness*.72)*float3(1.0,.79,.52),saturate(max(helmet,chest)*metal*amber*_Accent));
  float3 n=normalize(v.normal);
  float key=saturate(dot(n,normalize(float3(-.45,.65,.75))));
  float fill=saturate(dot(n,normalize(float3(.7,.44,.5))));
  return float4(color*(.49+.8*key+.29*fill),1);
 }
 ENDHLSL
 } }
}

