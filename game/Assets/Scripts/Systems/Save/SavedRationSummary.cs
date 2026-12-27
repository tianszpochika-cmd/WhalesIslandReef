using System;
using Whalebone.Systems.Survival;

namespace Whalebone.Systems.Save
{
    public static partial class SaveSystem
    {
        /// <summary>
        /// 仅在打开补给页、手动刷新或结算完成后调用。只读核实当前船与已提交配给账。
        /// 未绑定、切档、存档冲突或复核失败时返回 null，不升级、不发餐、不改变现场库存。
        /// </summary>
        public static RationSummary ReadRations(SavedSupplyHost host)
        {
            var player = GameState.CurrentPlayer;
            var ship = GameState.CurrentShip;
            string revision = GameState.Revision;
            if (host == null || player == null || ship == null || string.IsNullOrEmpty(revision)) return null;

            bool Current() => !host.RequiresReload && ReferenceEquals(player, GameState.CurrentPlayer) &&
                ReferenceEquals(ship, GameState.CurrentShip) && player.ShipId == ship.Id &&
                revision == GameState.Revision && PathStatus() == SaveStatus.Ready;
            try
            {
                // Read 先核实调用线程、现场船体和时钟。场景回调可能关闭界面或更换当前世界。
                var view = host.Read();
                if (view == null || !Current()) return null;
                using var db = new SqliteDb(ResolveDbPath(), readOnly: true);
                db.Execute("BEGIN");
                var saved = ReadSnapshot(db);
                if (saved == null || saved.Revision != revision || saved.Player.Id != player.Id ||
                    saved.Ship.Id != ship.Id || saved.Ship.Climate != ship.Climate ||
                    Describe(db, saved).Status != SaveStatus.Ready ||
                    !SupplyStore.Same(ship.Provisions, saved.Ship.Provisions) ||
                    !SupplyState.SameStores(ship.Supplies, saved.Ship.Supplies)) return null;
                var stores = saved.Ship.Provisions;
                if (stores != null && (saved.Voyage == null || stores.Tick > view.Tick ||
                    saved.Voyage.Seed != GameState.Voyage?.Seed || view.NextFoodTick != stores.NextFood))
                    return null;
                var summary = new RationSummary(stores, saved.Player.Id, saved.Ship.Id,
                    saved.Voyage?.Seed ?? 0, saved.Ship.Climate, view.Tick >= view.NextFoodTick);
                return Current() ? summary : null;
            }
            catch (Exception error) when (IsReadError(error)) { return null; }
        }
    }
}
