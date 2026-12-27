using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Whalebone.Gameplay.UI
{
    /// <summary>船坞的离屏样船。模型无碰撞，镜头和灯只在查看且角度变化时参与渲染。</summary>
    [DisallowMultipleComponent]
    internal sealed class YardModelView : MonoBehaviour, IDragHandler, IScrollHandler
    {
        private RawImage display;
        private GameObject stand;
        private Camera lens;
        private RenderTexture target;
        private float yaw, pitch, zoom;
        private bool dirty;
        private int view;
        internal int View => view;

        internal void Open(GameObject prefab)
        {
            Close();
            display=GetComponent<RawImage>();
            stand=new GameObject("ShipyardStudy");
            stand.hideFlags=HideFlags.DontSave;
            stand.SetActive(false);
            stand.transform.position=Vector3.up*3000f;
            var vessel=Instantiate(prefab,stand.transform,false);
            vessel.name="YardSloop";
            foreach (var collider in vessel.GetComponentsInChildren<Collider>(true))
                collider.enabled=false;
            foreach (var renderer in vessel.GetComponentsInChildren<Renderer>(true))
            {
                renderer.gameObject.layer=2;
                renderer.shadowCastingMode=ShadowCastingMode.Off;
            }
            lens=Child<Camera>("StudyCamera");
            lens.enabled=false;
            lens.clearFlags=CameraClearFlags.SolidColor;
            lens.backgroundColor=new Color32(99,151,164,255);
            lens.orthographic=true;
            lens.nearClipPlane=.1f;
            lens.farClipPlane=80f;
            lens.cullingMask=1<<2;
            lens.useOcclusionCulling=false;
            target=new RenderTexture(1326,819,24,RenderTextureFormat.ARGB32)
            {
                name="ShipyardView", hideFlags=HideFlags.DontSave,
                antiAliasing=1, useMipMap=false
            };
            lens.targetTexture=target;
            display.texture=target;
            display.enabled=true;
            var light=Child<Light>("StudyLight");
            light.type=LightType.Point;
            light.cullingMask=lens.cullingMask;
            light.range=38f;
            light.intensity=92f;
            light.color=new Color(1,.90f,.79f);
            light.transform.localPosition=new Vector3(4,16,-14);
            stand.SetActive(true);
            Select(0);
        }

        private T Child<T>(string label) where T : Component
        {
            var child=new GameObject(label);
            child.transform.SetParent(stand.transform,false);
            return child.AddComponent<T>();
        }

        internal void Select(int index)
        {
            view=index;
            zoom=1;
            yaw=index==2 ? 61 : index==1 ? 0 : -21;
            pitch=index==2 ? 26 : index==1 ? 77 : 10;
            dirty=true;
        }

        public void OnDrag(PointerEventData data)
        {
            if (data.button!=PointerEventData.InputButton.Left) return;
            yaw+=data.delta.x*180f/Mathf.Max(1,display.rectTransform.rect.width*display.canvas.scaleFactor);
            pitch=Mathf.Clamp(pitch-data.delta.y*.25f,-10,89);
            dirty=true;
        }

        public void OnScroll(PointerEventData data)
        {
            zoom=Mathf.Clamp(zoom*Mathf.Pow(.89f,Mathf.Clamp(data.scrollDelta.y,-2,2)),.55f,1.4f);
            dirty=true;
        }

        private void LateUpdate()
        {
            if (!dirty || !lens || !target) return;
            dirty=false;
            Vector3 center=view==0 ? new Vector3(1.5f,6.25f,0) :
                view==1 ? new Vector3(1.4f,1.7f,0) : new Vector3(-4.75f,1.6f,0);
            var angle=Quaternion.Euler(pitch,yaw,0);
            lens.orthographicSize=(view==0 ? 8.95f : view==1 ? 6.35f : 2.2f)*zoom;
            lens.transform.localPosition=center+angle*(Vector3.back*34);
            lens.transform.localRotation=angle;
            lens.Render();
        }

        private void OnDisable() => Close();

        internal void Close()
        {
            if (display) { display.texture=null; display.enabled=false; }
            if (lens) lens.targetTexture=null;
            if (stand) { stand.SetActive(false); Destroy(stand); }
            if (target) { target.Release(); Destroy(target); }
            stand=null;
            target=null;
            lens=null;
            dirty=false;
        }
    }
}
