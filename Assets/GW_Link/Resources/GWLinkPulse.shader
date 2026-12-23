Shader "Graftwake/LinkPulse" {
Properties { _Pulse("Pulse",Vector)=(0,0,1,0) }
SubShader {
 Tags {"Queue"="Transparent+15" "RenderType"="Transparent" "IgnoreProjector"="True"}
 Pass {
 Cull Off ZWrite Off Blend One One
 CGPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #pragma target 3.0
 #include "UnityCG.cginc"
 float4 _Pulse;
 struct io { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; };
 io vert(float4 v:POSITION,float2 uv:TEXCOORD0){
 io o;o.pos=UnityObjectToClipPos(v);o.uv=uv;return o;}
 float bell(float x){return exp2(-x*x);}
 float4 frag(io i):SV_Target {
 float s=_Pulse.x,t=_Pulse.y,d=_Pulse.z;
 float x=i.uv.x,y=i.uv.y*2-1,u=x*d;
 float f=saturate(s-1),m=saturate(s);
 float3 hue=lerp(lerp(float3(1,.65,.32),float3(1,.32,.024),m),float3(1,.014,.045),f);
 float edge=min(x,1-x)*d;
 float env=smoothstep(0,.65,edge)*saturate(d*.55);
 float a=u*2.7-t*5;
 float k=sin(u*13+t*7)*sin(u*5-t*9);
 float spine=env*(.09*sin(a*.65)+.04*sin(a*1.8)+f*.069*k);
 float z=y-spine;
 float wave=frac(edge/max(d*.5,.01)-t+.5)-.5;
 float beat=bell(wave*10)+.38*bell((wave+.155)*21);
 float flash=_Pulse.w*bell((abs(x-.5)*2-1+_Pulse.w)*6);
 float power=beat+flash*2;
 float aa=max(.028,fwidth(y)*.6);
 float3 col=hue*(.2+.47*power)*bell(z*5);
 col+=lerp(hue,float3(1,.94,.79),.44+.35*beat)*bell(z/aa)*(.65+power);
 [unroll]for(int j=0;j<5;j++){
 float h=a+j*2.513;
 float strand=z-env*((.09+.136*m+.04*f)*sin(h)+.055*sin(h*.54+t*3)+f*.082*sin(h*4+t*j));
 float b=bell(strand/(aa*.77));
 col+=hue*b*(.3+.7*power)*(.54+.46*sin(h*.65+j))*(j<2?1:.2+.32*s);
 }
 // Keep a soft, continuous filament even between pulses.
 float middle=1-smoothstep(.025,.32,abs(x-.5));
 float softWidth=max(.048,1.15*aa);
 float3 thread=lerp(hue,float3(1,.85,.72),.18)*bell(z/softWidth)*.27
              +hue*.055*bell(z*6);
 col=lerp(col,thread+min(col,1.5)*.135,middle);
 float r=length(float2(edge*1.38-.25,y));
 col+=hue*(bell(r*3)*.74+bell((r-.145)/aa)*.9)+float3(1,.86,.6)*bell(r*13);
 float seed=floor(u*2);
 float travel=frac(t*.78+sin(seed*47)*50);
 float motes=bell((frac(u*2)-.5)*11)*bell((y-(.14+.59*travel)*sign(sin(seed*34+.8)))/aa);
 col+=hue*motes*sin(3.14159*travel)*env*s;
 return float4(col*smoothstep(0,.16,edge)*saturate(d*1.4),0);
 }
 ENDCG
 }
}
}


