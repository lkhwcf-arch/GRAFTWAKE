using UnityEngine;
using UnityEngine.UI;
using static UnityEngine.Mathf;

namespace Graftwake.Art
{
    public sealed class SealGraphic : MaskableGraphic
    {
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
            for(int i=0;i<3;i++){
                var rt=rings[i].rectTransform;
                rt.sizeDelta=Vector2.one*side;
                rt.localRotation=Quaternion.Euler(0,0,Rad2Deg*(i==0?-clock*.0335f-u*PI/4:i==1?spin:-spin));
                rings[i].color=new Color(1,1,1,Clamp01(opacity*(i==2?.86f:1.34f)));
            }
            rings[3].color=new Color(1,1,1,login?SmoothStep(0,1,(t-.56f)/.46f):0);
            SetVerticesDirty();
        }
        static Vector2 P(float a,float r)=>new Vector2(Cos(a),Sin(a))*r;
        void Line(Vector2 a,Vector2 b,float width,float strength,bool glow=false)
        {
            Vector2 side=Vector2.Perpendicular(b-a).normalized*(width*.5f);
            Color32 col=new Color(1,glow?.042f:.21f,.023f,Clamp01(opacity*strength));
            int n=mesh.currentVertCount;
            mesh.AddVert(centre+(a-side)*scale,col,Vector2.zero);
            mesh.AddVert(centre+(a+side)*scale,col,Vector2.zero);
            mesh.AddVert(centre+(b+side)*scale,col,Vector2.zero);
            mesh.AddVert(centre+(b-side)*scale,col,Vector2.zero);
            mesh.AddTriangle(n,n+1,n+2);mesh.AddTriangle(n,n+2,n+3);
        }
        void Ring(float radius,float width,float alpha)
        {
            for(int i=0;i<160;i++) Line(P(i*PI/80,radius),P((i+1)*PI/80,radius),width,alpha,width>4);
        }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            mesh=vh;vh.Clear();
            var rect=rectTransform.rect;centre=rect.center;
            scale=Min(rect.height,rect.width)/1000*(1+.18f*burst);
            float pulse=.8f+.2f*Sin(clock*2.8f);
            for(int i=0;i<90;i++){
                float f=Repeat(i*.618f+clock*.15f,1),a=i*2.4f+clock*.03f;
                float r=320+f*220;
                Line(P(a,r),P(a,r+3+burst*80),1.7f,Sin(f*PI));
            }
            if(burst>.01f){
                Ring(110+burst*480,6,burst*.6f);
                for(int i=0;i<13;i++){
                    float a=Floor(clock*26)+i*47;
                    Vector2 p=new Vector2(330*Sin(a),380*Cos(a*23));
                    Line(p,p+Vector2.right*130,1+i%4,burst*.5f);
                }
            }
        }
    }
}
