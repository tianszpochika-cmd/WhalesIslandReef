using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Survival;

namespace Whalebone.Systems.Save
{
    /// <summary>只保存起点、人数变化和实际发放记录。恢复按同一版规则重演，库存投影须逐项吻合。</summary>
    internal static class SupplyStore
    {
        internal const string Key = "survival";
        internal const string RevisionPrefix = "supply1_";

        private static Dictionary<string, object> Body(SupplyState state, string ship, int seed)
        {
            var history = new List<object>(state.History.Count);
            foreach (var e in state.History)
                history.Add(new object[] { e.Tick, e.Id, (int)e.Action, e.Amount });
            return new Dictionary<string, object>
            {
                ["version"] = state.Deliveries == 0 ? 1 : 2, ["ship"] = ship, ["seed"] = seed, ["tick"] = state.Tick,
                ["origin"] = state.Origin, ["people"] = state.StartingPeople,
                ["water"] = state.StartingWater, ["food"] = state.StartingFood, ["history"] = history
            };
        }

        // 完整性标记用于发现丢行、改号和写入故障。不是联网校验，也不代替现场授权。
        private static string Stamp(Dictionary<string, object> body)
        {
            using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(SaveJson.Stringify(body))));
        }

        internal static Dictionary<string, object> Encode(SupplyState state, string ship, int seed)
        {
            var fields = Body(state, ship, seed);
            fields.Add("check", Stamp(fields));
            return fields;
        }

        internal static SupplyState Read(object raw, ShipState ship, VoyageSnapshot voyage)
        {
            if (!(raw is Dictionary<string, object> fields) || voyage == null)
                throw new InvalidDataException("补给快照缺失航行坐标");
            SaveJson.RequireFields(fields, "version", "ship", "seed", "tick", "origin", "people", "water", "food",
                "history", "check");
            int version = SaveJson.GetInt(fields, "version");
            if ((version != 1 && version != 2) || SaveJson.RequiredString(fields, "ship") != ship.Id ||
                SaveJson.GetInt(fields, "seed") != voyage.Seed || !(fields["tick"] is long tick) || tick != voyage.Tick ||
                !(fields["origin"] is long origin) || origin < 0 || origin > tick ||
                !(fields["history"] is List<object> history))
                throw new InvalidDataException("补给版本、船只或时钟不一致");
            int people = SaveJson.GetInt(fields, "people");
            if (people < 1 || people > ship.CrewCapacity + 1)
                throw new InvalidDataException("补给期初定员无效");
            var state = new SupplyState(origin, people, SaveJson.GetInt(fields, "water"), SaveJson.GetInt(fields, "food"));
            foreach (var rawEntry in history)
            {
                if (!(rawEntry is List<object> entry) || entry.Count != 4 || !(entry[0] is long when) ||
                    when < state.Tick || when > tick || !(entry[1] is string id))
                    throw new InvalidDataException("补给流水缺失或时间回退");
                var action = (SupplyAction)SaveJson.ReadInt(entry[2]);
                int amount = SaveJson.ReadInt(entry[3]);
                state.Advance(when);
                if (action == 0)
                {
                    if (id != "" || amount < 1 || amount > ship.CrewCapacity + 1 || amount == state.People)
                        throw new InvalidDataException("定员变更无效");
                    state.SetPeople(amount);
                }
                else if (version == 2 && SupplyState.Paid(action))
                    state.Receive(id, SupplyState.Kind(action), amount);
                else if (!Market.ValidId(id) || state.Apply(voyage.Seed, ship.Climate, id, action) != amount)
                    throw new InvalidDataException("补给记录与实际产出不符");
            }
            state.Advance(tick);
            if ((state.Deliveries > 0) != (version == 2) ||
                state.People != ship.CrewIds.Count + 1 || !SupplyState.SameStores(state.ExportStores(), ship.Supplies) ||
                SaveJson.RequiredString(fields, "check") != Stamp(Body(state, ship.Id, voyage.Seed)))
                throw new InvalidDataException("补给库存、定员或回执不符");
            return state;
        }

        internal static bool Same(SupplyState a, SupplyState b)
        {
            if (a == null || b == null) return a == b;
            if (a.Tick != b.Tick || a.Origin != b.Origin || a.StartingPeople != b.StartingPeople ||
                a.StartingWater != b.StartingWater || a.StartingFood != b.StartingFood ||
                a.History.Count != b.History.Count) return false;
            for (int i = 0; i < a.History.Count; i++)
            {
                var x = a.History[i];
                var y = b.History[i];
                if (x.Tick != y.Tick || x.Action != y.Action || x.Id != y.Id || x.Amount != y.Amount) return false;
            }
            return true;
        }
    }
}
