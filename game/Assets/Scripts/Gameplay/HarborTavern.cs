using UnityEngine;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Navigation;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay
{
    /// <summary>管理贸易镇酒馆的可见人物、灯光和实际接待位置。所有契约仍由原招募系统签发。</summary>
    internal sealed class HarborTavern
    {
        private readonly Transform building;
        private readonly HarborWalker captain;
        private readonly HarborVoyage voyage;
        private readonly HarborInstruments hud;
        private readonly Transform counter;
        private readonly Light[] lamps;
        private float nextHint;
        private long nextLight;

        internal HarborTavern(HarborVoyage ship, Transform tavern, Material uniform, HarborWalker player, HarborInstruments display)
        {
            building=tavern;
            captain=player;
            voyage=ship;
            hud=display;
            counter=tavern.Find("Anchors/BarService");
            player.StaffTavern(tavern.Find("Anchors/Bartender"),tavern.Find("Anchors/Greeter"),uniform);
            lamps=tavern.Find("Lights").GetComponentsInChildren<Light>(true);
        }

        private bool InTown => building && building.gameObject.activeInHierarchy && captain &&
            captain.Mode=="shore" && !captain.transform.parent && !voyage.Away &&
            building.gameObject.scene==captain.gameObject.scene && voyage.Docked==IslandChart.Town && voyage.Connected;

        private bool AtBar(Vector3 foot)
        {
            var local=counter.InverseTransformPoint(foot);
            if (Mathf.Abs(local.x)>1.12f || Mathf.Abs(local.y)>.20f || local.z<-.81f || local.z>.43f) return false;
            var target=counter.TransformPoint(0,1.37f,1.10f);
            return !Physics.Linecast(foot+1.45f*Vector3.up,target,Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
        }

        internal bool Interact(CaptainBook book)
        {
            if (!InTown || book==null) return false;
            var here=captain.transform.position;
            if (AtBar(here))
            {
                book.Open(false,false,true);
                return true;
            }
            if ((here-building.position).sqrMagnitude>64) return false;
            hud.NotifyText(T("从灯牌下进门，走到吧台正面按 F 招募。","Enter under the sign and press F at the bar to hire."));
            return true;
        }

        internal void Show(WeatherFrame weather)
        {
            if (weather.Tick>=nextLight && building.gameObject.activeInHierarchy)
            {
                nextLight=weather.Tick+20;
                float dark=1-Mathf.SmoothStep(0,1,Mathf.Clamp01((float)weather.Daylight*3));
                for (int i=0;i<lamps.Length;i++)
                {
                    var lamp=lamps[i];
                    bool porch=lamp.name=="SignLamp";
                    lamp.enabled=!porch || dark>.01f;
                    lamp.intensity=porch ? 1.05f*dark : lamp.name=="BarLamp" ?
                        Mathf.Lerp(.62f,1.65f,dark) : Mathf.Lerp(.42f,1.25f,dark);
                }
            }
            if (Time.unscaledTime<nextHint) return;
            nextHint=Time.unscaledTime+.10f;
            hud.TavernHint=null;
            if (!InTown) return;
            var point=captain.transform.position;
            var delta=counter.position-point;
            if (AtBar(point))
                hud.TavernHint=T("港口酒馆    ·    F 查看应募者","Harbour tavern    ·    F Meet applicants");
            else if (delta.sqrMagnitude<64)
                hud.TavernHint=T("酒馆    ·    走到吧台按 F 招募","Tavern    ·    F at the bar to hire");
            else if (delta.sqrMagnitude<380 && string.IsNullOrEmpty(hud.ShoreHint))
                hud.TavernHint=T($"WASD 行走   ·   坡上酒馆 {delta.magnitude:F0} 米   ·   F5 保存",
                    $"WASD Walk   ·   Tavern uphill {delta.magnitude:F0} m   ·   F5 Save");
        }
    }
}
