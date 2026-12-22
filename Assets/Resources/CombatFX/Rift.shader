Shader "Graftwake/ShadowArrival" {
Properties {
    _Phase("Phase",Range(0,1))=0
    _Seed("Variation",Float)=0
    _Glow("Glow",Float)=1
}
SubShader {
 Tags {"Queue"="Transparent" "RenderType"="Transparent" "DisableBatching"="True"}
 Pass {
 Cull Off ZWrite Off Blend One OneMinusSrcAlpha
 CGPROGRAM
 #pragma target 3.0
 #pragma vertex vert
 #pragma fragment frag
 #include "UnityCG.cginc"
 float _Phase, _Seed, _Glow;
 struct Vary {float4 pos:SV_POSITION;float4 param:TEXCOORD0;};
float rnd(float x) {
    float a=frac(x*.1031);
    a*=a+33.33;
    return frac(a*(a+a));
}
float hashP(float2 p) {
    float3 q=frac(p.xyx*.1031);
    q+=dot(q,q.yzx+33.33);
    return frac((q.x+q.y)*q.z);
}
float noiseP(float2 p) {
    float2 a=floor(p), b=frac(p);
    b=b*b*(3.0-2.0*b);
    return lerp(lerp(hashP(a),hashP(a+float2(1.,0.)),b.x),
        lerp(hashP(a+float2(0.,1.)),hashP(a+1.),b.x),b.y);
}
float2 spin(float2 p,float a) {
    return float2(p.x*cos(a)-p.y*sin(a),p.y*cos(a)+p.x*sin(a));
}
float band(float d,float w) {
    float x=d/w;
    return 1.0/(1.0+x*x);
}
float3 place(float3 data, float3 rightDir, float3 upDir, out float4 param) {
    float t=_Phase, id=data.x, side=data.y, u=data.z;
    float key=id+_Seed;
    param=float4(side,u,id,1.);
    if (id<.5) return float3(side,0.,u*2.-1.);
    float a=id*2.39996+_Seed;
    float r=rnd(key+8.), k=rnd(key+33.);
    if (id<15.) {
        // Alternating long lashes and short, dense plumes.
        float rise=.28*smoothstep(.01,.2,t)+.72*smoothstep(.25,.53,t);
        float tail=smoothstep(.60,.99,t);
        float h=u*(.46+.83*r)*rise+tail*.28;
        float theta=a+u*(1.25+k*2.1)+t*4.5+.24*sin(u*9.-t*10.+a);
        float rad=(.28+.2*k+.16*sin(u*5.+a-5.*t)+u*.22)*(.50+.50*rise)+tail*.15;
        float width=(.096+.112*k)*(1.-.90*u)*(.5+.5*rise);
        float3 center=float3(cos(theta)*rad,h+.02,sin(theta)*rad);
        float3 tangent=float3(-sin(theta)*rad*(1.25+k*2.1),(.46+.83*r)*rise,cos(theta)*rad*(1.25+k*2.1));
        float3 across=cross(cross(rightDir,upDir),tangent);
        return center+side*width*across*rsqrt(.095+dot(across,across));
    }
    float birth=.32+.20*k;
    float age=saturate((t-birth)/(.26+.22*r));
    float life=smoothstep(0.,.06,age)*(1.-smoothstep(.48,1.,age));
    float3 dir=float3(cos(a),0.,sin(a));
    float dist=.22+age*(.46+.68*k);
    float3 velocity=dir*(.46+.68*k)+float3(0.,.68+2.35*r-age*3.1,0.);
    float3 pos=dir*dist+float3(0.,.06+age*(.68+2.35*r-1.55*age),0.);
    float3 axis=cross(cross(rightDir,upDir),velocity);
    param.w=life;
    return pos+life*((u-.5)*velocity*(.028+.076*k)+side*(.006+.009*r)*axis*rsqrt(.001+dot(axis,axis)));
}
float4 shade(float4 param) {
    float t=_Phase;
    float env=smoothstep(0.,.105,t)*(1.-smoothstep(.65,1.,t));
    float burst=band(t-.455,.057);
    float3 blood=float3(1.,.018,.055), hot=float3(1.,.48,.22);
    float2 p=float2(param.x,param.y*2.-1.);
    if(param.z>15.) {
        float spark=saturate(1.-dot(p,p))*param.w;
        return float4((blood*1.7+hot*spark*2.)*spark*_Glow, .55*spark);
    }
    if(param.z>.5) {
        float u=param.y;
        float2 q=float2(param.x*1.45+_Seed+param.z, u*5.-t*6.);
        float n=.65*noiseP(q)+.35*noiseP(q*2.9);
        float x=abs(param.x+.38*(n-.5));
        float density=(1.-smoothstep(.14,.97,x))*smoothstep(.15,.75,n);
        float fade=env*(1.-smoothstep(.42,1.,u))*smoothstep(0.,.13,u);
        float vein=band(x-.37,.046)*smoothstep(.48,.76,n);
        float3 glow=blood*(vein*(.63+.66*burst)+density*burst*.09)*_Glow;
        return float4((float3(.025,.004,.038)*density+glow)*fade,.97*density*fade);
    }
    float d=length(p);
    float2 q=spin(p,4.8*d-t*5.3+_Seed);
    float n=.56*noiseP(q*5.)+.29*noiseP(q*13.+t)+.15*noiseP(q*31.-t);
    float warp=d+.29*(n-.5);
    float expand=smoothstep(0.,.19,t);
    float radius=.54*expand+.105*smoothstep(.27,.50,t);
    float coverage=env*(1.-smoothstep(.83,1.,d));
    float abyss=1.-smoothstep(radius*.55,radius+.24,warp);
    float fire=abs(warp-radius);
    float rim=band(fire,.018)*smoothstep(.37,.71,n);
    float haze=band(fire,.095);
    float seal=band(d-radius,.005)*(1.-smoothstep(.24,.45,t));
    float wave=smoothstep(.37,.68,t);
    float shock=band(d-.39-.55*wave,.011+.013*wave)*smoothstep(.37,.44,t)*(1.-wave);
    float angle=atan2(p.y,p.x+.00001);
    float crack=abs(sin(8.*angle+_Seed+2.4*noiseP(p*9.)+.72*noiseP(p*34.)));
    float split=band(crack,.054)*smoothstep(.18,.42,d)*(1.-smoothstep(.61,.95,warp));
    float core=band(d,.16)*burst;
    float3 light=blood*(seal+rim*1.4+haze*(.12+.36*burst)+shock*1.45+split*(.2+2.8*burst)+core*1.7)
        +hot*(core*1.25+burst*rim+.38*shock);
    float alpha=abyss*(.79+.20*smoothstep(.25,.67,n));
    return float4(coverage*(float3(.018,.002,.026)*alpha+light*_Glow),coverage*alpha);
}
 Vary vert(float4 data:POSITION) {
    Vary o;
    float3 pos=place(data.xyz,normalize(UNITY_MATRIX_MV[0].xyz),normalize(UNITY_MATRIX_MV[1].xyz),o.param);
    o.pos=UnityObjectToClipPos(pos);
    return o;
 }
 float4 frag(Vary i):SV_Target {return shade(i.param);}
 ENDCG
 }
}
}
