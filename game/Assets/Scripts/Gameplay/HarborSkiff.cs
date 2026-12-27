using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay
{
    /// <summary>只连接临水现场、短程乘降与输入。艇位、操纵范围和乘降授权由 SkiffSession 裁决。</summary>
    internal sealed class HarborSkiff
    {
        private readonly HarborVoyage host;
        private readonly HarborWalker captain;
        private readonly HarborInstruments hud;
        private readonly SkiffSession craft;
        private readonly SkiffAssist guide;
        private readonly FishingBoat mother;
        private readonly string owner;
        private readonly GameObject prefab;
        private Transform hull;
        private SkiffRowPose pose;
        private bool toPier;
        private double drive,turn;
        private float phase,portStroke,starboardStroke;
        private int disabledFrame = -1;
        private long blockedUntil;
        private bool expanded;
        private float previousTime;

        internal bool Away => craft.HoldsMother;
        internal bool Rowing => craft.Mode == SkiffMode.Rowing;
        internal bool PausedForSave { get; private set; }
        private AudioSource portWash,starboardWash;
        private bool splash;
        private int variation;
        private readonly AudioClip[] strokes;
        internal bool Expanded => expanded;
        internal bool Blocking => expanded || disabledFrame == Time.frameCount;
        internal SkiffSession Session => craft;
        internal bool ToPier => toPier;
        internal bool Assisted => guide.Active;
        internal Transform Hull => hull;

        internal HarborSkiff(HarborVoyage host, HarborWalker actor, FishingBoat vessel,
            WeatherClock clock, SeaSampler sea, GameObject prefab, AudioClip[] strokes, HarborInstruments display)
        {
            this.host=host;
            captain=actor;
            hud=display;
            owner=GameState.CurrentPlayer.Id;
            mother=vessel;
            this.prefab=prefab;
            this.strokes=strokes;
            craft=SaveSystem.OpenSkiff(mother,clock,sea,CanCross);
            guide=new SkiffAssist(craft);
        }

        private bool CanCross(SkiffGate gate)
        {
            if (!host || host.Engaged || !captain || !captain.isActiveAndEnabled || host.gameObject.scene!=captain.gameObject.scene ||
                GameState.CurrentPlayer?.Id!=owner) return false;
            Physics.SyncTransforms();
            return captain.CanCross(gate);
        }

        internal void Restore()
        {
            if (Away)
            {
                if (!EnsureVisual()) throw new InvalidOperationException("无法恢复小艇外观");
                SyncHull();
                if (Rowing)
                {
                    toPier=craft.Route.Mother.Water.Distance(craft.X,craft.Z)<=craft.Route.Pier.Water.Distance(craft.X,craft.Z);
                    captain.SeatIn(hull);
                }
                else SkiffRowPose.Stow(hull);
            }
            hud.SetSkiff(this);
        }

        private bool EnsureVisual()
        {
            if (!prefab) return false;
            if (!hull)
            {
                var instance=UnityEngine.Object.Instantiate(prefab);
                instance.name="Tender";
                hull=instance.transform;
                pose=SkiffRowPose.Bind(captain.Rig,hull);
                if (pose==null)
                {
                    instance.SetActive(false);
                    UnityEngine.Object.Destroy(instance);
                    hull=null;
                    return false;
                }
                captain.ResetRowing=pose.Restore;
                portWash=AttachWater("PortBlade",-1);
                starboardWash=AttachWater("StarboardBlade",1);
            }
            hull.gameObject.SetActive(true);
            return true;
        }

        private SkiffFoot Feet()
        {
            var location=captain.transform.localPosition;
            double yaw=captain.transform.localEulerAngles.y % 360;
            return new SkiffFoot(owner,captain.Mode=="deck" ? SkiffSurface.MotherDeck : SkiffSurface.Shore,
                location.x,location.y,location.z,yaw);
        }

        internal SkiffSnapshot Capture()
        {
            if (!Away) return null;
            if (Rowing!=captain.OnSkiff || (Rowing && captain.transform.parent!=hull))
                throw new InvalidOperationException("小艇与船长位置不同步");
            return craft.Capture(Rowing ? (SkiffFoot?)null : Feet());
        }

        internal void Interact()
        {
            if (PausedForSave || Blocking || owner!=GameState.CurrentPlayer?.Id) return;
            CancelInput();
            SkiffResult result;
            if (!Away)
            {
                if (captain.Mode!="deck" || !mother.IsAnchored)
                {
                    hud.NotifyText(SkiffText.Explain(captain.Mode=="shore" ? SkiffResult.TooFar :
                        mother.IsAnchored ? SkiffResult.ReleaseHelm : SkiffResult.AnchorFirst,false));
                    return;
                }
                var foot=Feet();
                var side=foot.Z>=0 ? SkiffSide.Port : SkiffSide.Starboard;
                var plan=craft.Plan(side,out _);
                if (plan!=SkiffResult.Ready)
                {
                    hud.NotifyText(SkiffText.Explain(plan,false));
                    return;
                }
                if (!EnsureVisual()) { hud.NotifyText(T("小艇装备不齐。","The tender is not rigged.")); return; }
                result=craft.Launch(side,foot);
                if (result==SkiffResult.Launched)
                {
                    toPier=true;
                    SyncHull();
                    captain.SeatIn(hull);
                }
                else hull.gameObject.SetActive(false);
            }
            else if (!Rowing)
            {
                result=craft.Board(Feet());
                if (result==SkiffResult.Boarded)
                {
                    toPier=false;
                    captain.SeatIn(hull);
                }
            }
            else
            {
                var pier=craft.Route.Pier;
                var ship=craft.Route.Mother;
                bool landing=pier.Water.Distance(craft.X,craft.Z)<ship.Water.Distance(craft.X,craft.Z);
                var target=landing ? pier : ship;
                result=landing ? craft.Land(owner) : craft.Recover(owner);
                if (result==SkiffResult.Landed || result==SkiffResult.Recovered)
                {
                    captain.StepOff(target.Foot);
                    SkiffRowPose.Stow(hull);
                    if (!Away) hull.gameObject.SetActive(false);
                }
            }
            if (result is SkiffResult.Launched or SkiffResult.Landed or SkiffResult.Boarded or SkiffResult.Recovered)
            {
                phase=portStroke=starboardStroke=0;
                splash=false;
                if (portWash) portWash.Stop();
                if (starboardWash) starboardWash.Stop();
                host.SyncAccess();
                // 保存失败时保留原地、原时钟与船长所在参照系，F5 可原步重试。
                PausedForSave=true;
                if (host.SaveProgress()) hud.NotifyText(SkiffText.Explain(result,Away));
            }
            else hud.NotifyText(SkiffText.Explain(result,Away));
        }

        internal void Saved() => PausedForSave=false;

        internal void CancelInput()
        {
            drive=turn=0;
            if (guide.Active) guide.Cancel();
        }

        internal void Read(Keyboard keys)
        {
            if (keys.kKey.wasPressedThisFrame) { Interact(); return; }
            if (keys.mKey.wasPressedThisFrame && Rowing)
            {
                CancelInput();
                expanded=true;
                previousTime=Time.timeScale;
                Time.timeScale=0;
                return;
            }
            if (keys.fKey.wasPressedThisFrame || keys.bKey.wasPressedThisFrame || keys.tKey.wasPressedThisFrame ||
                keys.gKey.wasPressedThisFrame || keys.jKey.wasPressedThisFrame || keys.rKey.wasPressedThisFrame ||
                keys.eKey.wasPressedThisFrame || keys.spaceKey.wasPressedThisFrame)
                hud.NotifyText(T("先收回小艇，再操作母船或货物。","Recover the tender to access the ship and cargo."));
            if (!Rowing) { captain.Move(keys); return; }
            captain.Move(null);
            drive=(keys.wKey.isPressed?1:0)-(keys.sKey.isPressed?1:0);
            turn=(keys.dKey.isPressed?1:0)-(keys.aKey.isPressed?1:0);
            if (keys.tabKey.wasPressedThisFrame)
            {
                CancelInput();
                toPier=!toPier;
                hud.NotifyText(toPier ? T("目标已换到栈桥。","Targeting the pier.") : T("目标已换到母船。","Targeting the ship."));
            }
            if (drive!=0 || turn!=0)
            {
                if (guide.Active) guide.Cancel();
            }
            else if (keys.cKey.wasPressedThisFrame)
            {
                if (guide.Active) guide.Cancel();
                else guide.Begin(toPier);
                hud.NotifyText(SkiffText.Assist(guide.Status));
            }
        }

        internal bool CloseChart()
        {
            if (!expanded) return disabledFrame==Time.frameCount;
            expanded=false;
            Time.timeScale=previousTime;
            disabledFrame=Time.frameCount;
            return true;
        }

        internal void Step(double power)
        {
            if (!Away) return;
            double ahead=drive,steer=turn;
            bool assisted=guide.Active;
            if (assisted) guide.Row(out ahead,out steer);
            var result=craft.Step(owner,ahead,steer,power);
            if (assisted)
            {
                guide.Report(result);
                if (!guide.Active) hud.NotifyText(SkiffText.Assist(guide.Status));
            }
            if (result is SkiffResult.OutOfSequence or SkiffResult.MotherChanged or SkiffResult.NotCaptain or
                SkiffResult.Invalid or SkiffResult.WrongMode)
                throw new InvalidOperationException("小艇与母船不同步 "+result);
            if ((result is SkiffResult.Blocked or SkiffResult.Limit or SkiffResult.Unsafe) && craft.Tick>=blockedUntil)
            {
                hud.NotifyText(SkiffText.Explain(result,true));
                blockedUntil=craft.Tick+150;
            }
            SyncHull();
            if (!Rowing) return;
            // 正转向右，左舷桨向前出力。动画只读取系统接受的操纵量与体力。
            double effort=power/Math.Max(1,Math.Abs(ahead)+Math.Abs(steer));
            float a=(float)((ahead+steer)*effort);
            float b=(float)((ahead-steer)*effort);
            float speed=Mathf.Max(Mathf.Abs(a),Mathf.Abs(b));
            portStroke=Mathf.MoveTowards(portStroke,a,.13f);
            starboardStroke=Mathf.MoveTowards(starboardStroke,b,.13f);
            if (speed>.01f)
            {
                float next=phase+.02f*(2.6f+speed*2.1f);
                splash|=phase<.48f && next>=.48f;
                phase=next%(2*Mathf.PI);
            }
        }

        private void SyncHull()
        {
            hull.SetPositionAndRotation(new Vector3((float)craft.X,(float)craft.Height,(float)craft.Z),
                Quaternion.Euler(0,(float)craft.Heading,0)*Quaternion.Euler(-(float)craft.Pitch,0,-(float)craft.Roll));
        }

        private AudioSource AttachWater(string name,float side)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(hull,false);
            obj.transform.localPosition=new Vector3(1.46f*side,0,-.06f);
            var source=obj.AddComponent<AudioSource>();
            source.playOnAwake=false;
            source.loop=false;
            source.spatialBlend=.8f;
            source.dopplerLevel=0;
            source.minDistance=4;
            source.maxDistance=23;
            return source;
        }

        private void Stroke(AudioSource source,float intensity,bool folded)
        {
            source.volume=SettingsStore.SfxVolume*(Time.timeScale>0 ? 1:.18f);
            if (!splash || folded || Mathf.Abs(intensity)<.07f || Time.timeScale<=0 ||
                strokes==null || strokes.Length==0) return;
            var clip=strokes[variation++%strokes.Length];
            if (!clip) return;
            source.clip=clip;
            source.pitch=.96f+.105f*Mathf.Abs(intensity);
            source.PlayOneShot(clip,Mathf.Lerp(.23f,.65f,Mathf.Abs(intensity)));
        }

        // 两侧分开核验整支桨的扫掠空间，避免贴靠时穿入栈桥或母船。
        private bool Fold(float side)
        {
            var site=craft.Route.Site;
            Vector3 center=hull.TransformPoint(1.04f*side,.20f,-.06f);
            if (Physics.CheckBox(center,new Vector3(.57f,.34f,.47f),hull.rotation,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)) return true;
            // 母船的用于走动的碰撞体比木质外舷窄，单独检查相对位置。
            for (int n=0; n<=4; n++)
            {
                var blade=hull.TransformPoint((.47f+n*.28f)*side,.15f,-.06f);
                var ship=host.transform.InverseTransformPoint(blade);
                if (Mathf.Abs(ship.x)<2.8f && Mathf.Abs(ship.z)<1.59f) return true;
                if (Math.Abs(blade.x-site.BerthX)<site.PierHalfWidth+.46 &&
                    blade.z>=site.PierSouth-.46 && blade.z<=site.PierNorth+.46) return true;
            }
            return false;
        }

        internal void Draw()
        {
            if (!Rowing || !hull) return;
            bool left=Fold(-1),right=Fold(1);
            pose.Restore();
            pose.Apply(phase,portStroke,starboardStroke,left,right);
            Stroke(portWash,portStroke,left);
            Stroke(starboardWash,starboardStroke,right);
            splash=false;
        }
    }
}
