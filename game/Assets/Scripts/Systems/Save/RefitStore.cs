using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    /// <summary>改装不生成贸易货单。付款和拆卸随原市场快照保存，历史船型、工费及余款从开账重算。</summary>
    internal sealed class RefitStore
    {
        internal const string Key = "refitV1";
        private readonly List<object> rows;
        private string priorSeal = "";

        internal RefitStore(Dictionary<string, object> state)
        {
            var town = SaveJson.ParseDict(SaveJson.RequiredString(state, "town_json"));
            if (!(town[Key] is List<object> all) || all.Count == 0)
                throw new InvalidDataException("改装凭证缺失");
            rows = all;
        }

        private static Dictionary<string, object> Fields(RefitReceipt r, string previous)
        {
            var data = new Dictionary<string, object>
            {
                ["id"] = r.Id, ["owner"] = r.Owner, ["ship"] = r.ShipId, ["type"] = r.ShipTypeId,
                ["port"] = r.PortId, ["passage"] = r.PassageId, ["number"] = (long)r.PassageNumber,
                ["through"] = (long)r.ThroughSequence, ["sequence"] = r.PostingSequence,
                ["revision"] = r.Revision, ["tick"] = r.Tick, ["hull"] = (long)r.Hull,
                ["slots"] = (long)r.SlotsUsed, ["kg"] = (long)r.Kilograms,
                ["before"] = (long)r.Before, ["after"] = (long)r.After,
                ["funds"] = (long)r.MoneyBefore, ["charge"] = (long)r.Charge, ["balance"] = (long)r.MoneyAfter
            };
            // 只作本地完整性核对，不充当安装授权。不同运行库均按相同键序和整数表示。
            var body = new List<object> { RefitReceipt.Source, previous };
            var keys = new List<string>(data.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (var key in keys) { body.Add(key); body.Add(data[key]); }
            using var hash = SHA256.Create();
            data.Add("seal", Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(SaveJson.Stringify(body)))));
            return data;
        }

        internal static List<object> Pack(MarketBook book)
        {
            var rows = new List<object>(book.Refits.Count);
            string previous = "";
            foreach (var entry in book.Refits)
            {
                var fields = Fields(entry, previous);
                previous = (string)fields["seal"];
                rows.Add(fields);
            }
            return rows;
        }

        internal void Replay(MarketBook book, AssetReplay assets, PassageTrail trail, string owner,
            string id, long tick, long sequence)
        {
            if (book.Refits.Count >= rows.Count || !(rows[book.Refits.Count] is Dictionary<string,object> row))
                throw new InvalidDataException("改装明细与流水不匹配");
            int number = SaveJson.GetInt(row, "number");
            if (number < 1 || number > trail.Number) throw new InvalidDataException("改装所属航次不明");
            var target = (TrialRefit)SaveJson.GetInt(row, "after");
            var entry = assets.ReplayRefit(book, owner, trail.PassageId(number), number, tick, id, target);
            if (entry.PostingSequence != sequence || !trail.RefitWindow(entry, book.PayrollCount))
                throw new InvalidDataException("改装不属于本航次筹备期");
            var expected = Fields(entry, priorSeal);
            if (row.Count != expected.Count) throw new InvalidDataException("改装凭证字段数量错误");
            foreach (var pair in expected)
                if (!row.TryGetValue(pair.Key, out var value) || !Equals(value, pair.Value))
                    throw new InvalidDataException("改装明细与前序资产、货舱或工费不一致");
            priorSeal = (string)expected["seal"];
        }
    }
}
