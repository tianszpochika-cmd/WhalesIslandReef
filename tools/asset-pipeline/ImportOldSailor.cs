using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using Whalebone.Gameplay;
using Object = UnityEngine.Object;

/// <summary>A04-06.1。只建立原创网格、贴图及两份材质，保留项目原有 Generic 骨架、动作、场景与 Prefab。</summary>
public static class ImportOldSailor
{
    internal const string Id = "crew_old_sailor_v1";
    internal const string Scene = "Assets/Scenes/InitialHarbor.unity";
    internal const string MeshPath = "Assets/Art/Models/Crew/"+Id+".asset";
    internal const string Atlas = "Assets/Art/Textures/Crew/"+Id+"_albedo.png";
    internal const string Portrait = "Assets/Art/Textures/Crew/"+Id+"_portrait.png";
    internal const string MaterialPrefix = "Assets/Art/Materials/Harbor/"+Id+"_";
    internal static string Lab => Directory.GetParent(Application.dataPath).Parent.FullName;
    internal static string Report => Path.Combine(Lab,"report");

    [Serializable]
    sealed class Geometry
    {
        public string[] boneNames;
        public Vector3[] vertices;
        public Vector3[] normals;
        public Vector2[] uv;
        public int[] shirt;
        public int[] body;
        public int[] boneIndices;
        public float[] weights;
    }

    internal static void Need(bool condition,string why)
    {
        if (!condition) throw new InvalidOperationException(why);
    }

    internal static Transform Source(out SerializedObject walker)
    {
        Need(Application.isBatchMode && !Application.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode &&
            File.Exists(Path.Combine(Lab,".sailor-lab")), "Marked isolated editor project required");
        Directory.CreateDirectory(Report);
        EditorSceneManager.OpenScene(Scene);
        walker = new SerializedObject(Object.FindFirstObjectByType<HarborWalker>());
        var rig = (Transform)walker.FindProperty("sailor").objectReferenceValue;
        Need(rig && rig.Find("Human_Mesh") && rig.GetComponentsInChildren<SkinnedMeshRenderer>().Length==1,
            "Expected one skinned Human_Mesh");
        return rig;
    }

    static Texture2D ImportTexture(string path,bool portrait)
    {
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        Need(importer,"Missing PNG "+path);
        importer.textureType = portrait ? TextureImporterType.Sprite : TextureImporterType.Default;
        importer.mipmapEnabled = !portrait;
        importer.sRGBTexture = true;
        importer.maxTextureSize = portrait ? 512 : 2048;
        importer.alphaSource = portrait ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
        importer.alphaIsTransparency = portrait;
        if (portrait)
        {
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
        }
        else importer.anisoLevel = 4;
        importer.SaveAndReimport();
        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        Need(texture && texture.width==importer.maxTextureSize && texture.width==texture.height,"Texture size mismatch");
        return texture;
    }

    /// <summary>用现有角色的具名骨骼索引重新绑定，不继承旧人物的顶点、材质或身体形状。</summary>
    public static void Build()
    {
        var original = Source(out _).GetComponentInChildren<SkinnedMeshRenderer>();
        var bones = original.bones;
        Need(bones.Length==41 && original.sharedMesh.bindposes.Length==bones.Length && bones.All(b=>b),
            "Old skin does not match expected bone layout");
        Need(!File.Exists(MeshPath) && !File.Exists(MaterialPrefix+"linen.mat") && !File.Exists(MaterialPrefix+"detail.mat"),
            "Use fresh staging paths");
        var file = Path.Combine(Lab,"model","final",Id+".mesh.json");
        var data = JsonUtility.FromJson<Geometry>(File.ReadAllText(file));
        int count = data.vertices.Length;
        Need(count<65536 && count>0 && data.normals.Length==count && data.uv.Length==count &&
            data.boneIndices.Length==4*count && data.weights.Length==4*count && data.shirt.Length%3==0 && data.body.Length%3==0,
            "Inconsistent vertex arrays");
        var map = data.boneNames.Select(name=>Array.FindIndex(bones,t=>t.name==name)).ToArray();
        Need(map.Length==bones.Length && map.All(i=>i>=0) && map.Distinct().Count()==bones.Length,
            "Bone mapping must be bijective");
        var weights = new BoneWeight[count];
        for (int i=0;i<count;i++)
        {
            int j = 4*i;
            float sum = 0;
            for (int k=0;k<4;k++)
            {
                var w = data.weights[j+k];
                Need(w>=0 && w<=1 && data.boneIndices[j+k]>=0 && data.boneIndices[j+k]<map.Length,"Invalid influence");
                sum += w;
            }
            Need(Mathf.Abs(sum-1)<.0001f && Mathf.Abs(data.normals[i].sqrMagnitude-1)<.001f,"Weight or normal drift");
            weights[i] = new BoneWeight
            {
                boneIndex0=map[data.boneIndices[j]], boneIndex1=map[data.boneIndices[j+1]],
                boneIndex2=map[data.boneIndices[j+2]], boneIndex3=map[data.boneIndices[j+3]],
                weight0=data.weights[j], weight1=data.weights[j+1], weight2=data.weights[j+2], weight3=data.weights[j+3]
            };
        }
        var mesh = new Mesh { name=Id, vertices=data.vertices, normals=data.normals, uv=data.uv, subMeshCount=2 };
        mesh.SetTriangles(data.shirt,0);
        mesh.SetTriangles(data.body,1);
        mesh.bindposes = original.sharedMesh.bindposes;
        mesh.boneWeights = weights;
        mesh.RecalculateBounds();
        mesh.RecalculateTangents();
        Need(mesh.bounds.size.y>.073f && mesh.bounds.size.y<.085f && mesh.bounds.size.z>.075f,"Incorrect bind unit");
        AssetDatabase.CreateAsset(mesh,MeshPath);
        var atlas = ImportTexture(Atlas,false);
        ImportTexture(Portrait,true);
        foreach (var slot in new[]{"linen","detail"})
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.SetTexture("_BaseMap",atlas);
            mat.SetColor("_BaseColor",Color.white);
            mat.SetFloat("_Smoothness",slot=="linen"?.17f:.265f);
            mat.SetFloat("_Metallic",0);
            AssetDatabase.CreateAsset(mat,MaterialPrefix+slot+".mat");
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[Sailor] saved {count} split vertices {(data.shirt.Length+data.body.Length)/3} triangles {bones.Length} bindposes");
    }
}
