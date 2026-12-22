using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace N3.Client.View
{
    /// <summary>
    /// The shotgun and its strap are one mesh skinned to the body. Split cuts it into the gun (vertices bound 100% to one bone,
    /// baked rigid in that bone's space) and the strap (the rest, still skinned). Used by PlayerWeapons; pure mesh work, no scene objects.
    /// </summary>
    static class ShotgunMesh
    {
        internal static (Mesh gun, Mesh strap) Split(Mesh source, int bone)
        {
            BoneWeight[] weights = source.boneWeights;
            var rigid = new bool[weights.Length];
            for (int i = 0; i < weights.Length; i++)
                rigid[i] = weights[i].boneIndex0 == bone && weights[i].weight0 >= 0.999f;

            int[] triangles = source.triangles;
            var gun = new List<int>(triangles.Length);
            var strap = new List<int>();
            for (int t = 0; t < triangles.Length; t += 3)
            {
                List<int> target = rigid[triangles[t]] && rigid[triangles[t + 1]] && rigid[triangles[t + 2]] ? gun : strap;
                target.Add(triangles[t]);
                target.Add(triangles[t + 1]);
                target.Add(triangles[t + 2]);
            }
            return (Compact(source, gun, source.bindposes[bone], "Shotgun_Gun"), Compact(source, strap, null, "Shotgun_Strap"));
        }

        // Copies only the vertices the triangles use. bake != null: rigid mesh in that bone's space, else stays skinned.
        static Mesh Compact(Mesh source, List<int> triangles, Matrix4x4? bake, string meshName)
        {
            var remap = new Dictionary<int, int>();
            var used = new List<int>();
            var indices = new int[triangles.Count];
            for (int i = 0; i < triangles.Count; i++)
            {
                if (!remap.TryGetValue(triangles[i], out int index))
                {
                    index = used.Count;
                    remap[triangles[i]] = index;
                    used.Add(triangles[i]);
                }
                indices[i] = index;
            }

            Matrix4x4 m = bake ?? Matrix4x4.identity;
            Vector3[] vertices = source.vertices;
            Vector3[] normals = source.normals;
            Vector4[] tangents = source.tangents;
            Vector2[] uv = source.uv;
            var mesh = new Mesh { name = meshName, indexFormat = used.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(used.Select(i => m.MultiplyPoint3x4(vertices[i])).ToList());
            if (normals.Length > 0) mesh.SetNormals(used.Select(i => m.MultiplyVector(normals[i]).normalized).ToList());
            if (tangents.Length > 0)
                mesh.SetTangents(used.Select(i =>
                {
                    Vector3 d = m.MultiplyVector(tangents[i]).normalized;
                    return new Vector4(d.x, d.y, d.z, tangents[i].w);
                }).ToList());
            if (uv.Length > 0) mesh.SetUVs(0, used.Select(i => uv[i]).ToList());
            mesh.SetTriangles(indices, 0);
            if (bake == null)
            {
                BoneWeight[] weights = source.boneWeights;
                mesh.boneWeights = used.Select(i => weights[i]).ToArray();
                mesh.bindposes = source.bindposes;
            }
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
