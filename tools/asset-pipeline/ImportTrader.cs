using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Whalebone.Gameplay;
using Object = UnityEngine.Object;

/// <summary>A04-06.3 商人离线导入。只写隔离项目新增的网格、图集与材质。</summary>
public static class ImportTrader
{
    internal const string Model = "crew_trader_v1";
    internal static readonly Color TownDye = new Color(.79f,.305f,.175f);
    internal static readonly Color VillageDye = new Color(.168f,.569f,.545f);
    internal const string ScenePath = "Assets/Scenes/InitialHarbor.unity";
    internal const string MeshPath = "Assets/Art/Models/Crew/"+Model+".asset";
    internal const string Texture = "Assets/Art/Textures/Crew/"+Model+"_albedo.png";
    internal const string Avatar = "Assets/Art/Textures/Crew/"+Model+"_portrait.png";
    internal const string Mat = "Assets/Art/Materials/Harbor/"+Model+"_";
    internal static string Lab => Directory.GetParent(Application.dataPath).Parent.FullName;
    internal static string Report => Path.Combine(Lab,"report");

    internal static void Verify(bool ok,string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    internal static Transform Source(out SerializedObject walker)
    {
        Verify(!Application.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode &&
            Application.isBatchMode && File.Exists(Path.Combine(Lab,".trader-lab")),"Requires isolated editor copy");
        Directory.CreateDirectory(Report);
        EditorSceneManager.OpenScene(ScenePath);
        walker = new SerializedObject(Object.FindFirstObjectByType<HarborWalker>());
        var actor = (Transform)walker.FindProperty("sailor").objectReferenceValue;
        Verify(actor && actor.Find("Human_Mesh") && actor.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length==1,
            "Unexpected source rig");
        return actor;
    }

    /// <summary>读取原占位人体和动作引用，不运行默认开局。</summary>
    public static void Inspect()
    {
        var renderer = Source(out var player).Find("Human_Mesh").GetComponent<SkinnedMeshRenderer>();
        Verify(renderer.bones.Length==41 && renderer.rootBone.name=="Hips" &&
            renderer.bones.Count(t=>t.name=="RightHand")==1,"No right hand target");
        foreach (string field in new[]{"idle","walk","run"})
        {
            var clip = (AnimationClip)player.FindProperty(field).objectReferenceValue;
            Verify(clip && clip.frameRate==24,"Motion input changed");
            Debug.Log($"[Trader] {field} {clip.length:F4}s @ {clip.frameRate}");
        }
    }


    // 交换字段沿用首个角色的 shirt/body，0 号区域对商人表示围裙和系带。
    [Serializable]
    sealed class Payload
    {
        public string[] boneNames;
        public Vector3[] vertices, normals;
        public Vector2[] uv;
        public int[] shirt, body, boneIndices;
        public float[] weights;
    }

    static Texture2D Configure(string path,bool portrait)
    {
        var t=(TextureImporter)AssetImporter.GetAtPath(path);
        Verify(t,"Texture missing "+path);
        t.sRGBTexture=true;
        t.mipmapEnabled=!portrait;
        t.maxTextureSize=portrait ? 512 : 2048;
        t.textureType=portrait ? TextureImporterType.Sprite : TextureImporterType.Default;
        t.alphaSource=portrait ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
        t.alphaIsTransparency=portrait;
        if (portrait)
        {
            t.spriteImportMode=SpriteImportMode.Single;
            t.wrapMode=TextureWrapMode.Clamp;
            t.textureCompression=TextureImporterCompression.Uncompressed;
        }
        else t.anisoLevel=4;
        t.SaveAndReimport();
        var result=AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        Verify(result && result.width==t.maxTextureSize && result.height==result.width,"Imported texture size "+path);
        return result;
    }

    /// <summary>直接生成引用原角色绑定矩阵的 Mesh。FBX 及原骨架只作外部兼容校验输入。</summary>
    public static void Build()
    {
        var source=Source(out _).Find("Human_Mesh").GetComponent<SkinnedMeshRenderer>();
        var bones=source.bones;
        Verify(bones.Length==41 && source.sharedMesh.bindposes.Length==bones.Length &&
            bones.All(t=>t) && !File.Exists(MeshPath) && !File.Exists(Mat+"apron.mat") && !File.Exists(Mat+"detail.mat"),
            "Requires original rig and fresh output");
        string path=Path.Combine(Lab,"model","release",Model+".mesh.json");
        var d=JsonUtility.FromJson<Payload>(File.ReadAllText(path));
        int n=d.vertices.Length;
        Verify(n>0 && n<65536 && d.normals.Length==n && d.uv.Length==n &&
            d.shirt.Length%3==0 && d.body.Length%3==0 && d.weights.Length==4*n && d.boneIndices.Length==4*n,
            "Mesh layout incompatible");
        var map=d.boneNames.Select(name=>Array.FindIndex(bones,t=>t.name==name)).ToArray();
        Verify(map.Length==bones.Length && map.Distinct().Count()==bones.Length && map.All(i=>i>=0),"Unknown bone");
        var skin=new BoneWeight[n];
        for (int i=0;i<n;i++)
        {
            int j=4*i;
            float sum=0;
            for(int k=0;k<4;k++)
            {
                int b=d.boneIndices[j+k];
                float w=d.weights[j+k];
                Verify(b>=0 && b<bones.Length && w>=0 && w<=1,"Bad skin weights");
                sum+=w;
            }
            Verify(Mathf.Abs(sum-1)<.0001f && Mathf.Abs(d.normals[i].sqrMagnitude-1)<.001f,"Non-unit weights or normals");
            skin[i]=new BoneWeight{
                boneIndex0=map[d.boneIndices[j]],boneIndex1=map[d.boneIndices[j+1]],
                boneIndex2=map[d.boneIndices[j+2]],boneIndex3=map[d.boneIndices[j+3]],
                weight0=d.weights[j],weight1=d.weights[j+1],weight2=d.weights[j+2],weight3=d.weights[j+3]
            };
        }
        var mesh=new Mesh{name=Model,vertices=d.vertices,normals=d.normals,uv=d.uv,subMeshCount=2};
        mesh.SetTriangles(d.shirt,0);
        mesh.SetTriangles(d.body,1);
        mesh.bindposes=source.sharedMesh.bindposes;
        mesh.boneWeights=skin;
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        Verify(mesh.bounds.size.y>.073f && mesh.bounds.size.y<.085f,"Bad local units");
        var atlas=Configure(Texture,false);
        Configure(Avatar,true);
        AssetDatabase.CreateAsset(mesh,MeshPath);
        foreach(string slot in new[]{"apron","detail"})
        {
            var m=new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.SetTexture("_BaseMap",atlas);
            m.SetColor("_BaseColor",slot=="apron" ? TownDye : Color.white);
            m.SetFloat("_Smoothness",slot=="apron"?.166f:.244f);
            m.SetFloat("_Metallic",0);
            AssetDatabase.CreateAsset(m,Mat+slot+".mat");
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[Trader] {n} vertices, {(d.shirt.Length+d.body.Length)/3} triangles, {bones.Length} bindings");
    }
}
