Shader "GRAFTWAKE/AshDust"
{
 Properties {
  _MistOpacity ("Blood mist opacity",Range(0,1))=.44
  _MistScale ("Blood mist scale",Range(.5,1.5))=1
 }
 SubShader
 {
  Tags { "Queue"="Transparent" "RenderType"="Transparent" "DisableBatching"="True" }
  Pass
  {
   Cull Off ZWrite Off Blend One OneMinusSrcAlpha
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma target 3.0
   #include "UnityCG.cginc"
   #include "GWAshField.cginc"
   float4 _GWOrigin, _GWPush;
   float4x4 _GWPath[GW_STEPS]; // 죽은 자세 -> 그 단계의 자세: 입자가 쓰러지는 몸에서 나오게
   float _GWAge, _MistOpacity, _MistScale;
   struct V {float4 v:POSITION;float2 uv:TEXCOORD0;float4 motion:TEXCOORD1;float4 data:TEXCOORD2;};
   struct O {float4 pos:SV_POSITION;float2 uv:TEXCOORD0;float4 info:TEXCOORD1;};
   O vert(V v){
    O o;
    float3 q=(v.v.xyz-_GWOrigin.xyz)*_GWOrigin.w;
    float birth=saturate((gwTiming(q,gwField(q),_GWPush.xyz)-GW_FIRST)/GW_SPAN);
    float t=_GWAge-birth*v.motion.w, f=saturate(t/v.data.x);
    float kind=v.data.z, seed=v.data.w, phase=seed*62.83;
    float mist=step(1.5,kind), soot=1-step(.5,kind);
    float drag=2.4+mist*2.6;
    float decay=exp(-drag*t);
    float3 wind=float3(sin(phase+11*t),.65,cos(phase+9*t))*(1-mist*.88);
    float3 g=float3(0,-(1.2+mist*2.4),0);
    float3 world=mul(_GWPath[(int)(birth*(GW_STEPS-1))],float4(v.v.xyz,1)).xyz+v.motion.xyz*((1-decay)/drag)+wind*t*.55+g*t*t*.5;
    float3 view=mul(UNITY_MATRIX_V,float4(world,1)).xyz;
    float2 vel=mul((float3x3)UNITY_MATRIX_V,v.motion.xyz*decay+g*t+wind*.55).xy;
    float theta=phase+t*(seed-.5)*22;
    float2 axis=float2(cos(theta),sin(theta));
    if(mist>.5 && length(vel)>.02) axis=normalize(vel);
    float w=v.data.y*(1-.56*f+soot*f*1.28);
    if(mist>.5) w=v.data.y*_MistScale*(.14+.86*smoothstep(0.,.63,f)+.23*f);
    float halfLen=w*(mist>.5 ? 1.46-.36*f : 1.3);
    float halfWidth=w*(mist>.5 ? .85+.31*f : .42+soot*.5);
    view.xy+=axis*(halfLen*v.uv.x)+float2(-axis.y,axis.x)*halfWidth*v.uv.y;
    o.pos=mul(UNITY_MATRIX_P,float4(view,1));
    if(t<0 || f>=1) o.pos=float4(2,2,2,1);
    o.uv=v.uv; o.info=float4(f,kind,phase,seed);
    return o;
   }
   float hash21(float2 p){
    float3 q=frac(p.xyx*float3(.1031,.103,.0973));q+=dot(q,q.yzx+33.33);return frac((q.x+q.y)*q.z);
   }
   float n2(float2 p){
    float2 a=floor(p),b=frac(p);b=b*b*(3-2*b);
    return lerp(lerp(hash21(a),hash21(a+float2(1,0)),b.x),lerp(hash21(a+float2(0,1)),hash21(a+1),b.x),b.y);
   }
   half4 frag(O i):SV_Target{
    float2 p=i.uv;
    float f=i.info.x, phase=i.info.z, seed=i.info.w;
    float fade=1-smoothstep(.36,1.,f);
    float3 rgb; float alpha;
    if(i.info.y>1.5){
     float a=n2(p*float2(2,2.8)+phase+f*float2(-1,.48));
     float b=n2(p*float2(5,7)+phase+1.7*a);
     float fine=hash21(p*float2(86,67)+float2(phase,-phase));
     float n=.43*a+.29*b+.16*fine+.12;
     float width=.79+.22*p.x;
     float env=1-smoothstep(.01,.99,p.x*p.x+p.y*p.y/(width*width));
     alpha=_MistOpacity*env*smoothstep(.16+.29*f,.78+.13*f,n)*smoothstep(0.,.115,f)*(1.-smoothstep(.29,.97,f));
     float3 tint=float3(85,3,14)+smoothstep(.2,.78,n)*float3(131,10,14)*(1.-.51*f);
     rgb=GammaToLinearSpace(tint/255.)*alpha;
    } else {
     float a=n2(p*3+phase+f*.8);
     float b=n2(p*8-phase+2*a);
     float edge=dot(p,p)+(.5-a)*.81+(.5-b)*.34;
     if(i.info.y<.5){
      alpha=(1-smoothstep(.02,.93,edge))*(.08+.27*b)*fade*smoothstep(0.,.15,f);
      rgb=float3(.013,.01,.014)*alpha;
     } else {
      alpha=(1-smoothstep(.42,.86,edge))*fade;
      float light=.009+.063*seed*b;
      rgb=(light*float3(1,.91,.84)+float3(.065,.004,.006)*smoothstep(.54,.94,a*b+.22*seed)*(1-smoothstep(.02,.56,f)))*alpha;
     }
    }
    #ifdef UNITY_COLORSPACE_GAMMA
    rgb=LinearToGammaSpace(rgb/max(.001,alpha))*alpha;
    #endif
    return half4(rgb,alpha);
   }
   ENDCG
  }
 }
}
