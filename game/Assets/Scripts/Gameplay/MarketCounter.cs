using UnityEngine;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay
{
    /// <summary>初始贸易镇的实物柜台。只负责现场条件和输入，不接受 UI 指定的港口。</summary>
    [DisallowMultipleComponent]
    public sealed class MarketCounter : MonoBehaviour
    {
        [SerializeField] private GameObject shipyardSloop;
        internal GameObject TransferModel => shipyardSloop;
        internal string ArmoryPort() => CurrentPort();
        private HarborVoyage voyage;
        private HarborWalker captain;
        private IslandSite site;
        private HarborInstruments hud;
        private MarketSheet sheet;
        private bool wasNear;
        private bool wasAllowed;
        private int closed = -1;

        internal bool Blocking => sheet?.Visible == true || Time.frameCount == closed;

        internal void Bind(HarborVoyage ship, HarborWalker player, FishingBoat boat, HarborInstruments instruments, IslandSite port)
        {
            voyage = ship;
            site = port;
            captain = player;
            hud = instruments;
            captain.StaffCounter(transform,port==IslandChart.Village);
            var host = SaveSystem.OpenTradeHost(boat, ship.Capture, CurrentPort);
            sheet = new MarketSheet(host, () => ship.Tick, Close, captain.TraderPortrait, captain.PortraitFor,
                site == IslandChart.Town && boat.ShipTypeId=="small_fishing" ? shipyardSloop : null, OnDelivered,site==IslandChart.Town);
        }

        private void OnDelivered()
        {
            Close();
            voyage.BoardNewShip();
        }

        private string CurrentPort()
        {
            if (!isActiveAndEnabled || !captain || !voyage || !site.HasMarket || voyage.Docked != site ||
                voyage.gameObject.scene != gameObject.scene || captain.gameObject.scene != gameObject.scene)
                return null;
            bool ashore = captain.Mode == "shore" && captain.transform.parent == null;
            var pos = transform.InverseTransformPoint(captain.transform.position);
            Vector3 eye = captain.transform.position + Vector3.up * 1.4f;
            Vector3 counter = transform.TransformPoint(new Vector3(0, 1.3f, -.94f));
            bool clear = !Physics.Linecast(eye, counter, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            return PortAccess.AtCounter(voyage.Connected, ashore, clear, pos.x, pos.y, pos.z) ? site.Id : null;
        }

        private void Update()
        {
            if (sheet == null || !voyage || !captain) return;
            bool near = !voyage.Away && captain.Mode == "shore" && (captain.transform.position - transform.position).sqrMagnitude < 42;
            bool allowed = near && CurrentPort() != null;
            if (near != wasNear || allowed != wasAllowed)
            {
                wasNear = near;
                if (allowed && !wasAllowed)
                    hud.NotifyText(T("F  集市     ·     N  港令     ·     V  戒备", "F  Market     ·     N  Port orders     ·     V  Guns"));
                wasAllowed = allowed;
                hud.ShoreHint = !near ? null : allowed ? T("F  查看集市     ·     WASD  离开柜台",
                    "F  Trade     ·     WASD  Leave the counter") :
                    T("WASD  行走     ·     沿跳板登船     ·     到条纹棚前按 F 交易",
                      "WASD  Walk     ·     Cross to board     ·     F at the striped stall");
            }
            if (!sheet.Visible) return;
            if (!allowed || !Application.isFocused || Time.timeScale <= 0)
            {
                Close();
                return;
            }
            sheet.Tick();
        }

        internal void Interact()
        {
            if (sheet == null || !captain) return;
            if (CurrentPort() == null)
            {
                hud.NotifyText(!voyage.Connected ? T("请先在本港停船并放下跳板", "Moor at this pier first") :
                    T("请上岸，走到条纹棚的柜台前", "Stand in front of the striped stall on shore"));
                return;
            }
            // 首次在本港看货时建立航次起点。走到柜台或只续档都不写库。
            if (voyage.RegisterBeforeTrade()) sheet.Open();
        }

        internal bool ConsumeEscape()
        {
            if (sheet?.Visible != true) return Time.frameCount == closed;
            if (!sheet.Back()) Close();
            return true;
        }

        private void Close()
        {
            sheet?.Hide();
            closed = Time.frameCount;
        }

        private void OnDisable()
        {
            if (hud && wasNear) hud.ShoreHint = null;
            wasAllowed = wasNear = false;
            if (sheet?.Visible == true) Close();
        }
    }
}
