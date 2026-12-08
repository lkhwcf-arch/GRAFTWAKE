using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public sealed class CastingCathedralModuleImporter : AssetPostprocessor
{
    const string Package = "/Stage1_Casting_Cathedral_Modular/";

    void OnPreprocessModel()
    {
        if (!assetPath.Contains(Package)) return;
        var model=(ModelImporter)assetImporter;
        model.globalScale=1;
        model.useFileScale=true;
        model.bakeAxisConversion=false;
        model.preserveHierarchy=true;
        model.optimizeGameObjects=false;
        model.importCameras=false;
        model.importLights=false;
        model.animationType=ModelImporterAnimationType.Generic;
        model.meshCompression=ModelImporterMeshCompression.Off;
        model.importNormals=ModelImporterNormals.Import;
        model.importTangents=ModelImporterTangents.CalculateMikk;
    }

    void OnPreprocessTexture()
    {
        if (!assetPath.Contains(Package)) return;
        var tex=(TextureImporter)assetImporter;
        string file=Path.GetFileName(assetPath).ToLowerInvariant();
        if (file.Contains("normal"))
            tex.textureType=TextureImporterType.NormalMap;
        else if (file.Contains("roughness") || file.Contains("metallic") || file.Contains("occlusion"))
            tex.sRGBTexture=false;
    }
}

public static class CastingCathedralModuleLayout
{
    const string AnchorsName="Stage1_Module_Anchors.fbx";
    const string LayoutName="Stage1_Layout.tsv";
    const string RootName="Stage1 Casting Cathedral - Modular";

    [MenuItem("Tools/Casting Cathedral/Assemble Stage 1")]
    static void Assemble()
    {
        var root=CreateLayout();
        Undo.RegisterCreatedObjectUndo(root,"Assemble Casting Cathedral");
        Selection.activeGameObject=root;
        Debug.Log($"Stage 1 assembled with {root.GetComponentsInChildren<MeshRenderer>(true).Length} renderers.",root);
    }

    public static GameObject CreateLayout()
    {
        string[] paths=AssetDatabase.FindAssets("Stage1_Module_Anchors")
            .Select(AssetDatabase.GUIDToAssetPath)
            .Where(p=>p.EndsWith("/"+AnchorsName,StringComparison.Ordinal)).ToArray();
        if (paths.Length!=1)
            throw new InvalidOperationException("Install one Stage1_Casting_Cathedral_Modular folder under Assets.");
        string folder=Path.GetDirectoryName(paths[0]).Replace('\\','/');
        var assets=new Dictionary<string,GameObject>(StringComparer.Ordinal);
        var rows=new List<(string id,GameObject asset)>();
        foreach (string row in File.ReadLines(folder+"/"+LayoutName).Skip(1))
        {
            if (string.IsNullOrWhiteSpace(row))continue;
            var field=row.Split('\t');
            if (field.Length<2) throw new InvalidDataException("Invalid Stage 1 placement row.");
            if (!assets.TryGetValue(field[1],out var asset))
            {
                asset=AssetDatabase.LoadAssetAtPath<GameObject>(folder+"/"+field[1]);
                if (!asset) throw new FileNotFoundException("Missing Stage 1 module",field[1]);
                assets.Add(field[1],asset);
            }
            rows.Add((field[0],asset));
        }
        var anchorModel=AssetDatabase.LoadAssetAtPath<GameObject>(paths[0]);
        if (!anchorModel) throw new InvalidOperationException("Stage 1 anchor FBX did not import.");

        var root=(GameObject)PrefabUtility.InstantiatePrefab(anchorModel);
        root.name=RootName;
        try
        {
            var anchors=root.GetComponentsInChildren<Transform>(true)
                .Where(t=>t.name.StartsWith("S1A_",StringComparison.Ordinal))
                .ToDictionary(t=>t.name,StringComparer.Ordinal);
            if (rows.Count!=anchors.Count) throw new InvalidDataException("Stage 1 layout and anchors do not agree.");
            foreach (var row in rows)
            {
                if (!anchors.TryGetValue(row.id,out var pivot)) throw new InvalidDataException("Missing placement: "+row.id);
                var piece=(GameObject)PrefabUtility.InstantiatePrefab(row.asset,pivot);
                var modulePivot=piece.transform.Find("Module_Pivot");
                if (!modulePivot) throw new InvalidDataException("Missing FBX module pivot: "+row.asset.name);
                // The layout FBX already applies the shared Blender-to-Unity axis rotation.
                piece.transform.SetLocalPositionAndRotation(Vector3.zero,Quaternion.Inverse(modulePivot.localRotation));
                piece.transform.localScale=Vector3.one;
            }
            return root;
        }
        catch
        {
            UnityEngine.Object.DestroyImmediate(root);
            throw;
        }
    }
}
