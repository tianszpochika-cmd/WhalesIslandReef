using System;
using System.Collections.Generic;
using System.IO;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Ecology;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Survival;

namespace Whalebone.Systems.Save
{
    /// <summary>可选的值更子记录。未安排营火时沿用原有字段和校验范围。</summary>
    internal static class CampStore
    {
        internal static Dictionary<string, object> Encode(CampRecord r) => new Dictionary<string, object>
        {
            ["version"] = 1, ["start"] = r.Start, ["stop"] = r.Stopped,
            ["status"] = (int)r.Status, ["recovered"] = r.Recovered,
            ["participants"] = new List<string>(r.Participants), ["roster"] = new List<string>(r.Roster),
            ["history"] = new List<string>(r.History)
        };

        internal static CampRecord Decode(object raw, VoyageSnapshot voyage, ShipState ship, WatchDuty duty)
        {
            if (!(raw is Dictionary<string, object> data)) throw new InvalidDataException("营火记录损坏");
            SaveJson.RequireFields(data, "version", "start", "stop", "status", "recovered", "participants", "roster", "history");
            if (SaveJson.GetInt(data, "version") != 1 || !(data["start"] is long start) || !(data["stop"] is long stop) ||
                start < 0 || start >= long.MaxValue - CampRestRules.DurationTicks || start > voyage.Tick)
                throw new InvalidDataException("营火休息的版本或时间无效");
            var participants = Names(data["participants"]);
            var roster = Names(data["roster"]);
            foreach (string id in participants)
                if (!roster.Contains(id)) throw new InvalidDataException("休息成员不在名册");
            var history = SaveJson.RequiredStrings(data["history"]);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in history)
                if (!Market.ValidId(id) || !seen.Add(id)) throw new InvalidDataException("休息指令重复或损坏");
            if (history.Count == 0 || roster.Count > ship.CrewCapacity)
                throw new InvalidDataException("名册或休息指令缺失");
            var status = (CampStatus)SaveJson.GetInt(data, "status");
            float recovered = SaveJson.GetFloat(data, "recovered", 0, participants.Count * CampRestRules.Recovery);
            var record = new CampRecord(start, stop, status, recovered, participants, roster, history);
            if (record.Active)
            {
                if (stop != 0 || recovered != 0 || voyage.Tick > record.End ||
                    Check(voyage, ship, ship.Provisions, duty, record) != CampStatus.Ready)
                    throw new InvalidDataException("未完成休息与天气、位置或值更不符");
            }
            else if (stop < start || stop > voyage.Tick ||
                status == CampStatus.Completed && (stop < record.End || stop > record.End + 1) ||
                status != CampStatus.Completed && (recovered != 0 || !CanStop(status)))
                throw new InvalidDataException("休息结算状态不一致");
            return record;
        }

        private static List<string> Names(object raw)
        {
            var names = SaveJson.RequiredStrings(raw);
            if (names.Count == 0) throw new InvalidDataException("休息名单为空");
            for (int i = 0; i < names.Count; i++)
                if (string.IsNullOrWhiteSpace(names[i]) || i > 0 && string.CompareOrdinal(names[i - 1], names[i]) >= 0)
                    throw new InvalidDataException("休息名单重复或顺序异常");
            return names;
        }

        internal static bool CanStop(CampStatus s) => s == CampStatus.Cancelled || s == CampStatus.TooFar ||
            s == CampStatus.NeedFire || s == CampStatus.Rain || s == CampStatus.NeedStores ||
            s == CampStatus.DutyChanged || s == CampStatus.Interrupted;

        internal static CampStatus Check(VoyageSnapshot frame, ShipState ship, SupplyState supplies,
            WatchDuty duty, CampRecord current)
        {
            if (frame == null || frame.Skiff != null || frame.Mode != "shore" || frame.ShoreId != IslandChart.Islet.Id ||
                frame.BerthId != frame.ShoreId || !ReefPatch.InRange(frame.X, frame.Y, frame.Z))
                return CampStatus.TooFar;
            return Conditions(frame.Tick, new WeatherClock(frame.Seed, frame.Tick, ship.Climate).Current.Rain,
                ship, supplies, duty, current);
        }

        // 仅供进行中的物理步检查。正式入档仍由 Check 校验真实的整船与角色快照。
        internal static CampStatus Conditions(long tick, double rain, ShipState ship, SupplyState supplies,
            WatchDuty duty, CampRecord current)
        {
            if (rain > 0) return CampStatus.Rain;
            if (supplies == null || supplies.FireUntil <= tick) return CampStatus.NeedFire;
            if (supplies.Water <= 0 || supplies.Food + supplies.Fruit <= 0 || supplies.WaterDebt > 0 ||
                supplies.FoodDebt > 0 || supplies.NextWater <= tick || supplies.NextFood <= tick)
                return CampStatus.NeedStores;
            if (duty.CaptainAtHelm || duty.HelmId != null) return CampStatus.DutyChanged;
            if (current != null)
            {
                if (current.Roster.Count != ship.CrewIds.Count) return CampStatus.DutyChanged;
                for (int i = 0; i < current.Roster.Count; i++)
                    if (!ship.CrewIds.Contains(current.Roster[i])) return CampStatus.DutyChanged;
                for (int i = 0; i < current.Participants.Count; i++)
                    if (duty.Working(current.Participants[i])) return CampStatus.DutyChanged;
            }
            return CampStatus.Ready;
        }
    }

    public static partial class SaveSystem
    {
        // F5、补给、事件共用该入口。仅检查资格，不在这些事务内发放额外恢复。
        private static CampRecord CheckCamp(Snapshot state, Snapshot old, WatchSnapshot next)
        {
            var before = old.Ship.WatchState?.Camp;
            var host = state.Ship.WatchHost?.Camp;
            if (host != null) return host.Checkpoint(before, state.Voyage, state.Ship, state.SupplyPlan, next.Duty);
            if (before != null && before.Active && next.Tick != old.Ship.WatchState.Tick)
                return before.Stop(next.Tick, CampStatus.Interrupted);
            return before;
        }
    }
}
