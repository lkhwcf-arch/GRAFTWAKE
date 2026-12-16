using UnityEngine;
namespace Graftwake.Crimson
{
    [DisallowMultipleComponent]
    public sealed class CrimsonPlayerFX : MonoBehaviour
    {
        public GameObject ember, furnace, trace, brass, crescent;
        public Vector3 origin = new Vector3(.18f,1.32f,.85f);
        Animator actor;
        int[] previous;
        float[] times;
        static readonly int Light = Animator.StringToHash("06_Rifle");
        static readonly int Heavy = Animator.StringToHash("06_Shotgun");

        void OnEnable() {
            actor = GetComponentInChildren<Animator>(true);
            previous = null;
        }
        void LateUpdate() {
            if (!actor || !actor.isActiveAndEnabled || !actor.runtimeAnimatorController || !actor.isInitialized) return;
            int count = actor.layerCount;
            if (previous == null || previous.Length != count) {
                previous = new int[count];
                times = new float[count];
            }
            bool played = false;
            for (int i=0;i<count;i++) {
                var state = actor.IsInTransition(i) ? actor.GetNextAnimatorStateInfo(i) : actor.GetCurrentAnimatorStateInfo(i);
                int id = state.shortNameHash;
                bool entered = previous[i]!=id || state.normalizedTime + .01f < times[i];
                previous[i]=id;
                times[i]=state.normalizedTime;
                if (!entered || played || (id!=Light && id!=Heavy) || (i>0 && actor.GetLayerWeight(i)<=0)) continue;
                PlayBurst(id==Heavy);
                played=true;
            }
        }
        public void PlayBurst(bool heavy) {
            var p=transform.TransformPoint(origin);
            Emit(heavy ? furnace : ember,p,.55f);
            Emit(trace,p+transform.forward*2.6f,1f);
            Emit(brass,p-transform.forward*.55f,.4f);
        }
        public void PlayCrescent() => Emit(crescent,transform.position+Vector3.up+transform.forward*.65f,.85f);
        void Emit(GameObject effect,Vector3 point,float size) {
            if (!effect || !SystemInfo.supportsComputeShaders || Application.isBatchMode && SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null) return;
            var fx=Instantiate(effect,point,transform.rotation*Quaternion.Euler(0,-90,0));
            fx.transform.localScale*=size;
            Destroy(fx,1.5f);
        }
    }
}
