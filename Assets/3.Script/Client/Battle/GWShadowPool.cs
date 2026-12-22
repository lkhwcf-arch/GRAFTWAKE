using UnityEngine;
namespace N3.Client.Battle {
public sealed class GWShadowPool : MonoBehaviour {
    public Shader shadow;
    [Range(1,64)] public int capacity=16;
    [Min(.1f)] public float radius=1.5f;
    internal sealed class Slot {
        public MeshRenderer renderer;
        public Transform owner;
        public float seed;
    }
    Slot[] slots;
    Material material;
    Mesh mesh;
    MaterialPropertyBlock props;
    static readonly int Phase=Shader.PropertyToID("_Phase");
    BoxCollider[] pylons;
    [Range(0, 8)] public float pillarReach = 4f;

    internal static GWShadowPool Create(Transform parent)
    {
        var prefab = Resources.Load<GameObject>("CombatFX/GWShadowPool");
        return prefab ? Instantiate(prefab, parent, false).GetComponent<GWShadowPool>() : null;
    }

    internal Vector3 Approach(Vector3 position, float clearance)
    {
        float best = pillarReach;
        Vector3 result = default;
        if (pylons == null) return result;
        foreach (var wall in pylons)
        {
            if (!wall || !wall.enabled || !wall.gameObject.activeInHierarchy) continue;
            var delta = wall.ClosestPoint(position) - position;
            if (Mathf.Abs(delta.y) > .2f) continue;
            delta.y = 0;
            float d = delta.magnitude;
            if (d >= best || d < clearance) continue;
            best = d;
            result = delta * (1 - clearance / d);
        }
        return result;
    }
    // One shared mesh. Vertex xyz carries the strip index, side and length parameter.
    static Mesh BuildRift()
    {
        const int strands = 9, spans = 24, sparks = 64;
        var vertices = new Vector3[4 + strands * (spans + 1) * 2 + sparks * 4];
        var indices = new int[(1 + strands * spans + sparks) * 6];
        int v = 0, j = 0;
        void Strip(int id, int count)
        {
            for (int k = 0; k <= count; k++)
            {
                float t = (float)k / count;
                vertices[v++] = new Vector3(id, -1, t);
                vertices[v++] = new Vector3(id, 1, t);
                if (k == 0) continue;
                indices[j++] = v - 4; indices[j++] = v - 3; indices[j++] = v - 2;
                indices[j++] = v - 2; indices[j++] = v - 3; indices[j++] = v - 1;
            }
        }
        Strip(0, 1);
        for (int i = 1; i <= strands; i++) Strip(i, spans);
        for (int i = 0; i < sparks; i++) Strip(20 + i, 1);
        var result = new Mesh { name = "GRAFTWAKE | Rift, tendrils and embers" };
        result.vertices = vertices;
        result.triangles = indices;
        result.bounds = new Bounds(Vector3.up * .55f, new Vector3(3.3f, 2.6f, 3.3f));
        result.UploadMeshData(true);
        return result;
    }

    [Range(1f, 3f)] public float spread = 2.15f;
    [Range(.2f, 2f)] public float glow = 1f;
    static readonly int Seed = Shader.PropertyToID("_Seed");
    static readonly int Glow = Shader.PropertyToID("_Glow");
    uint sequence;

    void Awake() => Initialize();

    internal void Initialize(){
        if (slots != null) return;
        if(!shadow || !shadow.isSupported){Debug.LogError("Missing or unsupported shadow shader",this);enabled=false;return;}
        // Stage 1-2 collision prefab. Cache once, including rooms activated later.
        pylons = System.Array.FindAll(FindObjectsByType<BoxCollider>(FindObjectsInactive.Include, FindObjectsSortMode.None),
            c => c.gameObject.scene == gameObject.scene && c.name.StartsWith("Wall_Pylon_", System.StringComparison.Ordinal));
        props=new MaterialPropertyBlock();
        material=new Material(shadow);
        mesh=BuildRift();
        slots=new Slot[Mathf.Clamp(capacity,1,64)];
        for(int i=0;i<slots.Length;i++){
            var go=new GameObject("Shadow "+i);
            go.transform.SetParent(transform,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var r=go.AddComponent<MeshRenderer>();
            r.sharedMaterial=material;
            r.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows=false;
            r.enabled=false;
            slots[i]=new Slot{renderer=r};
        }
    }
    internal Slot Rent(Transform owner, float size)
    {
        if (slots == null || !isActiveAndEnabled) return null;
        foreach (var slot in slots)
        {
            if (slot.owner) continue;
            slot.owner = owner;
            slot.seed = (++sequence % 997u) * .618034f;
            slot.renderer.transform.localScale = Vector3.one * (radius * size * spread);
            Draw(slot, 0f);
            return slot;
        }
        return null;
    }

    internal void Draw(Slot slot, float phase)
    {
        slot.renderer.transform.position = slot.owner.position + Vector3.up * .04f;
        props.SetFloat(Phase, phase);
        props.SetFloat(Seed, slot.seed);
        props.SetFloat(Glow, glow);
        slot.renderer.SetPropertyBlock(props);
        slot.renderer.enabled = true;
    }

    void LateUpdate()
    {
        foreach (var s in slots)
            if (s.renderer.enabled && (!s.owner || !s.owner.gameObject.activeInHierarchy))
                Release(s);
    }

    internal static void Release(Slot slot)
    {
        slot.renderer.enabled = false;
        slot.owner = null;
    }

    void OnDestroy()
    {
        if (mesh) { if (Application.isPlaying) Destroy(mesh); else DestroyImmediate(mesh); }
        if (material) { if (Application.isPlaying) Destroy(material); else DestroyImmediate(material); }
    }
}
}
