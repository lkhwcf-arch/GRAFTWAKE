using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

public static class BuildPerfusionDock
{
    const string Folder="Assets/2.Model/Stage2_Perfusion_Docking";
    const string Art=Folder+"/Perfusion_Transfer_Deck.fbx";
    const string PrefabPath=Folder+"/Stage2_Perfusion_Docking.prefab";
    const string PartsPath=Folder+"/Parts";
    const string ScenePath="Assets/1.Scene/Review/Stage2_Perfusion_Docking_Preview.unity";
    static readonly string[] Fixed={"Spine","WestLanding","EastLanding"};
    static readonly string[] Moving={"Southwest","Southeast","Northwest","Northeast"};

    [MenuItem("Tools/GRAFTWAKE/Rebuild Stage 2 Docking Prefab")]
    public static void Build()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var model=(ModelImporter)AssetImporter.GetAtPath(Art);
        Require(model,"Stage 2 floor FBX is missing.");
        if(model.bakeAxisConversion || !model.preserveHierarchy || model.importAnimation)
        {
            model.bakeAxisConversion=false;
            model.preserveHierarchy=true;
            model.importAnimation=false;
            model.SaveAndReimport();
        }
        var prefab=AssetDatabase.LoadAssetAtPath<GameObject>(Art);
        Require(prefab,"Stage 2 floor FBX did not import.");
        var shader=Shader.Find("Universal Render Pipeline/Lit");
        Require(shader,"Project URP Lit shader is missing.");
        var ceramic=Finish("Ceramic",shader,Color.white,.25f,.46f);
        ceramic.SetTexture("_BaseMap",Texture("BaseColor",false,false));
        ceramic.SetTexture("_BumpMap",Texture("Normal",true,false));
        ceramic.EnableKeyword("_NORMALMAP");
        ceramic.SetTexture("_MetallicGlossMap",Texture("MetallicSmoothness",false,true));
        ceramic.SetFloat("_Metallic",1);
        ceramic.SetFloat("_Smoothness",1);
        ceramic.EnableKeyword("_METALLICSPECGLOSSMAP");
        var steel=Finish("Steel",shader,new Color(.13f,.18f,.18f),.64f,.46f);
        var bronze=Finish("Bronze",shader,new Color(.36f,.24f,.125f),.58f,.43f);
        var ready=Finish("Docked",shader,new Color(.04f,.23f,.18f),.18f,.43f,new Color(.02f,.32f,.22f));
        var caution=Finish("Warning",shader,new Color(.79f,.27f,.035f),.18f,.43f,new Color(1.2f,.26f,.025f));

        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        if(!AssetDatabase.IsValidFolder(PartsPath)) AssetDatabase.CreateFolder(Folder,"Parts");
        var root=new GameObject("Stage 2 | Perfusion Docking Floor");
        var data=root.AddComponent<PerfusionDockController>();
        var art=Object.Instantiate(prefab,root.transform);
        art.transform.localRotation=Quaternion.Euler(0,180,0);
        var groupNames=Fixed.Concat(Moving).ToArray();
        var groups=art.GetComponentsInChildren<Transform>()
            .Where(t=>t.name.StartsWith("S2Dock_",StringComparison.Ordinal))
            .ToDictionary(t=>t.name.Substring("S2Dock_".Length),StringComparer.Ordinal);
        Require(groups.Count==7&&groupNames.All(groups.ContainsKey),"Expected seven FBX deck sections.");
        foreach(var mesh in art.GetComponentsInChildren<MeshRenderer>())
        {
            var original=mesh.sharedMaterial;
            mesh.sharedMaterial=mesh.name.StartsWith("S2DeckSurface_",StringComparison.Ordinal)
                ?ceramic:original!=null&&original.name.Contains("Bronze",StringComparison.OrdinalIgnoreCase)?bronze:steel;
        }
        var moving=new Transform[4];
        var lamps=new Renderer[4];
        var colliders=new BoxCollider[4];
        var fixedFloor=new GameObject("Fixed floor");
        fixedFloor.transform.SetParent(root.transform,false);
        for(int i=0;i<groupNames.Length;i++)
        {
            string label=groupNames[i];
            var group=groups[label];
            var surface=group.GetComponentsInChildren<MeshRenderer>().Single(r=>r.name.StartsWith("S2DeckSurface_"));
            var bounds=surface.bounds;
            Debug.Log($"GRAFTWAKE_STAGE2_SECTION {label} center {bounds.center} extent {bounds.size} top {bounds.max.y:F3}");
            Require(Mathf.Abs(bounds.max.y)<.35f,"Incorrect deck elevation for "+label);
            var pivot=new GameObject(label+" deck").transform;
            pivot.SetParent(i<3?fixedFloor.transform:root.transform,false);
            pivot.localPosition=new Vector3(bounds.center.x,0,bounds.center.z);
            group.SetParent(pivot,true);
            var collider=pivot.gameObject.AddComponent<BoxCollider>();
            collider.center=new Vector3(0,-.34f,0);
            collider.size=new Vector3(bounds.size.x,.68f,bounds.size.z);
            if(i<3) continue;
            int slot=i-3;
            float side=slot%2==0?-1:1;
            float direction=slot<2?-1:1;
            Require(Mathf.Sign(bounds.center.x)==side && Mathf.Sign(bounds.center.z)==direction &&
                bounds.size.x>10 && bounds.size.z>10,"Incorrect floor quadrant for "+label);
            moving[slot]=pivot;
            colliders[slot]=collider;
            Require(PrefabUtility.SaveAsPrefabAssetAndConnect(pivot.gameObject,PartsPath+"/"+label+".prefab",
                InteractionMode.AutomatedAction),"Could not save corner prefab "+label);
            var line=GameObject.CreatePrimitive(PrimitiveType.Cube);
            line.name=label+" docking signal";
            line.transform.SetParent(root.transform,false);
            line.transform.localPosition=new Vector3(side*6.29f,.025f,direction*9.75f);
            line.transform.localScale=new Vector3(.15f,.024f,9.7f);
            Object.DestroyImmediate(line.GetComponent<Collider>());
            lamps[slot]=line.GetComponent<MeshRenderer>();
            lamps[slot].sharedMaterial=ready;
        }
        Require(PrefabUtility.SaveAsPrefabAssetAndConnect(fixedFloor,PartsPath+"/FixedFloor.prefab",
            InteractionMode.AutomatedAction),"Could not save fixed floor prefab.");
        Object.DestroyImmediate(art);
        var settings=new SerializedObject(data);
        Assign(settings,"cornerDecks",moving);
        Assign(settings,"cornerColliders",colliders);
        Assign(settings,"dockingSignals",lamps);
        settings.FindProperty("dockedMaterial").objectReferenceValue=ready;
        settings.FindProperty("warningMaterial").objectReferenceValue=caution;
        settings.ApplyModifiedPropertiesWithoutUndo();

        // Validate the same authored prefab geometry and collider transitions used in the project.
        data.SamplePreview(0);
        Require(colliders.All(c=>c.enabled) && data.IsWalkable(new Vector3(13,0,10)),"Full deck must be connected.");
        data.SamplePreview(44);
        Require(colliders.All(c=>!c.enabled && c.transform.localPosition.y<-9.8f) &&
                !data.IsWalkable(new Vector3(13,0,10)) && data.IsWalkable(Vector3.zero),"Cross state failed.");
        data.SamplePreview(90);
        Require(colliders[0].enabled && colliders[3].enabled && !colliders[1].enabled && !colliders[2].enabled,
            "First diagonal state failed.");
        data.SamplePreview(140);
        Require(!colliders[0].enabled && !colliders[3].enabled && colliders[1].enabled && colliders[2].enabled,
            "Second diagonal state failed.");
        data.SamplePreview(175);
        Require(colliders.All(c=>c.enabled),"All deck colliders should return before the exit.");
        var saved=PrefabUtility.SaveAsPrefabAsset(root,PrefabPath);
        Require(saved,"Could not save Stage 2 Floor prefab.");
        Object.DestroyImmediate(root);
        var preview=(GameObject)PrefabUtility.InstantiatePrefab(saved,scene);
        settings=new SerializedObject(preview.GetComponent<PerfusionDockController>());
        settings.FindProperty("previewOnPlay").boolValue=true;
        settings.ApplyModifiedPropertiesWithoutUndo();
        PreviewCamera();
        AssetDatabase.SaveAssets();
        Require(EditorSceneManager.SaveScene(scene,ScenePath),"Could not save Stage 2 preview scene.");
        Debug.Log("GRAFTWAKE_STAGE2_PASS 7 textured deck sections, 4 moving floor colliders, 5 validated layouts.");
    }

    static Texture2D Texture(string name,bool normal,bool linear)
    {
        var path=Folder+"/Textures/"+name+(name=="MetallicSmoothness"?".png":".jpg");
        var importer=(TextureImporter)AssetImporter.GetAtPath(path);
        Require(importer,"Missing "+name+" texture.");
        var type=normal?TextureImporterType.NormalMap:TextureImporterType.Default;
        if(importer.textureType!=type || importer.sRGBTexture==linear)
        {
            importer.textureType=type;
            importer.sRGBTexture=!linear;
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Material Finish(string name,Shader shader,Color color,float metallic,float smooth,Color emission=default)
    {
        string path=Folder+"/"+name+".mat";
        var material=AssetDatabase.LoadAssetAtPath<Material>(path);
        if(!material) { material=new Material(shader); AssetDatabase.CreateAsset(material,path); }
        material.shader=shader;
        material.color=color;
        material.SetFloat("_Metallic",metallic);
        material.SetFloat("_Smoothness",smooth);
        if(emission.maxColorComponent>0)
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor",emission);
        }
        EditorUtility.SetDirty(material);
        return material;
    }

    static void PreviewCamera()
    {
        var camera=new GameObject("Gameplay Preview Camera").AddComponent<Camera>();
        camera.transform.position=new Vector3(22,50,-33);
        camera.transform.LookAt(Vector3.zero);
        camera.orthographic=true;
        camera.orthographicSize=22;
        camera.clearFlags=CameraClearFlags.SolidColor;
        camera.backgroundColor=new Color(.022f,.05f,.055f);
        camera.tag="MainCamera";
        RenderSettings.ambientMode=AmbientMode.Flat;
        RenderSettings.ambientLight=new Color(.62f,.68f,.69f);
        var key=new GameObject("Overhead Light").AddComponent<Light>();
        key.type=LightType.Directional;
        key.color=new Color(1,.94f,.83f);
        key.intensity=1.9f;
        key.transform.rotation=Quaternion.Euler(53,-35,0);
    }

    static void Assign(SerializedObject settings,string name,Object[] values)
    {
        var property=settings.FindProperty(name);
        property.arraySize=values.Length;
        for(int i=0;i<values.Length;i++) property.GetArrayElementAtIndex(i).objectReferenceValue=values[i];
    }

    static void Require(bool value,string reason)
    {
        if(!value) throw new InvalidOperationException(reason);
    }
}
