using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Whalebone.Systems.Economy;

namespace Whalebone.Systems.Save
{
    /// <summary>随首镇账簿保存装备、弹药及战果，按资产序号展开。战斗过程快照由战斗系统另外核对。</summary>
    internal sealed class SeaStore
    {
        internal const string Key = "seaV1";
        private readonly List<object> rows;
        private string previous = "";

        internal SeaStore(Dictionary<string,object> state)
        {
            var town = SaveJson.ParseDict(SaveJson.RequiredString(state, "town_json"));
            if (!(town[Key] is List<object> items) || items.Count == 0)
                throw new InvalidDataException("战斗流水缺少明细");
            rows = items;
        }

        private static Dictionary<string,object> Manifest(IReadOnlyDictionary<string,int> items)
        {
            var result = new Dictionary<string,object>(StringComparer.Ordinal);
            var keys = new List<string>(items.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (var key in keys) result.Add(key, (long)items[key]);
            return result;
        }

        private static Dictionary<string,object> Fields(SeaReceipt order, string previous)
        {
            var values = new Dictionary<string,object>
            {
                ["id"] = order.Id, ["kind"] = (long)order.Kind, ["owner"] = order.Owner,
                ["ship"] = order.ShipId, ["type"] = order.ShipTypeId, ["battle"] = order.BattleId,
                ["passage"] = order.PassageId, ["number"] = (long)order.PassageNumber,
                ["sequence"] = order.PostingSequence, ["through"] = (long)order.ThroughSequence,
                ["tick"] = order.Tick, ["revision"] = order.Revision,
                ["before"] = (long)order.MoneyBefore, ["after"] = (long)order.MoneyAfter,
                ["fee"] = (long)order.Charge, ["installed"] = (long)order.GunsAfter,
                ["spentSolid"] = (long)order.SolidSpent, ["spentChain"] = (long)order.ChainSpent,
                ["spentGrape"] = (long)order.GrapeSpent, ["solid"] = (long)order.SolidAfter,
                ["chain"] = (long)order.ChainAfter, ["grape"] = (long)order.GrapeAfter,
                ["cargoBefore"] = Manifest(order.CargoBefore), ["cargoAfter"] = Manifest(order.CargoAfter)
            };
            // 与现有改装、船损一样，摘要仅用于本机数据一致性检查，不替代现场权限。
            var keys = new List<string>(values.Keys);
            keys.Sort(StringComparer.Ordinal);
            var content = new List<object> { SeaReceipt.Source, previous };
            foreach (var k in keys) { content.Add(k); content.Add(values[k]); }
            using var hash = SHA256.Create();
            values.Add("seal", Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(SaveJson.Stringify(content)))));
            return values;
        }

        internal static List<object> Pack(MarketBook book)
        {
            var result = new List<object>(book.SeaOrders.Count);
            string last = "";
            foreach (var order in book.SeaOrders)
            {
                var row = Fields(order, last);
                result.Add(row);
                last = (string)row["seal"];
            }
            return result;
        }

        private static void Match(Dictionary<string,object> expected, Dictionary<string,object> actual)
        {
            if (expected.Count != actual.Count) throw new InvalidDataException("战斗明细字段数量不符");
            foreach (var pair in expected)
            {
                if (!actual.TryGetValue(pair.Key,out var item)) throw new InvalidDataException("缺少战斗字段");
                if (pair.Value is Dictionary<string,object> cargo && item is Dictionary<string,object> items)
                    Match(cargo, items);
                else if (!Equals(pair.Value,item)) throw new InvalidDataException("战斗明细与前序账目不符");
            }
        }

        internal void Replay(MarketBook book, AssetReplay assets, PassageTrail trail, string owner,
            string id, long tick, long sequence)
        {
            if (book.SeaOrders.Count >= rows.Count || !(rows[book.SeaOrders.Count] is Dictionary<string,object> row) ||
                !(row["cargoAfter"] is Dictionary<string,object> raw) ||
                row["battle"] != null && !(row["battle"] is string))
                throw new InvalidDataException("战斗凭证格式不符");
            int number = SaveJson.GetInt(row,"number");
            if (number < 1 || number > trail.Number) throw new InvalidDataException("战斗所属航次无效");
            var cargo = new Dictionary<string,int>(StringComparer.Ordinal);
            foreach (var entry in raw) cargo.Add(entry.Key,SaveJson.ReadInt(entry.Value));
            var receipt = assets.ReplaySea(book,owner,trail.PassageId(number),number,tick,id,
                (SeaTrade)SaveJson.GetInt(row,"kind"),(string)row["battle"],SaveJson.GetInt(row,"spentSolid"),
                SaveJson.GetInt(row,"spentChain"),SaveJson.GetInt(row,"spentGrape"),cargo);
            if (receipt.PostingSequence != sequence || !trail.SeaWindow(receipt,book.PayrollCount))
                throw new InvalidDataException("装备或战利品无法归入当前航次");
            var fields = Fields(receipt,previous);
            Match(fields,row);
            previous = (string)fields["seal"];
        }
    }
}
