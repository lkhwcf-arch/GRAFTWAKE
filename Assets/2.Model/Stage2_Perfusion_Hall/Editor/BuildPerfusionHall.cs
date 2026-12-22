using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

public static class BuildPerfusionHall
{
    const string Folder="Assets/2.Model/Stage2_Perfusion_Hall";
    const string DeckPrefab="Assets/2.Model/Stage2_Perfusion_Docking/Stage2_Perfusion_Docking.prefab";
    const string HallPrefab=Folder+"/Stage2_Perfusion_Hall.prefab";
    const string PreviewScene="Assets/1.Scene/Review/Stage2_Perfusion_Hall_Preview.unity";

    [MenuItem("Tools/GRAFTWAKE/Open Full Stage 2 Preview")]
    static void Open()
    {
        if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            EditorSceneManager.OpenScene(PreviewScene);
    }

    public static void Build()
    {
        var deck=AssetDatabase.LoadAssetAtPath<GameObject>(DeckPrefab);
        Require(deck,"The docking-floor prefab is missing.");
        var textureMaps=ReadMaps();
        var palette=ReadPalette();
        var stageMaterials=new Dictionary<string,Material>();
        if(!AssetDatabase.IsValidFolder(Folder+"/Materials"))
            AssetDatabase.CreateFolder(Folder,"Materials");
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        var root=new GameObject("Stage 2 | Perfusion Hall");
        var arena=(GameObject)PrefabUtility.InstantiatePrefab(deck,root.transform);
        var floor=arena.GetComponent<PerfusionDockController>();
        SetCeramicFinish(arena);
        var envelope=new GameObject("Hall architecture").transform;
        envelope.SetParent(root.transform,false);
        GameObject entry=null,exit=null;
        AnimationClip entryClip=null,exitClip=null;
        var modelPaths=Directory.GetFiles(Folder+"/Modules","*.fbx").OrderBy(p=>p,StringComparer.Ordinal).ToArray();
        foreach(string raw in modelPaths)
        {
            string path=raw.Replace('\\','/');
            string label=Path.GetFileNameWithoutExtension(path);
            bool doors=label=="Entry_Doors"||label=="Exit_Doors";
            ConfigureImporter(path,doors);
            var asset=AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Require(asset,"Failed to import "+label);
            var prefab=(GameObject)PrefabUtility.InstantiatePrefab(asset,envelope);
            PrefabUtility.UnpackPrefabInstance(prefab,PrefabUnpackMode.Completely,InteractionMode.AutomatedAction);
            prefab.transform.localRotation=Quaternion.Euler(0,180,0);
            if(label.StartsWith("OnDeck_",StringComparison.Ordinal))
            {
                string name=label.Substring("OnDeck_".Length).Split('_')[0]+" deck";
                var mount=arena.transform.Find(name);
                Require(mount,"Cannot attach deck fittings to "+name);
                prefab.transform.SetParent(mount,true);
            }
            int count=BindMaterials(prefab,textureMaps,palette,stageMaterials);
            Debug.Log($"GRAFTWAKE_HALL_MODULE {label} {count} renderers");
            if(!doors) continue;
            var motion=AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                .FirstOrDefault(c=>c.legacy&&!c.name.StartsWith("__preview__",StringComparison.Ordinal));
            Require(motion,"Missing motion for "+label);
            var animation=prefab.GetComponent<Animation>();
            if(animation) animation.enabled=false;
            CheckDoor(prefab,motion);
            if(label=="Entry_Doors"){entry=prefab;entryClip=motion;}
            else{exit=prefab;exitClip=motion;}
        }
        Require(entry&&exit,"The entry and departure doors must both exist.");
        var renderers=root.GetComponentsInChildren<MeshRenderer>();
        Require(renderers.Length>=1100&&stageMaterials.Count>=30,"Too much of the hall is missing.");
        int textured=renderers.Count(r=>r.sharedMaterials.Any(m=>m&&m.GetTexture("_BaseMap")));
        string[] requiredTextureMaterials={"tripowestfiltrationbuilding","tripoeastreturnbuilding",
            "s2steampunkcanister3dmodel","s2platformstage3dmodel","s2scifiportal3dmodel","s2mechanicalbook3dmodel"};
        Require(textured>=14 && requiredTextureMaterials.All(key=>
            stageMaterials.TryGetValue(key,out var material) && material.GetTexture("_BaseMap")),
            "Major landmark textures did not bind. Textured renderers: "+textured);
        var westTank=envelope.Find("West_Tank");
        var eastTank=envelope.Find("East_Tank");
        Require(westTank&&eastTank&&envelope.Find("Entry_Bridge")&&envelope.Find("Exit_Bridge")&&
            envelope.Find("West_Filtration")&&envelope.Find("East_Return"),"Major landmarks are missing.");
        Require(westTank.GetComponentInChildren<MeshRenderer>().bounds.center.x<-10 &&
                eastTank.GetComponentInChildren<MeshRenderer>().bounds.center.x>10,"Tank alignment is reversed.");
        floor.SamplePreview(44);
        Require(!floor.IsWalkable(root.transform.TransformPoint(new Vector3(13,0,10)))&&
            floor.IsWalkable(root.transform.position),"The assembled hall did not shrink.");
        floor.SamplePreview(0);
        root.AddComponent<PerfusionHallTextureBindings>();
        var saved=PrefabUtility.SaveAsPrefabAssetAndConnect(root,HallPrefab,InteractionMode.AutomatedAction);
        Require(saved,"Failed to save the assembled hall prefab.");
        var preview=new GameObject("Wave and Door Preview").AddComponent<PerfusionHallPreview>();
        var serialized=new SerializedObject(preview);
        Set(serialized,"floor",floor);
        Set(serialized,"entryDoors",entry);
        Set(serialized,"exitDoors",exit);
        Set(serialized,"entryMotion",entryClip);
        Set(serialized,"exitMotion",exitClip);
        serialized.ApplyModifiedPropertiesWithoutUndo();
        SetupView();
        AssetDatabase.SaveAssets();
        Require(EditorSceneManager.SaveScene(scene,PreviewScene),"Failed to save the full stage scene.");
        Debug.Log($"GRAFTWAKE_STAGE2_FULL_PASS {modelPaths.Length} modules / {renderers.Length} renderers / {textured} textured / 2 door clips");
    }

    static void ConfigureImporter(string path,bool doors)
    {
        var importer=(ModelImporter)AssetImporter.GetAtPath(path);
        var type=doors?ModelImporterAnimationType.Legacy:ModelImporterAnimationType.None;
        if(importer.bakeAxisConversion || !importer.preserveHierarchy || importer.importAnimation!=doors ||
            importer.animationType!=type)
        {
            importer.bakeAxisConversion=false;
            importer.preserveHierarchy=true;
            importer.importAnimation=doors;
            importer.animationType=type;
            importer.SaveAndReimport();
        }
    }

    static void CheckDoor(GameObject doors,AnimationClip clip)
    {
        var leaf=doors.GetComponentsInChildren<MeshRenderer>().First().transform;
        clip.SampleAnimation(doors,0);
        var closed=leaf.position;
        clip.SampleAnimation(doors,clip.length);
        Require(Vector3.Distance(closed,leaf.position)>.55f,"Door leaf has no travel: "+doors.name);
        clip.SampleAnimation(doors,0);
    }

    static Dictionary<string,Dictionary<string,Texture2D>> ReadMaps()
    {
        var maps=new Dictionary<string,Dictionary<string,Texture2D>>();
        foreach(var line in File.ReadLines(Folder+"/Texture_Materials.csv").Skip(1))
        {
            var fields=line.Split(',');
            if(fields.Length!=4) continue;
            string key=Key(fields[0]),type=fields[1],path=Folder+"/"+fields[2];
            var importer=(TextureImporter)AssetImporter.GetAtPath(path);
            Require(importer,"Missing texture "+fields[2]);
            bool srgb=fields[3]=="sRGB";
            var textureType=type=="Normal"?TextureImporterType.NormalMap:TextureImporterType.Default;
            if(importer.sRGBTexture!=srgb || importer.textureType!=textureType || importer.isReadable)
            {
                importer.textureType=textureType;
                importer.sRGBTexture=srgb;
                importer.isReadable=false;
                importer.SaveAndReimport();
            }
            if(!maps.TryGetValue(key,out var byType)) maps[key]=byType=new Dictionary<string,Texture2D>();
            byType[type]=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
        return maps;
    }

    static Dictionary<string,(Color color,float smooth,Color emission)> ReadPalette()
    {
        var palette=new Dictionary<string,(Color,float,Color)>();
        foreach(var line in File.ReadLines(Folder+"/Blender_Palette.csv").Skip(1))
        {
            var fields=line.Split(',');
            if(fields.Length!=8) continue;
            float F(int i)=>float.Parse(fields[i],CultureInfo.InvariantCulture);
            palette[Key(fields[0])]=(new Color(F(1),F(2),F(3)),F(4),new Color(F(5),F(6),F(7)));
        }
        return palette;
    }

    static int BindMaterials(GameObject root,Dictionary<string,Dictionary<string,Texture2D>> maps,
        Dictionary<string,(Color color,float smooth,Color emission)> palette,Dictionary<string,Material> cache)
    {
        var renderers=root.GetComponentsInChildren<MeshRenderer>();
        var shader=Shader.Find("Universal Render Pipeline/Lit");
        Require(shader,"URP Lit shader is missing.");
        foreach(var renderer in renderers)
        {
            var slots=renderer.sharedMaterials;
            for(int i=0;i<slots.Length;i++)
            {
                if(!slots[i]) continue;
                string key=Key(slots[i].name);
                if(cache.TryGetValue(key,out var known)){ slots[i]=known; continue; }
                string path=Folder+"/Materials/"+key+".mat";
                var material=AssetDatabase.LoadAssetAtPath<Material>(path);
                if(!material){ material=new Material(shader); AssetDatabase.CreateAsset(material,path); }
                material.shader=shader;
                if(palette.TryGetValue(key,out var p))
                {
                    material.color=p.color;
                    material.SetFloat("_Smoothness",p.smooth);
                    if(p.emission.maxColorComponent>.01f)
                    {
                        material.EnableKeyword("_EMISSION");
                        material.SetColor("_EmissionColor",p.emission);
                    }
                }
                else material.color=slots[i].color;
                if(maps.TryGetValue(key,out var textures))
                {
                    if(textures.TryGetValue("Base Color",out var albedo))
                    {
                        material.SetTexture("_BaseMap",albedo);
                        material.color=Color.white;
                    }
                    if(textures.TryGetValue("Normal",out var normal))
                    {
                        material.SetTexture("_BumpMap",normal);
                        material.SetFloat("_BumpScale",.6f);
                        material.EnableKeyword("_NORMALMAP");
                    }
                    material.SetTexture("_MetallicGlossMap",null);
                    material.DisableKeyword("_METALLICSPECGLOSSMAP");
                    material.SetFloat("_Metallic",.14f);
                }
                EditorUtility.SetDirty(material);
                slots[i]=cache[key]=material;
            }
            renderer.sharedMaterials=slots;
        }
        return renderers.Length;
    }

    static void SetCeramicFinish(GameObject arena)
    {
        var surfaces=arena.GetComponentsInChildren<MeshRenderer>()
            .Where(r=>r.name.StartsWith("S2DeckSurface_",StringComparison.Ordinal)).ToArray();
        Require(surfaces.Length==7,"The assembled floor should have seven ceramic surfaces.");
        string path=Folder+"/Materials/DeckCeramic.mat";
        var material=AssetDatabase.LoadAssetAtPath<Material>(path);
        if(!material)
        {
            material=new Material(surfaces[0].sharedMaterial);
            AssetDatabase.CreateAsset(material,path);
        }
        material.CopyPropertiesFromMaterial(surfaces[0].sharedMaterial);
        material.SetTexture("_MetallicGlossMap",null);
        material.DisableKeyword("_METALLICSPECGLOSSMAP");
        material.SetFloat("_Metallic",.06f);
        material.SetFloat("_Smoothness",.35f);
        material.SetFloat("_BumpScale",.58f);
        EditorUtility.SetDirty(material);
        foreach (var surface in surfaces)
        {
            surface.sharedMaterial=material;
            PrefabUtility.RecordPrefabInstancePropertyModifications(surface);
        }
    }


    static void SetupView()
    {
        var camera=new GameObject("Gameplay Camera").AddComponent<Camera>();
        camera.tag="MainCamera";
        camera.transform.position=new Vector3(23,54,-34);
        camera.transform.LookAt(new Vector3(0,0,1.5f));
        camera.orthographic=true;
        camera.orthographicSize=23;
        camera.clearFlags=CameraClearFlags.SolidColor;
        camera.backgroundColor=new Color(.025f,.061f,.068f);
        camera.farClipPlane=230;
        RenderSettings.ambientMode=AmbientMode.Flat;
        RenderSettings.ambientLight=new Color(.46f,.53f,.54f);
        AddLight("Neutral key",new Vector3(52,-35,0),new Color(.96f,.99f,1),1.58f,LightShadows.Soft);
        AddLight("Teal bounce",new Vector3(30,155,0),new Color(.51f,.91f,.88f),.32f,LightShadows.None);
    }

    static void AddLight(string name,Vector3 rotation,Color color,float energy,LightShadows shadow)
    {
        var light=new GameObject(name).AddComponent<Light>();
        light.transform.rotation=Quaternion.Euler(rotation);
        light.type=LightType.Directional;
        light.color=color;
        light.intensity=energy;
        light.shadows=shadow;
    }

    static void Set(SerializedObject settings,string name,Object value) =>
        settings.FindProperty(name).objectReferenceValue=value;
    static string Key(string text)=>new string(text.ToLowerInvariant()
        .Where(c=>(c>='a'&&c<='z')||(c>='0'&&c<='9')).ToArray());
    static void Require(bool test,string message)
    {
        if(!test) throw new InvalidOperationException(message);
    }
}
