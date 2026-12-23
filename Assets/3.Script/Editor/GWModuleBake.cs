using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

internal static class GWModuleBake
{
    const string RootName = "__GW_Module_Baked_Lights";
    static readonly string[] Targets = {
        "ModulePart_Substructure_circulation_nave_Furnace_seams",
        "ModulePart_Transfer_works_Furnace_seams",
        "ModulePart_Substructure_circulation_nave_Cold_brine",
        "ModulePart_Transfer_works_Cold_brine",
        "ModulePart_Handoff_Lamp_lens_1_01.001",
        "ModulePart_Handoff_Lamp_lens_1_02.001",
        "ModulePart_Handoff_Lamp_lens_1_03.001",
        "ModulePart_Handoff_Lamp_lens_1_03",
        "ModulePart_Handoff_Lamp_lens_1_02",
        "ModulePart_Handoff_Lamp_lens_1_01"
    };
    const string LensPrefix = "ModulePart_Handoff_Lamp_lens_1_";
    static readonly Color ModuleRed = new Color(1f, .105f, .035f);
    static bool IsLens(string name) => name.StartsWith(LensPrefix, StringComparison.Ordinal);

    [MenuItem("Tools/GRAFTWAKE/Bake Module Lights")]
    static void Run()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || Lightmapping.isRunning ||
            SceneManager.sceneCount != 1 || string.IsNullOrEmpty(scene.path) || PrefabStageUtility.GetCurrentPrefabStage()!=null)
        { Problem("재생과 베이크를 멈추고 저장된 대상 씬 하나만 열어 주세요."); return; }
        var roots = scene.GetRootGameObjects();
        var all = roots.SelectMany(g=>g.GetComponentsInChildren<MeshRenderer>(true)).ToArray();
        var found = all.Where(r=>Targets.Contains(r.name) || IsLens(r.name)).ToArray();
        var missing = Targets.Where(n=>!found.Any(r=>r.name==n && Active(r))).ToArray();
        if (missing.Length>0)
        { Problem("활성 MeshRenderer를 찾지 못해 변경하지 않았습니다. 대상 씬과 이름을 확인하세요.\n"+string.Join("\n",missing)); return; }
        found=found.Where(Active).ToArray();
        if (roots.Any(g=>g.name==RootName && g.GetComponentsInChildren<Transform>(true).Skip(1).Any(t=>!t.GetComponent<Light>() || (!IsLens(t.name) && !Targets.Any(n=>t.name.StartsWith(n+"_"))))))
        { Problem("기존 광원 그룹에 별도 오브젝트가 있어 중단했습니다."); return; }
        if (found.Any(r=>r.sharedMaterials.Length==0 || r.sharedMaterials.Any(m=>!m)))
        { Problem("대상에 빠진 재질이 있습니다. Console을 확인하세요."); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo() || scene.isDirty) return;
        string key=AssetDatabase.AssetPathToGUID(scene.path);
        string dir="Assets/GWModuleLighting/"+key;
        string backup="GW_LightBackups/"+DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
        Directory.CreateDirectory(backup);
        File.Copy(scene.path,backup+"/"+Path.GetFileName(scene.path));
        var lmFolder=Path.ChangeExtension(scene.path,null);
        if (Directory.Exists(lmFolder)) CopyTree(lmFolder,backup+"/Lightmaps");
        if (Directory.Exists(dir)) CopyTree(dir,backup+"/Generated");
        Debug.Log("[GW] Backup "+Path.GetFullPath(backup));
        if(!AssetDatabase.IsValidFolder("Assets/GWModuleLighting")) AssetDatabase.CreateFolder("Assets","GWModuleLighting");
        if(!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder("Assets/GWModuleLighting",key);
        Undo.IncrementCurrentGroup();
        int group=Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("GW Module Lighting");
        try
        {
            foreach(var old in roots.Where(g=>g.name==RootName)) Undo.DestroyObjectImmediate(old);
            var root=new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root,"GW lights");
            var receivers=new HashSet<MeshRenderer>(found);
            var points=new List<Vector3>();
            foreach(var r in found)
            {
                int id=IsLens(r.name) ? 4 : Array.IndexOf(Targets,r.name);
                Color color=ModuleRed;
                var materials=r.sharedMaterials;
                for(int j=0;j<materials.Length;j++)
                {
                    string path=dir+"/Emitter_"+GlobalObjectId.GetGlobalObjectIdSlow(r)+"_"+j+".mat";
                    var mat=AssetDatabase.LoadAssetAtPath<Material>(path);
                    if(!mat)
                    {
                        mat=new Material(materials[j]);
                        if(!mat.HasProperty("_EmissionColor"))
                        {
                            var lit=Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                            if(!lit) throw new Exception("Lit shader missing: "+r.name);
                            mat.shader=lit;
                        }
                        AssetDatabase.CreateAsset(mat,path);
                    }
                    Undo.RecordObject(mat,"GW emission");
                    mat.EnableKeyword("_EMISSION");
                    if(id >= 2)
                    {
                        if(mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor",color);
                        if(mat.HasProperty("_Color")) mat.SetColor("_Color",color);
                    }
                    if(mat.HasProperty("_EmissionMap")) mat.SetTexture("_EmissionMap",null);
                    mat.SetColor("_EmissionColor",color.linear*(id<2?4.56f:id<4?3.36f:5.28f)); // +20%
                    mat.globalIlluminationFlags=MaterialGlobalIlluminationFlags.BakedEmissive;
                    mat.doubleSidedGI=true;
                    EditorUtility.SetDirty(mat);
                    materials[j]=mat;
                }
                Undo.RecordObject(r,"GW materials");
                r.sharedMaterials=materials;
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                int count=0;
                foreach(var pos in Positions(r,id>=4))
                {
                    var go=new GameObject(r.name+"_"+(++count));
                    go.transform.SetParent(root.transform,false);
                    go.transform.position=pos;
                    var light=go.AddComponent<Light>();
                    light.type=LightType.Point;
                    light.lightmapBakeType=LightmapBakeType.Baked;
                    light.color=color;
                    light.intensity=id<2?3.75f:id<4?2.95f:4.2f; // 약 +17~18%
                    light.range=id<4?5.04f:4.03f; // +12% (수신 반경 6m 안)
                    light.shadows=LightShadows.Soft;
                    points.Add(pos);
                }
            }
            foreach(var r in all)
                if(r && Active(r) && !receivers.Contains(r) && Structural(r) &&
                   points.Any(p=>r.bounds.SqrDistance(p)<36f)) receivers.Add(r);
            // UV2 없는 큰 메시는 펼치는 데 수십 분 걸려 에디터가 멈춤: 라이트맵 대상에서 빼고 지금처럼 실시간 조명만 받음
            var heavy=receivers.Where(r=>!found.Contains(r) && TooHeavy(r)).ToArray();
            foreach(var r in heavy) receivers.Remove(r);
            if(heavy.Length>0) Debug.Log("[GW] UV2 없는 큰 메시 "+heavy.Length+"개 제외: "+string.Join(", ",heavy.Select(r=>r.name+"("+r.GetComponent<MeshFilter>().sharedMesh.vertexCount+")")));
            foreach(var r in receivers) Prepare(r,dir);
            string settingsPath=dir+"/BakeSettings.lighting";
            var settings=AssetDatabase.LoadAssetAtPath<LightingSettings>(settingsPath);
            if(!settings)
            {
                settings=Lightmapping.TryGetLightingSettings(out var existing) && existing ?
                    Object.Instantiate(existing) : new LightingSettings();
                AssetDatabase.CreateAsset(settings,settingsPath);
            }
            settings.bakedGI=true;
            EditorUtility.SetDirty(settings);
            Lightmapping.lightingSettings=settings;
            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            if(!EditorSceneManager.SaveScene(scene)) throw new Exception("씬 저장 실패");
            Debug.Log($"[GW] {found.Length} meshes, {points.Count} baked lights, {receivers.Count} GI renderers");
            // 백그라운드 베이크: 그동안 에디터를 쓸 수 있음. 끝나면 Finish 가 저장·확인
            _pending=receivers.ToArray();
            _scenePath=scene.path;
            _backup=backup;
            Lightmapping.bakeCompleted-=Finish;
            Lightmapping.bakeCompleted+=Finish;
            if(!Lightmapping.BakeAsync()) { Lightmapping.bakeCompleted-=Finish; throw new Exception("베이크를 시작하지 못했습니다. Lighting 창과 Console을 확인하세요."); }
            Debug.Log("[GW] BAKE STARTED (background)");
        }
        catch(Exception ex){Debug.LogException(ex); Problem("완료되지 않았습니다. Console과 백업을 확인하세요.\n"+backup+"\n"+ex.Message);}
        finally{Undo.CollapseUndoOperations(group);}
    }

    const int MaxUnwrapVertices = 20000;
    static MeshRenderer[] _pending;
    static string _scenePath, _backup;

    static bool TooHeavy(MeshRenderer r)
    {
        var mesh=r.GetComponent<MeshFilter>().sharedMesh;
        return !mesh.HasVertexAttribute(VertexAttribute.TexCoord1) && mesh.vertexCount>MaxUnwrapVertices;
    }

    static void Finish()
    {
        Lightmapping.bakeCompleted-=Finish;
        try
        {
            var scene=SceneManager.GetActiveScene();
            if(scene.path!=_scenePath) throw new Exception("베이크 중 씬이 바뀌었습니다: "+scene.path);
            AssetDatabase.SaveAssets();
            if(!EditorSceneManager.SaveScene(scene)) throw new Exception("베이크 후 씬 저장 실패");
            var maps=LightmapSettings.lightmaps;
            var bad=(_pending??new MeshRenderer[0]).Where(r=>!r || r.lightmapIndex<0 || r.lightmapIndex>=maps.Length || !maps[r.lightmapIndex].lightmapColor).ToArray();
            if(maps.Length==0 || bad.Length>0) throw new Exception("라이트맵 확인 필요: "+string.Join(", ",bad.Select(r=>r?r.name:"missing")));
            Debug.Log("[GW] BAKE OK | 10/10 names | Lightmaps "+maps.Length+" | "+scene.path);
        }
        catch(Exception ex){Debug.LogException(ex); Problem("완료되지 않았습니다. Console과 백업을 확인하세요.\n"+_backup+"\n"+ex.Message);}
        finally{_pending=null;}
    }

    static bool Active(MeshRenderer r) => r.enabled && r.gameObject.activeInHierarchy &&
        r.TryGetComponent<MeshFilter>(out var f) && f.sharedMesh;
    static bool Structural(MeshRenderer r)
    {
        if(r.GetComponentInParent<Rigidbody>() || r.GetComponentInParent<Animator>() || r.GetComponentInParent<Animation>()) return false;
        bool module=false;
        for(var t=r.transform;t;t=t.parent)
        {
            var n=t.name.ToLowerInvariant();
            if(n.Contains("moving") || n.Contains("animated") || n.Contains("door") || n.Contains("lift") || n.Contains("press_ram") || n.Contains("rising")) return false;
            module |= n.StartsWith("modulepart_") || n.Contains("staticgeometry") || n.StartsWith("gw_s1_");
        }
        return module;
    }
    static IEnumerable<Vector3> Positions(MeshRenderer r,bool lens)
    {
        if(lens){ yield return r.bounds.center+Vector3.up*(r.bounds.extents.y+.16f); yield break; }
        // Sample the actual mesh so disconnected strips do not illuminate their empty midpoint.
        var mesh=r.GetComponent<MeshFilter>().sharedMesh;
        var verts=new Vector3[mesh.vertexCount];
        using(var data=MeshUtility.AcquireReadOnlyMeshData(mesh))
        using(var temp=new Unity.Collections.NativeArray<Vector3>(mesh.vertexCount,Unity.Collections.Allocator.Temp))
        {
            data[0].GetVertices(temp);
            temp.CopyTo(verts);
        }
        if(verts.Length==0) throw new Exception("Empty mesh "+r.name);
        var chosen=new List<Vector3>();
        int stride=Math.Max(1,verts.Length/1200);
        for(int j=0;j<verts.Length;j+=stride)
        {
            var p=r.transform.TransformPoint(verts[j]);
            if(chosen.Any(q=>(p-q).sqrMagnitude<12.25f)) continue;
            chosen.Add(p);
            yield return p+Vector3.up*.32f;
            if(chosen.Count>=18) yield break;
        }
    }

    static void Prepare(MeshRenderer r,string dir)
    {
        var f=r.GetComponent<MeshFilter>();
        var src=f.sharedMesh;
        if(!src.HasVertexAttribute(VertexAttribute.TexCoord1))
        {
            string path=dir+"/UV_"+GlobalObjectId.GetGlobalObjectIdSlow(src)+".asset";
            var mesh=AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if(!mesh)
            {
                mesh=Object.Instantiate(src);
                if(!Unwrapping.GenerateSecondaryUVSet(mesh)) throw new Exception("UV2 오류 "+r.name);
                AssetDatabase.CreateAsset(mesh,path);
            }
            Undo.RecordObject(f,"GW UV2");
            f.sharedMesh=mesh;
            PrefabUtility.RecordPrefabInstancePropertyModifications(f);
        }
        Undo.RecordObject(r.gameObject,"GW GI");
        GameObjectUtility.SetStaticEditorFlags(r.gameObject,GameObjectUtility.GetStaticEditorFlags(r.gameObject)|StaticEditorFlags.ContributeGI);
        Undo.RecordObject(r,"GW lightmap");
        r.receiveGI=ReceiveGI.Lightmaps;
        if(r.scaleInLightmap<=0) r.scaleInLightmap=1;
        PrefabUtility.RecordPrefabInstancePropertyModifications(r.gameObject);
        PrefabUtility.RecordPrefabInstancePropertyModifications(r);
    }
    static void CopyTree(string from,string to)
    {
        Directory.CreateDirectory(to);
        foreach(var file in Directory.GetFiles(from)) File.Copy(file,Path.Combine(to,Path.GetFileName(file)));
        foreach(var child in Directory.GetDirectories(from)) CopyTree(child,Path.Combine(to,Path.GetFileName(child)));
    }
    static void Problem(string msg){Debug.LogError("[GW] "+msg);} // 확인 창은 원격 실행 때 에디터를 막아 Console 로만 알림
}
