using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Whalebone.Gameplay;
using Object = UnityEngine.Object;

/// <summary>编辑器静态预览。仅临时使用一台场景相机和一块平面，不开局，不保存拍摄调整。</summary>
public static class CoastPreview
{
    /// <summary>先复核保存后的场景，再输出各岛靠岸、岸上和航拍图。</summary>
    public static void Render()
    {
        InstallCoasts.Guard();
        var bytes = File.ReadAllBytes(InstallCoasts.ScenePath);
        var scene = EditorSceneManager.OpenScene(InstallCoasts.ScenePath);
        CoastAcceptance.Check(scene,true);
        var camera = Object.FindFirstObjectByType<Camera>();
        var water = Object.FindFirstObjectByType<HarborWater>();
        var original = water.GetComponent<MeshRenderer>().sharedMaterial;
        var scale = water.transform.localScale;
        var p = camera.transform.position;
        var q = camera.transform.rotation;
        float fov = camera.fieldOfView;
        var previous = RenderTexture.active;
        var target = RenderTexture.GetTemporary(1440,810,24,RenderTextureFormat.ARGB32);
        var pixels = new Texture2D(1440,810,TextureFormat.RGB24,false);
        var preview = new Material(water.WaterShader);
        // 只借用确定性的程序纹理，不启动 LateUpdate，也不向原材质写值。
        var ripples = typeof(HarborWater).GetMethod("MakeRipples",BindingFlags.Static|BindingFlags.NonPublic);
        var tex = ripples?.Invoke(null,null) as Texture2D;
        try
        {
            if (tex) preview.SetTexture("_Ripples",tex);
            water.GetComponent<MeshRenderer>().sharedMaterial = preview;
            water.transform.localScale = new Vector3(240,1,240);
            camera.targetTexture = target;
            camera.Render();
            Shot("town-arrival",new Vector3(-16,12.3f,16),new Vector3(0,1,-8),45);
            Shot("village-arrival",new Vector3(665,10.4f,350),new Vector3(649,1.25f,328),41);
            Shot("village-deck",new Vector3(649.22f,2.16f,337.24f),new Vector3(649.5f,1.83f,329),57);
            Shot("reef-arrival",new Vector3(244,7.45f,466),new Vector3(255,1,445),41);
            Shot("reef-grove",new Vector3(254.35f,1.96f,453.76f),new Vector3(255.9f,1.78f,446.4f),58);
            Shot("town-warehouse",new Vector3(-.48f,4.87f,-5.78f),new Vector3(-4.7f,4.02f,-15),44);
            Shot("village-warehouse",new Vector3(641.45f,3.39f,334.4f),new Vector3(645,3.06f,325.5f),44);
            Shot("village-aerial",new Vector3(665,54,346),new Vector3(650,0,319),47);
            Shot("reef-aerial",new Vector3(251,36,464),new Vector3(255,0,444),44);
        }
        finally
        {
            camera.targetTexture = null;
            camera.transform.SetPositionAndRotation(p,q);
            camera.fieldOfView = fov;
            water.GetComponent<MeshRenderer>().sharedMaterial = original;
            water.transform.localScale = scale;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(pixels);
            if (tex) Object.DestroyImmediate(tex);
            Object.DestroyImmediate(preview);
        }
        if (!System.Linq.Enumerable.SequenceEqual(bytes,File.ReadAllBytes(InstallCoasts.ScenePath)))
            throw new InvalidOperationException("Unexpected scene write");
        Debug.Log("[Coast] nine static renders, scene unchanged");

        void Shot(string name,Vector3 position,Vector3 aim,float angle)
        {
            camera.transform.SetPositionAndRotation(position,Quaternion.LookRotation(aim-position));
            camera.fieldOfView = angle;
            // 首次编辑器绘制时 SRP 仍可能复用临时纹理，待读回前完成两次相同机位的预热。
            for (int frame=0;frame<3;frame++) camera.Render();
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0,0,1440,810),0,0);
            pixels.Apply();
            File.WriteAllBytes(Path.Combine(InstallCoasts.Report,name+".png"),pixels.EncodeToPNG());
        }
    }
}
