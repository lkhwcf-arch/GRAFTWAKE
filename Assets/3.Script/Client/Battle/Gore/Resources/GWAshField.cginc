   float gwHash(float3 p){
    p=frac(p*.1031); p+=dot(p,p.yzx+33.33); return frac((p.x+p.y)*p.z);
   }
   float gwNoise(float3 p){
    float3 i=floor(p),u=frac(p);
    u=u*u*(3.-2.*u);
    float3 a=float3(1,0,0),b=a.zxy,c=a.yzx;
    return lerp(lerp(lerp(gwHash(i),gwHash(i+a),u.x),lerp(gwHash(i+b),gwHash(i+a+b),u.x),u.y),
    lerp(lerp(gwHash(i+c),gwHash(i+c+a),u.x),lerp(gwHash(i+c+b),gwHash(i+c+a+b),u.x),u.y),u.z);
   }
   float gwField(float3 p){
    return .49*gwNoise(p*5.1)+.31*gwNoise(p*14.7)+.2*gwNoise(p*49.);
   }
   #define GW_FIRST .2 // gwTiming 의 가장 작은 쪽: 죽자마자 갈라지기 시작
   #define GW_SPAN 1.2 // 여기까지 가면 몸이 남지 않음
   #define GW_STEPS 16 // GWDeathBurst.Steps
   float gwTiming(float3 p,float fieldValue,float3 dir){
    return fieldValue+.19*length(p)+.11*dot(p,dir);
   }
