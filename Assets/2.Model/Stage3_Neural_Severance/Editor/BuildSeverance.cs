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

public static class BuildSeverance
{
    const string Folder="Assets/2.Model/Stage3_Neural_Severance";
    const string DeckPrefab="Assets/2.Model/Stage2_Perfusion_Docking/Stage2_Perfusion_Docking.prefab";
    const string HallPrefab=Folder+"/Stage3_Neural_Severance.prefab";
    const string PreviewScene="Assets/1.Scene/Review/Stage3_Neural_Severance_Preview.unity";

    [MenuItem("Tools/GRAFTWAKE/Open Full Stage 3 Preview")]
    static void Open()
    {
        if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            EditorSceneManager.OpenScene(PreviewScene);
    }

    public static void Build()
    {
        var textureMaps=ReadMaps();
        var palette=ReadPalette();
        var materials=new Dictionary<string,Material>();
        if(!AssetDatabase.IsValidFolder(Folder+"/Materials")) AssetDatabase.CreateFolder(Folder,"Materials");
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        var root=new GameObject("Stage 3 | Neural Severance");
        var modules=new List<GameObject>();
        var motions=new List<AnimationClip>();
        var paths=Directory.GetFiles(Folder+"/Modules","*.fbx").OrderBy(p=>p,StringComparer.Ordinal).ToArray();
        foreach(var raw in paths)
        {
            string path=raw.Replace(Path.DirectorySeparatorChar,'/');
            string label=Path.GetFileNameWithoutExtension(path);
            bool animated=label.StartsWith("Motion_",StringComparison.Ordinal);
            ConfigureImporter(path,animated);
            var asset=AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Require(asset,"Missing stage module "+label);
            var part=(GameObject)PrefabUtility.InstantiatePrefab(asset,root.transform);
            PrefabUtility.UnpackPrefabInstance(part,PrefabUnpackMode.Completely,InteractionMode.AutomatedAction);
            part.transform.localRotation=Quaternion.Euler(0,180,0);
            BindMaterials(part,textureMaps,palette,materials);
            if(!animated) continue;
            var clip=AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                .FirstOrDefault(x=>x.legacy&&!x.name.StartsWith("__preview__",StringComparison.Ordinal));
            Require(clip&&clip.length>7f,"Missing or truncated motion "+label);
            var animation=part.GetComponent<Animation>();
            if(animation) animation.enabled=false;
            modules.Add(part);
            motions.Add(clip);
        }
        var preview=new GameObject("Stage 3 Motion Preview").AddComponent<SeverancePreview>();
        var so=new SerializedObject(preview);
        SetArray(so,"modules",modules.ToArray());
        SetArray(so,"motions",motions.ToArray());
        so.ApplyModifiedPropertiesWithoutUndo();
        var parts=root.GetComponentsInChildren<Transform>();
        CheckMotion("North | Coupled floor span",110,3f);
        CheckMotion("Guillotine | Moving cutting blade",126,2f);
        CheckMotion("Neural core | East severed branch",153,.5f);
        CheckMotion("Gate | Left sliding relief",153,1f);
        CheckMotion("Freight elevator | Wear deck",209,2f);
        CheckMotion("Lower dock Left shutter",209,1f);
        preview.Sample(0);
        var renderers=root.GetComponentsInChildren<MeshRenderer>();
        int textured=renderers.Count(r=>r.sharedMaterials.Any(m=>m&&m.GetTexture("_BaseMap")));
        Require(renderers.Length>600 && textured>10,"Stage architecture or textures missing.");
        root.AddComponent<SeveranceTextureBindings>();
        Require(PrefabUtility.SaveAsPrefabAssetAndConnect(root,HallPrefab,InteractionMode.AutomatedAction),"Prefab save failed.");
        SetupView();
        AssetDatabase.SaveAssets();
        Require(EditorSceneManager.SaveScene(scene,PreviewScene),"Stage 3 scene save failed.");
        Debug.Log($"GRAFTWAKE_STAGE3_PASS {paths.Length} modules / {modules.Count} animation clips / {renderers.Length} renderers / {textured} textured");

        void CheckMotion(string name,int frame,float minimum)
        {
            string key=Key(name);
            var node=parts.FirstOrDefault(t=>Key(t.name).StartsWith(key,StringComparison.Ordinal));
            Require(node,"Missing animation object "+name+"; available: "+
                string.Join(", ",parts.Where(t=>Key(t.name).Contains(key.Substring(0,5))).Take(15).Select(t=>t.name)));
            preview.Sample(0);
            var start=node.position;
            preview.Sample((frame-1)/motions[0].frameRate);
            Require(Vector3.Distance(start,node.position)>minimum,"Motion not observed for "+name);
        }
    }

    static void SetArray(SerializedObject owner,string name,Object[] values)
    {
        var array=owner.FindProperty(name);
        array.arraySize=values.Length;
        for(int i=0;i<values.Length;i++) array.GetArrayElementAtIndex(i).objectReferenceValue=values[i];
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

    static void SetupView()
    {
        var camera=new GameObject("Gameplay Camera").AddComponent<Camera>();
        camera.tag="MainCamera";
        camera.transform.position=new Vector3(23,54,-34);
        camera.transform.LookAt(new Vector3(0,0,1.5f));
        camera.orthographic=true;
        camera.orthographicSize=21;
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

