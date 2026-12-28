using UnityEngine;

namespace Graftwake.Monster05
{
    // Visual only. The game owns aim, line of sight, and the single damage event.
    [RequireComponent(typeof(Animator))]
    public sealed class SiphonLaser : MonoBehaviour
    {
        public Transform muzzle, tipA, tipB;
        public Material glow;
        public Transform target;
        public float range = 18f;
        public bool drawBeam = true;
        public bool previewLoop;
        Animator animator;
        LineRenderer sight, core, gland, left, right, ring;
        Vector3 locked;
        bool hasLock;
        float nextPreview;
        static readonly Color Gold = new Color(1f,.68f,.05f);
        static readonly Color Red = new Color(1f,.035f,.008f);

        LineRenderer Make(string label, bool circle = false)
        {
            var obj = new GameObject(label);
            obj.transform.SetParent(transform, false);
            var line = obj.AddComponent<LineRenderer>();
            line.sharedMaterial = glow;
            line.useWorldSpace = true;
            line.loop = circle;
            line.positionCount = circle ? 36 : 2;
            line.numCapVertices = circle ? 0 : 6;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.enabled = false;
            return line;
        }
        void Awake()
        {
            animator = GetComponent<Animator>();
            sight = Make("Sight"); core = Make("Ray"); gland = Make("Emitter");
            left = Make("Feeler A"); right = Make("Feeler B"); ring = Make("Lock",true);
        }

        public void AimAt(Transform point)
        {
            target = point;
            hasLock = false;
            animator.SetTrigger("Attack");
        }

        void Update()
        {
            if (previewLoop && Time.time >= nextPreview)
            {
                nextPreview = Time.time + 4.5f;
                AimAt(target);
            }
        }

        static void Stroke(LineRenderer l, Vector3 p, Vector3 q, float width, Color color)
        {
            l.enabled = true;
            l.SetPosition(0,p); l.SetPosition(1,q);
            l.startWidth = l.endWidth = width;
            l.startColor = l.endColor = color;
        }

        void OnDisable() => Hide();
        void Hide()
        {
            hasLock = false;
            if (!sight) return;
            sight.enabled = core.enabled = gland.enabled = left.enabled = right.enabled = ring.enabled = false;
        }

        void LateUpdate()
        {
            var a = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
            float t = a.normalizedTime * a.length;
            if (a.IsName("Fire")) t += 1.4f;
            else if (a.IsName("ChargeLoop")) t = .9f + Mathf.Repeat(t,.5f);
            else if (!a.IsName("Attack") && !a.IsName("ChargeStart")) { Hide(); return; }
            if (t >= 1.55f) { Hide(); return; }
            var p = muzzle.position;
            if (!hasLock || t < .9f)
            {
                locked = target ? Vector3.MoveTowards(p,target.position,range) : p + transform.forward * range;
                hasLock = t >= .9f;
            }
            bool shot = t >= 1.4f;
            var hue = t < .9f ? Gold : Red;
            float charge = Mathf.Clamp01(t/1.4f);
            float size = shot ? .45f : .08f + .19f*charge*charge;
            var d = Vector3.up*.012f;
            Stroke(gland,p-d,p+d,size,hue);
            Stroke(left,tipA.position-d,tipA.position+d,size*.36f,hue);
            Stroke(right,tipB.position-d,tipB.position+d,size*.36f,hue);
            if (!drawBeam) { sight.enabled = core.enabled = ring.enabled = false; return; }
            float fade = Mathf.Clamp01((1.55f-t)/.15f);
            Stroke(sight,p,locked,shot ? .5f*fade : .05f,hue);
            core.enabled = shot;
            if (shot) Stroke(core,p,locked,.22f*fade,new Color(1f,.94f,.77f));
            ring.enabled = !shot;
            if (shot) return;
            ring.startWidth = ring.endWidth = .035f;
            ring.startColor = ring.endColor = hue;
            var floor = new Vector3(locked.x,transform.position.y+.035f,locked.z);
            for(int i=0;i<36;i++)
            {
                float angle=i*Mathf.PI/18;
                ring.SetPosition(i,floor+new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*(.75f-.45f*charge));
            }
        }
    }
}
