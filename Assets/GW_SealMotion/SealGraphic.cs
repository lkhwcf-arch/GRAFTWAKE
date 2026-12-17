using UnityEngine;
using UnityEngine.UI;
using static UnityEngine.Mathf;

namespace Graftwake.Art
{
    public sealed class SealGraphic : MaskableGraphic
    {
        const int Sparks = 90;        // 바깥으로 흐르는 짧은 선
        const int RingSegments = 160; // 터질 때 퍼지는 원
        const int Scratches = 13;     // 터질 때 긁히는 가로선

        // 매 프레임 같은 값인 삼각함수는 처음 한 번만 계산합니다.
        static readonly Vector2[] SparkDir = new Vector2[Sparks];            // (cos, sin)(i*2.4)
        static readonly Vector2[] RingPoint = new Vector2[RingSegments + 1]; // 단위 원 위의 점
        static readonly Vector2[] RingNormal = new Vector2[RingSegments];    // 각 마디의 수직 방향 (단위 길이)

        static SealGraphic()
        {
            for (int i = 0; i < Sparks; i++) SparkDir[i] = new Vector2(Cos(i * 2.4f), Sin(i * 2.4f));
            for (int i = 0; i <= RingSegments; i++) RingPoint[i] = new Vector2(Cos(i * PI / 80), Sin(i * PI / 80));
            for (int i = 0; i < RingSegments; i++) RingNormal[i] = Vector2.Perpendicular(RingPoint[i + 1] - RingPoint[i]).normalized;
        }

        float clock,burst,opacity,scale;
        readonly RawImage[] rings=new RawImage[4];
        public void Install(Texture2D[] textures)
        {
            for(int i=0;i<4;i++){
                var layer=new GameObject(textures[i].name,typeof(RectTransform),typeof(RawImage));
                layer.layer=gameObject.layer;
                RawImage img=rings[i]=layer.GetComponent<RawImage>();
                img.texture=textures[i]; img.raycastTarget=false;
                img.rectTransform.SetParent(transform,false);
                if(i==3){
                    img.rectTransform.anchorMin=Vector2.zero;
                    img.rectTransform.anchorMax=Vector2.one;
                    img.rectTransform.offsetMin=img.rectTransform.offsetMax=Vector2.zero;
                }
            }
        }
        Vector2 centre;
        VertexHelper mesh;
        public void Draw(bool login,float t)
        {
            clock=Time.unscaledTime;
            float u=SmoothStep(0,1,t/1.08f);
            burst=Sin(PI*u);
            float spin=clock*.067f+u*PI*2;
            opacity=Lerp(.14f,login?.61f:.14f,u)+.44f*burst;
            float side=Min(rectTransform.rect.width,rectTransform.rect.height)*1.28f*(1+.18f*burst);
            var size=Vector2.one*side;
            for(int i=0;i<3;i++){
                var rt=rings[i].rectTransform;
                rt.sizeDelta=size;
                rt.localRotation=Quaternion.Euler(0,0,Rad2Deg*(i==0?-clock*.0335f-u*PI/4:i==1?spin:-spin));
                rings[i].color=new Color(1,1,1,Clamp01(opacity*(i==2?.86f:1.34f)));
            }
            rings[3].color=new Color(1,1,1,login?SmoothStep(0,1,(t-.56f)/.46f):0);
            SetVerticesDirty();
        }

        Color32 Tint(float strength,bool glow)=>new Color(1,glow?.042f:.21f,.023f,Clamp01(opacity*strength));

        // side: 선 두께의 절반만큼 수직 방향 (스케일 전 좌표)
        void Quad(Vector2 a,Vector2 b,Vector2 side,Color32 col)
        {
            int n=mesh.currentVertCount;
            mesh.AddVert(centre+(a-side)*scale,col,Vector2.zero);
            mesh.AddVert(centre+(a+side)*scale,col,Vector2.zero);
            mesh.AddVert(centre+(b+side)*scale,col,Vector2.zero);
            mesh.AddVert(centre+(b-side)*scale,col,Vector2.zero);
            mesh.AddTriangle(n,n+1,n+2);mesh.AddTriangle(n,n+2,n+3);
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            mesh=vh;vh.Clear();
            var rect=rectTransform.rect;centre=rect.center;
            scale=Min(rect.height,rect.width)/1000*(1+.18f*burst);

            // 짧은 선: 각도 i*2.4 + clock*.03 → 미리 구한 방향을 프레임마다 한 번 구한 회전으로 돌립니다.
            float c=Cos(clock*.03f),s=Sin(clock*.03f);
            float length=3+burst*80, half=1.7f*.5f;
            for(int i=0;i<Sparks;i++){
                float f=Repeat(i*.618f+clock*.15f,1);
                float r=320+f*220;
                Vector2 b=SparkDir[i];
                var dir=new Vector2(b.x*c-b.y*s,b.x*s+b.y*c);
                Quad(dir*r,dir*(r+length),new Vector2(-dir.y,dir.x)*half,Tint(Sin(f*PI),false));
            }

            if(burst>.01f){
                // 원: 모든 마디가 같은 색이므로 색은 한 번만, 점·방향은 표에서 꺼냅니다.
                float radius=110+burst*480;
                var ring=Tint(burst*.6f,true);
                for(int i=0;i<RingSegments;i++)
                    Quad(RingPoint[i]*radius,RingPoint[i+1]*radius,RingNormal[i]*3f,ring);

                float start=Floor(clock*26);
                for(int i=0;i<Scratches;i++){
                    float a=start+i*47;
                    var p=new Vector2(330*Sin(a),380*Cos(a*23));
                    Quad(p,p+Vector2.right*130,new Vector2(0,(1+i%4)*.5f),Tint(burst*.5f,false));
                }
            }
        }
    }
}
