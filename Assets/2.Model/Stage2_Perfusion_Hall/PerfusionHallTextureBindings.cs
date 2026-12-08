using UnityEngine;

[ExecuteAlways]
[DisallowMultipleComponent]
public sealed class PerfusionHallTextureBindings : MonoBehaviour
{
    static readonly int BaseMap=Shader.PropertyToID("_BaseMap");

    void OnEnable()
    {
        // Keep atlas reads local to the few textured meshes in this hall. The remaining
        // architecture can continue sharing the project's SRP batches.
        var block=new MaterialPropertyBlock();
        foreach(var renderer in GetComponentsInChildren<MeshRenderer>(true))
        {
            var materials=renderer.sharedMaterials;
            for(int slot=0;slot<materials.Length;slot++)
            {
                var material=materials[slot];
                if(!material || !material.HasProperty(BaseMap)) continue;
                var albedo=material.GetTexture(BaseMap);
                if(!albedo) continue;
                renderer.GetPropertyBlock(block,slot);
                block.SetTexture(BaseMap,albedo);
                renderer.SetPropertyBlock(block,slot);
            }
        }
    }
}
