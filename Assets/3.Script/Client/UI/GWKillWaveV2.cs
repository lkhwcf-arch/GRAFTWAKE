using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(CanvasRenderer))]
public sealed class GWKillWaveV2 : MaskableGraphic
{
    [SerializeField, Min(0)] int kills;
    [SerializeField] Color start = new Color32(226,39,61,255);
    [SerializeField] Color at50 = new Color32(255,98,32,255);
    [SerializeField] Color at100 = new Color32(255,182,48,255);
    [SerializeField] Color at150 = new Color32(219,69,255,255);
    [SerializeField] Color at200 = new Color32(255,36,109,255);
    [SerializeField, Range(0,.12f)] float growth = .048f;
    [SerializeField, Range(0,.15f)] float kick = .074f;
    [SerializeField, Min(.01f)] float blendSeconds = .333f;
    const int N=160;
    readonly Vector2[] points=new Vector2[N];
    int previous;
    float stage,phase,hit,intensity;
    Color tint;
    int Tier => Mathf.Clamp(kills/50,0,4);
    Color Target => Tier==0?start:Tier==1?at50:Tier==2?at100:Tier==3?at150:at200;

    public void SetKills(int total)
    {
        total=Mathf.Max(0,total);
        if(total>kills) hit=1;
        if(total<kills) hit=0;
        previous=kills=total;
    }
    public void ResetKills(int total=0)
    {
        previous=kills=Mathf.Max(0,total);
        hit=0; stage=Tier; tint=Target; intensity=Mathf.Clamp01(kills/200f);
        SetVerticesDirty();
    }
    protected override void OnEnable()
    {
        base.OnEnable(); raycastTarget=false; ResetKills(kills);
    }
    void Update()
    {
        if(!Application.isPlaying) return;
        if(previous!=kills) {hit=kills>previous?1:0; previous=kills;}
        float dt=Time.deltaTime;
        float f=1-Mathf.Exp(-dt/Mathf.Max(.01f,blendSeconds));
        stage=Mathf.Lerp(stage,Tier,f);
        tint=Color.Lerp(tint,Target,f);
        intensity=Mathf.Clamp01(kills/200f);
        phase=Mathf.Repeat(phase+dt*(2.25f+3.25f*intensity),20*Mathf.PI);
        hit*=Mathf.Exp(-7*dt);
        if(dt>0) SetVerticesDirty();
    }
    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect box=rectTransform.rect;
        float unit=Mathf.Min(box.width/320,box.height/216);
        float scale=unit*(1+growth*stage+kick*hit);
        float g=intensity,u=1+1.35f*g+.65f*hit;
        for(int j=0;j<4;j++){
            float p=phase-.33f*j;
            for(int i=0;i<N;i++){
                float a=i*(2*Mathf.PI/N);
                float r=1+.034f*(j-1.5f)+u*(.058f*Mathf.Sin(3*a-1.3f*p)+.033f*Mathf.Sin(5*a+1.7f*p)+(.012f+.015f*g)*Mathf.Cos(9*a-2*p+j*.5f));
                float x=86*r*Mathf.Cos(a);
                float y=35*r*Mathf.Sin(a)-.195f*x+u*(5*Mathf.Sin(3*a+p+j*.5f)+2.2f*Mathf.Cos(6*a-p*1.6f));
                points[i]=box.center+scale*new Vector2(x,-y);
            }
            int first=vh.currentVertCount;
            for(int i=0;i<N;i++){
                Vector2 dir=(points[(i+1)%N]-points[(i+N-1)%N]).normalized;
                Vector2 normal=new Vector2(-dir.y,dir.x)*unit;
                float w=.5f+.5f*Mathf.Cos(i*(4*Mathf.PI/N)-phase+j*.5f); w*=w;
                Color c=Color.Lerp(tint,Color.white,.08f+.54f*w+.21f*hit)*color;
                c.a=tint.a*color.a*(.51f+.39f*w)*(j==1?1:.73f);
                Color glow=tint*color; glow.a*=.23f+.12f*w;
                Color edge=glow;edge.a=0;
                float b=j==1?.65f:.4f;
                Vector2 v=points[i];
                vh.AddVert(v-normal*10,edge,Vector2.zero);
                vh.AddVert(v-normal*(b+.75f),glow,Vector2.zero);
                vh.AddVert(v-normal*b,c,Vector2.zero);
                vh.AddVert(v+normal*b,c,Vector2.zero);
                vh.AddVert(v+normal*(b+.75f),glow,Vector2.zero);
                vh.AddVert(v+normal*10,edge,Vector2.zero);
                for(int k=0;k<5;k++){
                    int a=first+i*6+k,h=first+((i+1)%N)*6+k;
                    vh.AddTriangle(a,a+1,h);vh.AddTriangle(h,a+1,h+1);
                }
            }
        }
    }
}
