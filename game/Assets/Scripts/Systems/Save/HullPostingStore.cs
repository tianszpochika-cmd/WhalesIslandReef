using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Whalebone.Systems.Economy;

namespace Whalebone.Systems.Save
{
    /// <summary>船货分录随首镇账保存。入账先后以 asset_postings 为准，完整货舱取自逐笔历史投影。</summary>
    internal sealed class HullPostingStore
    {
        internal const string Key = "hullV1";
        private readonly List<object> entries;
        private string priorSeal = "";

        internal HullPostingStore(Dictionary<string, object> state)
        {
            var town = SaveJson.ParseDict(SaveJson.RequiredString(state, "town_json"));
            if (!town.TryGetValue(Key, out var raw) || !(raw is List<object> rows) || rows.Count == 0)
                throw new InvalidDataException("船货凭证缺失");
            entries = rows;
        }

        private static Dictionary<string,object> Cargo(IReadOnlyDictionary<string,int> items)
        {
            var result = new Dictionary<string,object>(StringComparer.Ordinal);
            var keys = new List<string>(items.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (var key in keys) result.Add(key, (long)items[key]);
            return result;
        }

        private static Dictionary<string,object> Fields(HullPosting entry, string previous)
        {
            var data = new Dictionary<string,object>
            {
                ["id"] = entry.Id, ["kind"] = entry.Kind, ["owner"] = entry.Owner, ["ship"] = entry.ShipId,
                ["type"] = entry.ShipTypeId, ["passage"] = entry.PassageId,
                ["number"] = (long)entry.PassageNumber, ["through"] = (long)entry.ThroughSequence,
                ["sequence"] = entry.PostingSequence, ["revision"] = entry.Revision, ["tick"] = entry.Tick,
                ["hullBefore"] = (long)entry.HullBefore, ["hullAfter"] = (long)entry.HullAfter,
                ["cargoBefore"] = Cargo(entry.CargoBefore), ["cargoAfter"] = Cargo(entry.CargoAfter),
                ["recoveredFrom"] = entry.RecoveredFrom
            };
            // 固定字段次序和整数，避免依赖不同运行库的浮点格式。摘要只用于本地一致性校验。
            var body = new List<object> { HullPosting.Source, previous };
            var keys = new List<string>(data.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (var key in keys) { body.Add(key); body.Add(data[key]); }
            using var hash = SHA256.Create();
            data.Add("seal", Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(SaveJson.Stringify(body)))));
            return data;
        }

        internal static List<object> Pack(MarketBook book)
        {
            var result = new List<object>(book.HullPostingCount);
            string previous = "";
            foreach (var entry in book.HullPostings)
            {
                var data = Fields(entry, previous);
                previous = (string)data["seal"];
                result.Add(data);
            }
            return result;
        }

        private static void Compare(Dictionary<string,object> expected, Dictionary<string,object> actual)
        {
            if (actual.Count != expected.Count) throw new InvalidDataException("船货凭证字段数量不符");
            foreach (var pair in expected)
            {
                if (!actual.TryGetValue(pair.Key, out var value)) throw new InvalidDataException("缺失船货字段");
                if (pair.Value is Dictionary<string,object> goods && value is Dictionary<string,object> cargo)
                    Compare(goods, cargo);
                else if (!Equals(pair.Value, value))
                    throw new InvalidDataException("船货凭证与前序资产或摘要不符");
            }
        }

        internal void Replay(MarketBook book, AssetReplay assets, PassageTrail trail, string owner,
            string id, long tick, long sequence)
        {
            if (book.HullPostingCount >= entries.Count ||
                !(entries[book.HullPostingCount] is Dictionary<string,object> row) ||
                !(row["cargoAfter"] is Dictionary<string,object> cargo) ||
                row["recoveredFrom"] != null && !(row["recoveredFrom"] is string))
                throw new InvalidDataException("船货凭证结构错误");
            int number = SaveJson.GetInt(row, "number");
            if (number < 1 || number > trail.Number) throw new InvalidDataException("未知的船损航次");
            var next = new Dictionary<string,int>(StringComparer.Ordinal);
            foreach (var pair in cargo) next.Add(pair.Key, SaveJson.ReadInt(pair.Value));
            var entry = assets.ReplayHull(book, owner, trail.PassageId(number), number, tick, id,
                SaveJson.RequiredString(row,"kind"), (string)row["recoveredFrom"], SaveJson.GetInt(row,"hullAfter"), next);
            if (entry.PostingSequence != sequence || !trail.HullWindow(entry, book.PayrollCount))
                throw new InvalidDataException("船损发生在所属航次之外");
            var expected = Fields(entry, priorSeal);
            Compare(expected, row);
            priorSeal = (string)expected["seal"];
        }
    }
}
