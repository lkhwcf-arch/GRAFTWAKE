Shader "Graftwake/SiphonGlow" {
 SubShader {
 Tags {"Queue"="Transparent+20" "RenderType"="Transparent"}
 Pass {
 Blend SrcAlpha OneMinusSrcAlpha
 Cull Off ZWrite Off
 CGPROGRAM
 #pragma vertex vert
 #pragma fragment frag
 #include "UnityCG.cginc"
 struct V {float4 pos:POSITION; float4 col:COLOR;};
 struct O {float4 pos:SV_POSITION; float4 col:COLOR;};
 O vert(V v) {O o; o.pos=UnityObjectToClipPos(v.pos);o.col=v.col;return o;}
 half4 frag(O i):SV_Target {return half4(i.col.rgb*2.4,i.col.a);}
 ENDCG
 }
 }
}
