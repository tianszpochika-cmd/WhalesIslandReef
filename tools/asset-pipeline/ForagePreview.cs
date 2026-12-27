using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>编辑器现场检查。固定相机对比资源显示状态，不运行游戏或写入拍摄设置。</summary>
public static class ForagePreview
{
    public static void Render()
    {
        var original = File.ReadAllBytes(ForageCheck.ScenePath);
        var scene = ForageCheck.Open();
        ForageCheck.Check(scene,true);
        var anchor = ForageCheck.Anchor(scene);
        var set = anchor.Find("ForageSet");
        var camera = Object.FindFirstObjectByType<Camera>();
        var location = camera.transform.position;
        var rotation = camera.transform.rotation;
        float field = camera.fieldOfView;
        var previous = RenderTexture.active;
        var target = RenderTexture.GetTemporary(1600,900,24,RenderTextureFormat.ARGB32);
        var pixels = new Texture2D(1600,900,TextureFormat.RGB24,false);
        var consumable = new[]{"SpringWater","RipeFruit","DryBranches"}.Select(s=>set.Find(s).gameObject).ToArray();
        try
        {
            camera.targetTexture = target;
            camera.Render();
            var p = new Vector3(.27f,3.37f,4.46f);
            var q = new Vector3(0,.58f,-.32f);
            Shot("forage-full",p,q,40);
            foreach (var part in consumable) part.SetActive(false);
            Shot("forage-empty",p,q,40);
            foreach (var part in consumable) part.SetActive(true);
            Shot("forage-trail",new Vector3(-1.76f,1.39f,5.65f),new Vector3(0,.57f,-.58f),47);
            Shot("forage-walk",new Vector3(0,2.545f,4.399f),new Vector3(0,1.2f,0),62);
            Shot("forage-spring",new Vector3(.697f,1.47f,1.315f),new Vector3(1.41f,.385f,-1.24f),34);
            Shot("forage-fruit",new Vector3(.197f,1.54f,2.413f),new Vector3(-1.32f,1.05f,-.93f),39);
            Shot("forage-firepit",new Vector3(-.37f,1.54f,2.028f),new Vector3(-1.66f,.164f,.88f),37);
        }
        finally
        {
            foreach (var part in consumable) part.SetActive(true);
            camera.targetTexture = null;
            camera.transform.SetPositionAndRotation(location,rotation);
            camera.fieldOfView = field;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(pixels);
        }
        ForageCheck.Need(original.SequenceEqual(File.ReadAllBytes(ForageCheck.ScenePath)), "Unexpected scene write");
        Debug.Log("[Forage] seven static renders, scene untouched");

        void Shot(string name,Vector3 from,Vector3 to,float fov)
        {
            camera.transform.SetPositionAndRotation(anchor.position+from,Quaternion.LookRotation(to-from));
            camera.fieldOfView = fov;
            for (int i=0;i<3;i++) camera.Render();
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0,0,1600,900),0,0);
            pixels.Apply();
            File.WriteAllBytes(Path.Combine(ForageCheck.Report,name+".png"),pixels.EncodeToPNG());
        }
    }
}
