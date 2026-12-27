#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Whalebone.Gameplay;
using Whalebone.Systems.Ecology;
using Object=UnityEngine.Object;

/// <summary>Run 只做导入和姿态验证。Bind 单独设置 InitialHarbor 的 marineLife 字段。</summary>
public static class ImportMarine
{
    const string Models="Assets/Art/Models/Animals/";
    const string Albedo="Assets/Art/Textures/Animals/animal_pelagic_v1_albedo.png";
    const string MaterialPath="Assets/Art/Materials/Animals/animal_pelagic_v1.mat";
    const string Prefabs="Assets/Prefabs/Animals/";
    const string CatalogPath="Assets/Settings/Animals/MarineCatalog.asset";
    const string Harbor="Assets/Scenes/InitialHarbor.unity";
    static readonly AnimalKind[] Kinds={AnimalKind.Bottlenose, AnimalKind.ReefShark, AnimalKind.Humpback};
    static readonly string[] Names={"animal_bottlenose_v1","animal_reef_shark_v1","animal_humpback_v1"};
    static readonly string[] Fields={"bottlenose","reefShark","humpback"};
    static readonly float[] Lengths={2.5f,2.4f,11};
    static readonly int[] Counts={2530,3272,12004};

    static void Need(bool ok,string message)
    {
        if (!ok) throw new InvalidOperationException("[Marine] "+message);
    }

    static void Folder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int cut=path.LastIndexOf('/');
        string parent=path.Substring(0,cut);
        Folder(parent);
        Need(!string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent,path.Substring(cut+1))),"Folder "+path);
    }

    static Material Surface()
    {
        Folder("Assets/Art/Materials/Animals");
        Folder("Assets/Prefabs/Animals");
        Folder("Assets/Settings/Animals");
        var settings=AssetImporter.GetAtPath(Albedo) as TextureImporter;
        Need(settings,"Missing "+Albedo);
        settings.textureType=TextureImporterType.Default;
        settings.sRGBTexture=true;
        settings.alphaSource=TextureImporterAlphaSource.None;
        settings.mipmapEnabled=true;
        settings.wrapMode=TextureWrapMode.Clamp;
        settings.anisoLevel=2;
        settings.maxTextureSize=1024;
        settings.textureCompression=TextureImporterCompression.CompressedHQ;
        settings.SaveAndReimport();
        var texture=AssetDatabase.LoadAssetAtPath<Texture2D>(Albedo);
        Need(texture && texture.width==1024 && texture.height==1024,"Atlas size");
        var shader=Shader.Find("Universal Render Pipeline/Lit");
        Need(shader,"URP Lit must be available");
        var material=AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if(!material)
        {
            material=new Material(shader);
            AssetDatabase.CreateAsset(material,MaterialPath);
        }
        material.shader=shader;
        material.SetTexture("_BaseMap",texture);
        material.SetTexture("_MainTex",texture);
        material.SetColor("_BaseColor",Color.white);
        material.SetFloat("_Smoothness",.54f);
        material.SetFloat("_Metallic",0);
        material.SetFloat("_Surface",0);
        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssets();
        return material;
    }

    static GameObject Make(int index,Material material,Scene preview)
    {
        string path=Models+Names[index]+".fbx";
        var importer=AssetImporter.GetAtPath(path) as ModelImporter;
        Need(importer,"Missing "+path);
        importer.globalScale=1;
        importer.useFileScale=true;
        importer.importCameras=false;
        importer.importLights=false;
        importer.importAnimation=false;
        importer.importBlendShapes=true;
        importer.isReadable=false;
        importer.addCollider=false;
        importer.meshCompression=ModelImporterMeshCompression.Off;
        importer.materialImportMode=ModelImporterMaterialImportMode.None;
        importer.SaveAndReimport();
        var instance=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path),preview);
        string destination=Prefabs+Names[index]+".prefab";
        try
        {
            var skin=instance.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
            Need(skin.sharedMesh && skin.sharedMesh.blendShapeCount==12,"12 morphs expected on "+path);
            skin.sharedMaterial=material;
            skin.updateWhenOffscreen=false;
            skin.skinnedMotionVectors=false;
            PrefabUtility.RecordPrefabInstancePropertyModifications(skin);
            PrefabUtility.SaveAsPrefabAsset(instance,destination,out bool success);
            Need(success,"Failed to save "+destination);
        }
        finally { Object.DestroyImmediate(instance); }
        AssetDatabase.ImportAsset(destination,ImportAssetOptions.ForceSynchronousImport);
        return AssetDatabase.LoadAssetAtPath<GameObject>(destination);
    }

    // 预览场景里无骨骼且初始形态权重全零，BakeMesh 返回的 bounds 元数据可能尚未刷新。
    // 中性长度直接取源网格，变形后的包围盒逐顶点重建，空网格仍会拒绝。
    static Bounds Extents(Vector3[] points,int count,string label)
    {
        Need(points.Length==count && count>0, label+" missing vertices "+points.Length+"/"+count);
        var b=new Bounds(points[0],Vector3.zero);
        for(int i=1;i<points.Length;i++)b.Encapsulate(points[i]);
        return b;
    }

    static void Verify(int index,MarineCatalog library,Material material,Scene preview,StringBuilder evidence)
    {
        var kind=Kinds[index];
        float length=Lengths[index];
        var prefab=library.Get(kind);
        Need(prefab,"Unbound species "+kind);
        var instance=(GameObject)PrefabUtility.InstantiatePrefab(prefab,preview);
        var baked=new Mesh();
        try
        {
            var skin=instance.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
            var mesh=skin.sharedMesh;
            Need(mesh && mesh.subMeshCount==1 && mesh.GetIndexCount(0)/3==Counts[index],"Topology "+kind);
            Need(skin.sharedMaterial==material && material.GetTexture("_BaseMap"),"Wet skin "+kind);
            Need(!instance.GetComponentInChildren<Collider>(true),"Visual has a collider "+kind);
            Need(instance.transform.localScale==Vector3.one,"Unit scale "+kind);
            var rest=mesh.vertices;
            var reference=Extents(rest,mesh.vertexCount,kind+" neutral");
            Need(Mathf.Abs(reference.size.z-length)<.003f,"Expected +Z longitudinal axis "+kind+" "+reference);
            Debug.Log("[Marine] "+kind+" source="+reference+" imported="+mesh.bounds+" vertices="+mesh.vertexCount);
            skin.updateWhenOffscreen=true;
            var display=new MarineDisplay(instance.transform,kind);
            int tail=0;
            for(int i=1;i<rest.Length;i++)if(rest[i].z<rest[tail].z)tail=i;
            float lo=float.MaxValue,hi=float.MinValue,offAxis=0;
            Vector3[] first=null;
            float replay=0;
            for(int j=0;j<=48;j++)
            {
                double phase=(j%48)/48d;
                display.SetStroke(phase);
                float sum=0;
                for(int m=0;m<12;m++)sum+=skin.GetBlendShapeWeight(m);
                Need(Mathf.Abs(sum-100)<.01f,"Nonunit motion weights "+kind);
                skin.BakeMesh(baked,false);
                var v=baked.vertices;
                var bounds=Extents(v,mesh.vertexCount,kind+" phase "+phase);
                if(j==0)first=v;
                if(j==48)
                    for(int k=0;k<v.Length;k++) replay=Mathf.Max(replay,(v[k]-first[k]).magnitude);
                var delta=v[tail]-rest[tail];
                float a=index==1 ? delta.x : delta.y;
                lo=Mathf.Min(lo,a);
                hi=Mathf.Max(hi,a);
                offAxis=Mathf.Max(offAxis,Mathf.Abs(index==1 ? delta.y : delta.x));
                Need(skin.localBounds.Contains(bounds.min) && skin.localBounds.Contains(bounds.max),
                    "Bounds "+kind+" "+phase);
            }
            Need(hi-lo>.045f*length && offAxis<.001f && replay<.0001f,"Tail axis or cyclic drift "+kind);
            evidence.AppendLine(FormattableString.Invariant($"{kind},{AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(prefab))},{Counts[index]},{length},{mesh.blendShapeCount},{hi-lo:F6},{offAxis:F7},{replay:F8}"));
        }
        finally
        {
            Object.DestroyImmediate(baked);
            Object.DestroyImmediate(instance);
        }
    }

    static void Report(string text)
    {
        string path=Path.Combine(Application.dataPath,"..","Library","marine-import.csv");
        File.WriteAllText(path,text);
        Debug.Log("[Marine] PASS\n"+text);
    }

    public static void Run()
    {
        var preview=EditorSceneManager.NewPreviewScene();
        try
        {
            var material=Surface();
            var library=AssetDatabase.LoadAssetAtPath<MarineCatalog>(CatalogPath);
            if(!library)
            {
                library=ScriptableObject.CreateInstance<MarineCatalog>();
                AssetDatabase.CreateAsset(library,CatalogPath);
            }
            var imports=new GameObject[Kinds.Length];
            for(int i=0;i<Kinds.Length;i++) imports[i]=Make(i,material,preview);
            const string submergedPath="Assets/Art/Materials/Animals/animal_submerged_v1.mat";
            var shader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/Art/Materials/Animals/MarineShallows.shader");
            Need(shader,"Missing submerged shader");
            if (ShaderUtil.ShaderHasError(shader))
            {
                foreach (var error in ShaderUtil.GetShaderMessages(shader))
                    Debug.LogError($"[Marine] shader {error.file}:{error.line} {error.message}");
                throw new InvalidOperationException("Water material compile failed");
            }
            var underwater=AssetDatabase.LoadAssetAtPath<Material>(submergedPath);
            if (!underwater)
            {
                underwater=new Material(shader);
                AssetDatabase.CreateAsset(underwater,submergedPath);
            }
            underwater.SetTexture("_BaseMap",material.GetTexture("_BaseMap"));
            EditorUtility.SetDirty(underwater);
            var refs=new SerializedObject(library);
            refs.FindProperty("submerged").objectReferenceValue=underwater;
            for(int i=0;i<Kinds.Length;i++)refs.FindProperty(Fields[i]).objectReferenceValue=imports[i];
            refs.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(CatalogPath,ImportAssetOptions.ForceSynchronousImport);
            var loaded=AssetDatabase.LoadAssetAtPath<MarineCatalog>(CatalogPath);
            Need(loaded && !loaded.Get(AnimalKind.Manta),"Unexpected catalog fallback");
            var report=new StringBuilder("species,prefab_guid,triangles,length_m,keys,tail_span_m,cross_motion_m,replay_m\n");
            for(int i=0;i<Kinds.Length;i++) Verify(i,loaded,material,preview,report);
            Report(report.ToString());
        }
        finally {EditorSceneManager.ClosePreviewScene(preview);}
    }

    public static void Bind()
    {
        var catalog=AssetDatabase.LoadAssetAtPath<MarineCatalog>(CatalogPath);
        Need(catalog && Kinds.All(k=>catalog.Get(k)),"ImportMarine.Run must complete first");
        var scene=SceneManager.GetSceneByPath(Harbor);
        bool opened=!scene.IsValid() || !scene.isLoaded;
        if(opened)scene=EditorSceneManager.OpenScene(Harbor,OpenSceneMode.Additive);
        try
        {
            Need(!scene.isDirty,"Scene contains unsaved changes");
            var voyage=scene.GetRootGameObjects().SelectMany(go=>go.GetComponentsInChildren<MonoBehaviour>(true))
                .Single(script=>script && script.GetType().FullName=="Whalebone.Gameplay.HarborVoyage");
            var serialized=new SerializedObject(voyage);
            var field=serialized.FindProperty("marineLife");
            Need(field!=null,"Missing [SerializeField] private MarineCatalog marineLife");
            if(field.objectReferenceValue==catalog)return;
            Need(!field.objectReferenceValue,"Existing catalog differs, preserving that reference");
            field.objectReferenceValue=catalog;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            if (PrefabUtility.IsPartOfPrefabInstance(voyage)) PrefabUtility.RecordPrefabInstancePropertyModifications(voyage);
            EditorSceneManager.MarkSceneDirty(scene);
            Need(EditorSceneManager.SaveScene(scene),"Could not save scene");
            Need(new SerializedObject(voyage).FindProperty("marineLife").objectReferenceValue==catalog,"Missing marineLife");
            Debug.Log("[Marine] bound "+CatalogPath+" to "+Harbor);
        }
        finally {if(opened)EditorSceneManager.CloseScene(scene,true);}
    }

    public static void RunAndBind()
    {
        Run();
        Bind();
    }
}
#endif
