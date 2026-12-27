using System;
using System.Collections.Generic;
using System.IO;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;

namespace Whalebone.Systems.Save
{
    /// <summary>支付凭证的本地字段。重算使用冻结的经济规则，成员收入和反应按当次原值保留。</summary>
    internal static class PayrollCodec
    {
        internal static Dictionary<string, object> Encode(PayrollReceipt r)
        {
            var members = new List<object>(r.Members.Count);
            foreach (var m in r.Members)
                members.Add(new Dictionary<string, object>
                {
                    ["id"] = m.CrewId, ["name"] = m.Name, ["due"] = m.WagesDue, ["paid"] = m.WagesPaid,
                    ["bonus"] = m.Bonus, ["morale"] = m.MoraleDelta, ["loyalty"] = m.LoyaltyDelta, ["event"] = m.EventText
                });
            return new Dictionary<string, object>
            {
                ["version"] = PayrollRulesV1.Version, ["id"] = r.ConfirmationId, ["passage"] = r.PassageId,
                ["tick"] = r.PaidTick, ["through"] = r.ThroughSequence, ["choice"] = (int)r.Choice,
                ["from"] = r.DepartureTick, ["to"] = r.ReturnTick, ["days"] = r.Days, ["due"] = r.WagesDue,
                ["paid"] = r.WagesPaid, ["bonus"] = r.Bonus, ["before"] = r.MoneyBefore, ["after"] = r.MoneyAfter,
                ["profit"] = checked(r.ProfitAfterWages + r.WagesDue), ["members"] = members
            };
        }

        internal static CrewPayment CrewInput(string id, PayrollPreview p, PayLine m) => new CrewPayment(
            m.CrewId, id, m.WagesDue, m.WagesPaid, m.Bonus, m.Bonus, p.Refused, p.DepartureTick, p.ReturnTick,
            p.Choice == PayChoice.Reward);

        // 仅核对仍在名册中的成员。态度数值后续可以由值更、事件或其他船员规则改变。
        internal static void ValidateMemories(PassageTrail trail, IReadOnlyList<CrewMember> crew)
        {
            foreach (var member in crew)
            {
                var expected = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var pay in trail.Payments)
                    foreach (var line in pay.Members)
                        if (line.CrewId == member.Id)
                            expected.Add(CrewPayReaction.Prefix + pay.ConfirmationId, line.EventText);
                foreach (var note in member.Memory.ExportSnapshot().Events)
                {
                    if (!note.Kind.StartsWith(CrewPayReaction.Prefix, StringComparison.Ordinal)) continue;
                    if (!expected.TryGetValue(note.Kind, out string text) || text != note.Text)
                        throw new InvalidDataException("船员收款事实与账本不符");
                    expected.Remove(note.Kind);
                }
                if (expected.Count != 0) throw new InvalidDataException("船员缺少已提交的收款事实");
            }
        }

        internal static PayrollReceipt Decode(object raw)
        {
            if (!(raw is Dictionary<string, object> f)) throw new InvalidDataException("发薪记录不是对象");
            SaveJson.RequireFields(f, "version", "id", "passage", "tick", "through", "choice", "from", "to",
                "days", "due", "paid", "bonus", "before", "after", "profit", "members");
            if (SaveJson.GetInt(f, "version") != PayrollRulesV1.Version || !(f["tick"] is long tick) ||
                !(f["from"] is long start) || !(f["to"] is long stop) || !(f["members"] is List<object> members) ||
                f["profit"] != null && !(f["profit"] is long))
                throw new InvalidDataException("薪酬版本、日期或金额格式错误");
            string id = SaveJson.RequiredString(f, "id");
            var lines = new List<PayLine>(members.Count);
            var ids = new List<string>(members.Count);
            var names = new List<string>(members.Count);
            foreach (var obj in members)
            {
                if (!(obj is Dictionary<string, object> member)) throw new InvalidDataException("成员支付字段缺失");
                SaveJson.RequireFields(member, "id", "name", "due", "paid", "bonus", "morale", "loyalty", "event");
                string crewId = SaveJson.RequiredString(member, "id");
                string name = SaveJson.RequiredString(member, "name");
                lines.Add(new PayLine(crewId, name, SaveJson.GetInt(member, "due"), SaveJson.GetInt(member, "paid"),
                    SaveJson.GetInt(member, "bonus"), SaveJson.GetFloat(member, "morale", -100, 100),
                    SaveJson.GetFloat(member, "loyalty", -100, 100), SaveJson.RequiredString(member, "event")));
                ids.Add(crewId);
                names.Add(name);
            }
            var preview = PayrollRulesV1.Quote((PayChoice)SaveJson.GetInt(f, "choice"), SaveJson.RequiredString(f, "passage"),
                start, stop, SaveJson.GetInt(f, "before"), (long?)f["profit"], ids, names);
            if (!preview.CanConfirm || preview.Days != SaveJson.GetInt(f, "days") ||
                preview.WagesDue != SaveJson.GetInt(f, "due") || preview.WagesPaid != SaveJson.GetInt(f, "paid") ||
                preview.Bonus != SaveJson.GetInt(f, "bonus") || preview.MoneyAfter != SaveJson.GetInt(f, "after"))
                throw new InvalidDataException("经济重放与支付记录不符");
            foreach (var member in lines)
                if (member.EventText != CrewInput(id, preview, member).Describe())
                    throw new InvalidDataException("成员收款记录与支付事实不符");
            return new PayrollReceipt(preview, lines, id, tick, SaveJson.GetInt(f, "through"));
        }
    }
}
