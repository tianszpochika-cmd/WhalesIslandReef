using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Whalebone.Systems.Ecology;
using Whalebone.Systems.Navigation;

namespace Whalebone.Gameplay
{
    /// <summary>航行场景按实际物理步驱动可见个体。稳定编号只作实例复用，不产生可收集物或奖励。</summary>
    internal sealed class HarborWildlife : IDisposable
    {
        private readonly MarineCatalog marine;
        private readonly LittoralCatalog shore;
        private readonly Scene scene;
        private readonly HarborWater surface;
        private readonly HarborWalker walker;
        private readonly Dictionary<int,Contact> tracks=new Dictionary<int,Contact>(FaunaField.Capacity);
        private readonly AnimalPose[] poses=new AnimalPose[FaunaField.Capacity];
        private readonly AnimalPose[] contacts=new AnimalPose[FaunaField.Capacity];
        private readonly RaycastHit[] hits=new RaycastHit[16];
        private Transform school;
        private long lastTick=-1;

        private sealed class Contact
        {
            internal readonly GameObject Body;
            internal long Seen=-1;
            private readonly MarineDisplay oceanRig;
            private readonly LittoralDisplay shoreRig;
            private readonly SkinnedMeshRenderer skin;
            private readonly MaterialPropertyBlock water;
            private static readonly int Tide=Shader.PropertyToID("_Tide");
            private static readonly int Map=Shader.PropertyToID("_BaseMap");

            internal Contact(GameObject model,Transform parent,in AnimalPose pose,bool offshore,Material submerged)
            {
                Body=UnityEngine.Object.Instantiate(model,parent,false);
                Body.name="Marine-"+pose.Kind+"-"+pose.Track;
                if (offshore) oceanRig=new MarineDisplay(Body.transform,pose.Kind);
                else shoreRig=new LittoralDisplay(Body.transform,pose.Kind);
                if (!submerged || !(offshore || pose.Kind==AnimalKind.Manta || pose.Kind==AnimalKind.GreenTurtle))
                    return;
                skin=Body.GetComponentInChildren<SkinnedMeshRenderer>(true);
                // 同一个网格和蒙皮。第二个材质通过海面模板只绘制水下轮廓。
                var material=skin.sharedMaterial;
                skin.sharedMaterials=new[] { material,submerged };
                water=new MaterialPropertyBlock();
                water.SetTexture(Map,material.GetTexture(Map));
            }

            internal bool Render(in AnimalPose pose,WeatherFrame frame,float? height,Vector3 normal)
            {
                if (oceanRig!=null) oceanRig.Render(in pose);
                else if (!shoreRig.Render(in pose,frame.Tick,height,normal)) return false;
                if (water!=null)
                {
                    float phase=(frame.Tick%300)*Mathf.PI/150f;
                    float level=pose.Medium==AnimalMedium.Water ? (float)(pose.Y.Value-pose.SurfaceOffset) : 10000f;
                    water.SetVector(Tide,new Vector4(level,(float)frame.Daylight,(float)frame.Fog,phase));
                    skin.SetPropertyBlock(water,1);
                }
                if (!Body.activeSelf) Body.SetActive(true);
                Seen=frame.Tick;
                return true;
            }
        }

        internal HarborWildlife(MarineCatalog source,Scene location,HarborWater seaView,
            LittoralCatalog coast=null,HarborWalker player=null)
        {
            marine=source;
            scene=location;
            surface=seaView;
            shore=coast;
            walker=player;
        }

        internal void Hide()
        {
            if (school) school.gameObject.SetActive(false);
            foreach (var pair in tracks) pair.Value.Seen=-1;
            if (surface) surface.SurfaceContacts(contacts,0);
            lastTick=-1;
        }

        private bool Ground(in AnimalPose pose,out float? y,out Vector3 normal)
        {
            y=null;
            normal=Vector3.up;
            if (pose.Medium!=AnimalMedium.Ground && pose.Action!=AnimalAction.Perch) return true;
            if (!walker) return false;
            int n=Physics.RaycastNonAlloc(new Vector3((float)pose.X,28,(float)pose.Z),Vector3.down,hits,33,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            for(int i=0;i<n;i++)
            {
                var hit=hits[i];
                if (hit.normal.y<.55f || !walker.IslandSurface(hit.collider) || hit.collider.gameObject.scene!=scene ||
                    (y.HasValue && y.Value>=hit.point.y)) continue;
                y=hit.point.y;
                normal=hit.normal;
            }
            return y.HasValue;
        }

        internal void Show(WeatherFrame frame,SeaSampler sea,FishingBoat boat,Vector3 observer)
        {
            if (lastTick==frame.Tick || !marine) return;
            if (frame.Tick!=boat.LastTick && (frame.Tick!=0 || boat.LastTick!=-1))
            {
                Hide();
                return;
            }
            var input=new FaunaView(frame,sea,observer.x,observer.z,boat);
            int count=FaunaField.Sample(in input,poses);
            int visible=0;
            for(int i=0;i<count;i++)
            {
                ref readonly var pose=ref poses[i];
                var model=marine.Get(pose.Kind);
                bool offshore=model;
                if (!model && shore) model=shore.Get(pose.Kind);
                if (!model || !Ground(in pose,out var height,out var normal)) continue;
                if (!school)
                {
                    var container=new GameObject("LocalMarineLife");
                    SceneManager.MoveGameObjectToScene(container,scene);
                    school=container.transform;
                }
                if (!tracks.TryGetValue(pose.Track,out var contact))
                {
                    contact=new Contact(model,school,in pose,offshore,marine.Submerged);
                    tracks.Add(pose.Track,contact);
                }
                if (contact.Render(in pose,frame,height,normal)) contacts[visible++]=pose;
                else contact.Body.SetActive(false);
            }
            foreach (var item in tracks)
            {
                var contact=item.Value;
                if (contact.Seen!=frame.Tick && contact.Body.activeSelf) contact.Body.SetActive(false);
            }
            if (school && school.gameObject.activeSelf!=(visible!=0)) school.gameObject.SetActive(visible!=0);
            if (surface) surface.SurfaceContacts(contacts,visible);
            lastTick=frame.Tick;
        }

        public void Dispose()
        {
            tracks.Clear();
            if (school) UnityEngine.Object.Destroy(school.gameObject);
            school=null;
        }
    }
}
