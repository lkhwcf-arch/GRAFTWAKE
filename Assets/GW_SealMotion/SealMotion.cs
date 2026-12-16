using UnityEngine;
using UnityEngine.UI;

namespace Graftwake.Art
{
    public sealed class SealMotion : MonoBehaviour
    {
        public bool login;
        public Texture2D[] engraving;
        static SealMotion title;
        SealGraphic seal;
        Image curtain;
        float elapsed;
        bool seen;
        void OnEnable()
        {
            if (!login) title=this;
            var bg=transform.Find("Background");
            if(!bg || engraving==null || engraving.Length!=4 || System.Array.Exists(engraving,x=>!x)) return;
            if(!seal)
            {
                var layer=new GameObject("GW Seal",typeof(RectTransform),typeof(CanvasRenderer),typeof(SealGraphic));
                layer.layer=gameObject.layer;
                seal=layer.GetComponent<SealGraphic>();
                seal.raycastTarget=false;
                seal.Install(engraving);
                var rt=seal.rectTransform;
                rt.SetParent(login?transform:bg,false);
                rt.anchorMin=Vector2.zero; rt.anchorMax=Vector2.one;
                rt.offsetMin=rt.offsetMax=Vector2.zero;
            }
            bool entering=login&&!seen&&title&&title.isActiveAndEnabled&&title.gameObject.scene==gameObject.scene;
            elapsed=entering?0:2;
            seen=true;
            seal.transform.SetSiblingIndex(login?1:0);
            if(entering)
            {
                var source=title.transform.Find("Background").GetComponent<Image>();
                curtain=new GameObject("GW transition",typeof(RectTransform),typeof(Image)).GetComponent<Image>();
                curtain.gameObject.layer=gameObject.layer;
                curtain.rectTransform.SetParent(transform,false);
                curtain.rectTransform.anchorMin=Vector2.zero;curtain.rectTransform.anchorMax=Vector2.one;
                curtain.rectTransform.offsetMin=curtain.rectTransform.offsetMax=Vector2.zero;
                curtain.raycastTarget=false;
                if(source) curtain.sprite=source.sprite;
                seal.transform.SetAsLastSibling();
            }
            Paint();
        }
        void OnDisable()
        {
            if(title==this) title=null;
            if(curtain) Destroy(curtain.gameObject);
        }
        void Update(){if(seal){elapsed+=Time.unscaledDeltaTime;Paint();}}
        void Paint()
        {
            if(curtain)
            {
                float b=1-Mathf.SmoothStep(0,1,elapsed/.42f);
                curtain.color=new Color(b,b,b,1-Mathf.SmoothStep(0,1,(elapsed-.56f)/.46f));
                if(elapsed>=1.02f){Destroy(curtain.gameObject);seal.transform.SetSiblingIndex(1);}
            }
            seal.Draw(login,elapsed);
        }
    }
}
