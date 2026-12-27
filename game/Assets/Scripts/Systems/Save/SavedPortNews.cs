using System;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    public static partial class SaveSystem
    {
        /// <summary>仅在玩家明确问询时读取。现场无权、旧世界、冲突或读档异常均返回 null。</summary>
        public static PortNews ReadPortNews(SavedTradeHost counter) => counter?.News();

        public sealed partial class SavedTradeHost
        {
            private bool readingNews;

            // 复用柜台的玩家、船、脚底、当前港与同一 SQLite 读事务。不会替市场推进日序。
            internal PortNews News()
            {
                if (!Bound || RequiresReload || committing || readingNews) return null;
                readingNews = true;
                try
                {
                    using var db = new SqliteDb(ResolveDbPath(), readOnly: true);
                    db.Execute("BEGIN");
                    if (VersionOf(db) != SchemaVersion) return null;
                    var state = ReadSnapshot(db);
                    if (state == null || Describe(db, state).Status != SaveStatus.Ready ||
                        state.Ship.Climate != ship.Climate) return null;
                    var frame = Capture(state);
                    var site = IslandChart.MooredAt(vessel);
                    if (site == null || vessel.Helm != HelmSource.None || !PassageTrail.Landed(frame, site.Id))
                        return null;
                    var local = Context(state.Book, frame, null);
                    if (!local.Reachable || local.Port?.Id != site.Id) return null;
                    var now = new WeatherClock(frame.Seed, frame.Tick, ship.Climate).Current;
                    var ordered = PassageTrail.Ordered(db, state.Book);
                    var news = new PortNews(local, now, ordered, state.Ship.EventHistory?.Entries);
                    // 现场回调可能关闭柜台或切换世界。只交付仍与问询时一致的结果。
                    if (!MarketStore.SameVoyage(frame, Capture(state)) || authorizedPort() != site.Id ||
                        !Bound || RequiresReload || state.Revision != GameState.Revision ||
                        !MarketStore.SameVessel(frame.Boat, vessel.ExportSnapshot())) return null;
                    return news;
                }
                catch (Exception e) when (e is TradeChangedException || IsReadError(e)) { return null; }
                finally { readingNews = false; }
            }
        }
    }
}

