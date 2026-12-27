using Whalebone.Systems.Factions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    /// <summary>仅记录实地登记、离港、返港确认。现金、成本和利润每次从已核准市场凭证独立核对。</summary>
    internal sealed class PassageTrail
    {
        internal const string Key = "passages";
        internal const string Marker = "_passage1";
        private readonly string owner, ship, series;
        // 第 0 条为登记，奇数为已离港，偶数为确认返抵本港。
        private readonly List<Mark> marks = new List<Mark>();
        internal string Home => marks[0].Pose.ShoreId;
        internal bool Departed => marks.Count % 2 == 0;
        internal int StartCursor => marks[Departed ? marks.Count - 2 : marks.Count - 1].Cursor;
        private Mark Last => marks[marks.Count - 1];
        internal long? ReturnTick => Departed ? Last.Return?.Tick : null;
        internal bool HasPayrollData { get; private set; }
        internal readonly List<PayrollReceipt> Payments = new List<PayrollReceipt>();
        internal IReadOnlyList<string> DepartureCrew => Departed ? Last.Crew : null;
        // v1 允许未封账时调整名单。v3 只记录一次历史过渡，原始出发名单不变。
        private bool hasLegacyRoster;
        internal IReadOnlyList<string> LockedCrew => Departed ? Last.CrewAtUpgrade ?? Last.Crew : null;
        internal int Number => (marks.Count + 1) / 2;
        internal string PassageId(int ordinal) => series + "_" + ordinal.ToString(System.Globalization.CultureInfo.InvariantCulture);

        private sealed class Mark
        {
            internal string Id, Revision, Seal;
            internal string[] Crew;
            internal string[] CrewAtUpgrade;
            internal int Cursor;
            internal VoyageSnapshot Pose;

            internal VoyageSnapshot Return;
            internal PayrollReceipt Payment;

            internal Dictionary<string, object> Fields()
            {
                var f = new Dictionary<string, object>
                {
                    ["id"] = Id, ["revision"] = Revision, ["orders"] = Seal, ["through"] = Cursor,
                    ["pose"] = Pose.ToFields(), ["crew"] = Crew
                };
                if (CrewAtUpgrade != null) f.Add("crewAtUpgrade", CrewAtUpgrade);
                if (Return != null) f.Add("return", Return.ToFields());
                if (Payment != null) f.Add("payment", PayrollCodec.Encode(Payment));
                return f;
            }
        }

        private PassageTrail(string owner, string ship, string series)
        {
            this.owner = owner;
            this.ship = ship;
            this.series = series;
        }

        internal static PassageTrail Start(string owner, string ship, string revision,
            string[] crew, VoyageSnapshot frame, TradeReceipt[] receipts)
        {
            if (!Landed(frame, frame.ShoreId)) throw new InvalidOperationException("登记须在商业港上岸");
            var log = new PassageTrail(owner, ship, Guid.NewGuid().ToString("N")) { HasPayrollData = true };
            log.Record("", revision, crew, frame, receipts);
            return log;
        }

        internal static bool Landed(VoyageSnapshot frame, string port)
            => frame != null && frame.Skiff == null && frame.Mode == "shore" && frame.ShoreId == port && frame.BerthId == port &&
               IslandChart.Find(port)?.HasMarket == true && frame.ConflictingIslandId == null;

        internal bool CanDepart(VoyageSnapshot frame)
        {
            if (frame == null || frame.Mode != "helm" || frame.BerthId != null || frame.ConflictingIslandId != null)
                return false;
            return Outside(IslandChart.Find(Home), FishingBoat.Restore(frame.Boat));
        }

        internal static bool Outside(IslandSite site, FishingBoat boat)
        {
            if (site == null || !site.HasMarket || boat.Helm == HelmSource.None || boat.IsGrounded || boat.IsAnchored ||
                boat.Speed <= .01 || !IslandChart.CanOccupy(boat.ShipTypeId, boat.X, boat.Z, boat.Heading) ||
                IslandChart.Nearest(boat.X, boat.Z) != site) return false;
            double dx = boat.X - site.MoorX(boat.ShipTypeId), dz = boat.Z - site.MoorZ(boat.ShipTypeId);
            double limit = site.PierHalfWidth + (boat.ShipTypeId == "sloop"
                ? HullDesign.Find(boat.ShipTypeId).OverallLength * .5 : IslandSite.HalfLength);
            return dx * dx + dz * dz > limit * limit;
        }

        internal bool CanReturn(VoyageSnapshot frame) => Departed && frame != null && frame.Skiff == null && frame.BerthId == Home &&
            frame.Tick > Last.Pose.Tick && frame.ConflictingIslandId == null;

        internal void SetReturn(VoyageSnapshot frame, string[] actual)
        {
            if (!CanReturn(frame) || ReturnTick.HasValue) throw new InvalidOperationException("尚未回到原港或已经登记");
            if (!HasPayrollData && !SameMembers(Last.Crew, actual))
            {
                Last.CrewAtUpgrade = (string[])actual.Clone();
                hasLegacyRoster = true;
            }
            if (!SameMembers(LockedCrew, actual)) throw new InvalidOperationException("当前名册与冻结名册不符");
            Last.Return = frame;
            HasPayrollData = true;
        }

        // 未结账又起锚时保留出港步与名册，撤销旧到港步。下次以新的实际返港时刻核算。
        internal void InvalidateReturn(VoyageSnapshot frame)
        {
            if (Departed && ReturnTick.HasValue && frame?.BerthId != Home) Last.Return = null;
        }

        internal PayrollReceipt FindPayment(string id) => Payments.Find(p => p.ConfirmationId == id);

        internal void Record(string confirmation, string revision, string[] members,
            VoyageSnapshot frame, TradeReceipt[] receipts, PayrollReceipt payment = null)
        {
            if (payment != null)
            {
                Payments.Add(payment);
                HasPayrollData = true;
            }
            int after = marks.Count == 0 ? 0 : marks[marks.Count - 1].Cursor;
            marks.Add(new Mark
            {
                Id = confirmation, Revision = revision, Cursor = receipts.Length, Payment = payment,
                Crew = (string[])members.Clone(), Pose = frame,
                Seal = OrderSeal(receipts, after, receipts.Length)
            });
        }

        internal static bool SameMembers(IReadOnlyList<string> a, IReadOnlyList<string> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }

        internal PassageStatus? Previous(string confirmation, PassageReport approved, PayChoice? choice)
        {
            for (int i = 2; i < marks.Count; i += 2)
            {
                var mark = marks[i];
                if (mark.Id != confirmation) continue;
                if (mark.Payment?.Choice != choice) return PassageStatus.Conflict;
                var statement = approved?.Current;
                return statement != null && approved.WorldId == owner && approved.ShipId == ship &&
                    approved.SaveRevision == mark.Revision && approved.CanConfirm &&
                    statement.PassageId == PassageId(i / 2) && statement.HomePort == Home &&
                    statement.AfterSequence == marks[i - 2].Cursor && statement.ThroughSequence == mark.Cursor &&
                    SameMembers(mark.Crew, statement.CrewIds)
                    ? PassageStatus.Replay : PassageStatus.Conflict;
            }
            return null;
        }

        private static string Checksum(object data, bool monoNumbers = false) =>
            HashText(SaveJson.Stringify(data, monoNumbers));

        private static string HashText(string text)
        {
            using var hash = SHA256.Create();
            return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(text)));
        }

        // 同一物理步可有多笔成交，必须以已核验的资产流水顺序为准。
        private static string OrderSeal(TradeReceipt[] receipts, int after, int through)
        {
            var rows = new List<object>(through - after);
            for (int i = after; i < through; i++)
            {
                var r = receipts[i];
                var q = r.Quote;
                rows.Add(new object[] { r.OrderId, q.WorldId, q.PlayerId, q.ShipId, q.PortId, q.Revision, q.Issued,
                    r.Tick, (int)q.Side, q.ItemId, q.Units, q.Gross, q.Tax, q.Delta });
                if (q.Search!=SearchPenalty.None) rows.Add(new object[]{"patrol",i,(int)q.Search});
            }
            return Checksum(rows);
        }

        internal static TradeReceipt[] Ordered(SqliteDb db, MarketBook book)
        {
            var rows = db.Query("SELECT sequence,kind,source_id FROM asset_postings WHERE kind IN ('trade-v1','provision-v1',?,?,?,?,?) ORDER BY sequence",
                MarketWeather.Source,ForeignOffice.Legal,ForeignOffice.Covert,ForeignOffice.PaidSearch,ForeignOffice.HeldSearch);
            if (rows.Count != book.Count) throw new InvalidDataException("账本与流水长度不同");
            var receipts = new TradeReceipt[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                // MarketStore.Read 已逐项验证全资产序号。航次的原始游标仍只统计贸易回执。
                receipts[i] = book.Find(SaveJson.RequiredString(rows[i], "source_id"))
                    ?? throw new InvalidDataException("缺少市场核准的回执");
            }
            return receipts;
        }

        internal static bool MatchesOrders(TradeStatement report, TradeReceipt[] ordered)
        {
            if (report.AfterSequence < 0 || report.ThroughSequence != ordered.Length ||
                report.Receipts.Count != ordered.Length - report.AfterSequence) return false;
            for (int i = 0; i < report.Receipts.Count; i++)
            {
                var approved = report.Receipts[i];
                var current = ordered[i + report.AfterSequence];
                if (approved.OrderId != current.OrderId || approved.Tick != current.Tick ||
                    approved.Revision != current.Revision || !approved.Quote.SameRequest(current.Quote)) return false;
            }
            return true;
        }

        private Dictionary<string, object> Body()
        {
            var items = new List<object>(marks.Count);
            foreach (var m in marks) items.Add(m.Fields());
            return new Dictionary<string, object> { ["version"] = hasLegacyRoster ? 3 : HasPayrollData ? 2 : 1, ["owner"] = owner, ["ship"] = ship,
                ["series"] = series, ["marks"] = items };
        }

        internal Dictionary<string, object> Encode()
        {
            var body = Body();
            body.Add("check", Checksum(body));
            return body;
        }

        internal static bool Same(PassageTrail a, PassageTrail b)
            => a == null || b == null ? a == b : SaveJson.Stringify(a.Body()) == SaveJson.Stringify(b.Body());

        internal static PassageTrail Decode(object data, string owner, string ship, VoyageSnapshot voyage)
        {
            if (voyage == null || !(data is Dictionary<string, object> fields))
                throw new InvalidDataException("缺失航次凭证");
            SaveJson.RequireFields(fields, "version", "owner", "ship", "series", "marks", "check");
            string series = SaveJson.RequiredString(fields, "series");
            int version = SaveJson.GetInt(fields, "version");
            if ((version != 1 && version != 2 && version != 3) || !Guid.TryParseExact(series, "N", out _) ||
                owner != SaveJson.RequiredString(fields, "owner") || ship != SaveJson.RequiredString(fields, "ship") ||
                !(fields["marks"] is List<object> entries) || entries.Count == 0)
                throw new InvalidDataException("未知航次账簿或归属不符");
            var trail = new PassageTrail(owner, ship, series) { HasPayrollData = version >= 2 };
            var confirmations = new HashSet<string>(StringComparer.Ordinal);
            int after = 0;
            long lastTick = -1;
            foreach (var item in entries)
            {
                if (!(item is Dictionary<string, object> raw)) throw new InvalidDataException("航次记录无效");
                if (version == 3 && raw.ContainsKey("crewAtUpgrade"))
                {
                    if (trail.hasLegacyRoster || trail.Payments.Count != 0 || trail.marks.Count % 2 != 1)
                        throw new InvalidDataException("历史名册过渡重复或次序错误");
                    if (raw.ContainsKey("return"))
                        SaveJson.RequireFields(raw, "id", "revision", "orders", "through", "pose", "crew", "crewAtUpgrade", "return");
                    else SaveJson.RequireFields(raw, "id", "revision", "orders", "through", "pose", "crew", "crewAtUpgrade");
                    trail.hasLegacyRoster = true;
                }
                else if (version >= 2 && raw.ContainsKey("return"))
                    SaveJson.RequireFields(raw, "id", "revision", "orders", "through", "pose", "crew", "return");
                else if (version >= 2 && raw.ContainsKey("payment"))
                    SaveJson.RequireFields(raw, "id", "revision", "orders", "through", "pose", "crew", "payment");
                else SaveJson.RequireFields(raw, "id", "revision", "orders", "through", "pose", "crew");
                if (!(raw["crew"] is List<object> crew)) throw new InvalidDataException("船员凭证无效");
                var mark = new Mark
                {
                    Id = SaveJson.RequiredString(raw, "id"),
                    Revision = SaveJson.RequiredString(raw, "revision"),
                    Seal = SaveJson.RequiredString(raw, "orders"),
                    Cursor = SaveJson.GetInt(raw, "through"),
                    Pose = VoyageSnapshot.FromFields(raw["pose"]),
                    Crew = SaveJson.RequiredStrings(crew).ToArray(),
                    CrewAtUpgrade = raw.TryGetValue("crewAtUpgrade", out var upgraded) ? SaveJson.RequiredStrings(upgraded).ToArray() : null,
                    Return = raw.TryGetValue("return", out var arrival) ? VoyageSnapshot.FromFields(arrival) : null,
                    Payment = raw.TryGetValue("payment", out var pay) ? PayrollCodec.Decode(pay) : null
                };
                for (int i = 0; i < mark.Crew.Length; i++)
                    if (string.IsNullOrWhiteSpace(mark.Crew[i]) || i > 0 && string.CompareOrdinal(mark.Crew[i - 1], mark.Crew[i]) >= 0)
                        throw new InvalidDataException("船员归属或顺序异常");
                if (mark.CrewAtUpgrade != null)
                {
                    if (SameMembers(mark.Crew, mark.CrewAtUpgrade)) throw new InvalidDataException("历史名册没有差异");
                    for (int i = 0; i < mark.CrewAtUpgrade.Length; i++)
                        if (string.IsNullOrWhiteSpace(mark.CrewAtUpgrade[i]) ||
                            i > 0 && string.CompareOrdinal(mark.CrewAtUpgrade[i - 1], mark.CrewAtUpgrade[i]) >= 0)
                            throw new InvalidDataException("历史实际在船名册无效");
                }
                int number = trail.marks.Count;
                var pose = mark.Pose;
                int through = mark.Cursor;
                if (string.IsNullOrEmpty(mark.Revision) || pose.Seed != voyage.Seed ||
                    pose.Tick <= lastTick || pose.Tick > voyage.Tick || through < after ||
                    mark.Return != null && number % 2 == 0 || mark.Payment != null && (number == 0 || number % 2 != 0))
                    throw new InvalidDataException("航次时间或凭证位置异常");
                if (number == 0)
                {
                    if (mark.Id != "" || !Landed(pose, pose.ShoreId)) throw new InvalidDataException("起点无效");
                }
                else if (number % 2 == 1)
                {
                    if (mark.Id != "" || !trail.CanDepart(pose)) throw new InvalidDataException("缺失离泊证据");
                    if (mark.Return != null && (mark.Return.Skiff != null || mark.Return.Seed != voyage.Seed || mark.Return.BerthId != trail.Home ||
                        mark.Return.Tick <= pose.Tick || mark.Return.Tick > voyage.Tick))
                        throw new InvalidDataException("返港时钟或实际泊位不符");
                }
                else if (!Landed(pose, trail.Home) || !Market.ValidId(mark.Id) || !confirmations.Add(mark.Id))
                    throw new InvalidDataException("返港确认缺失或重复");
                if (number > 0 && number % 2 == 0)
                {
                    var departure = trail.Last;
                    if (departure.Return?.Tick > pose.Tick) throw new InvalidDataException("不能在返港前结算");
                    if (mark.Payment != null)
                    {
                        var receipt = mark.Payment;
                        if (receipt.ConfirmationId != mark.Id || receipt.PassageId != trail.PassageId(number / 2) ||
                            receipt.PaidTick != pose.Tick || receipt.ThroughSequence != through ||
                            receipt.ReturnTick != departure.Return?.Tick || receipt.DepartureTick != departure.Pose.Tick ||
                            !SameMembers(mark.Crew, departure.CrewAtUpgrade ?? departure.Crew) ||
                            departure.Crew.Length != receipt.Members.Count)
                            throw new InvalidDataException("发薪与真实航段或成员不符");
                        for (int i = 0; i < departure.Crew.Length; i++)
                            if (receipt.Members[i].CrewId != departure.Crew[i] ||
                                Array.BinarySearch(mark.Crew, departure.Crew[i], StringComparer.Ordinal) < 0)
                                throw new InvalidDataException("薪酬收款人与出港名单不符");
                        trail.Payments.Add(receipt);
                    }
                }
                trail.marks.Add(mark);
                lastTick = pose.Tick;
                after = through;
            }
            if (version == 3 && !trail.hasLegacyRoster) throw new InvalidDataException("缺少过渡名册");
            var body = trail.Body();
            var check = SaveJson.RequiredString(fields, "check");
            bool matches = check == Checksum(body);
#if NET5_0_OR_GREATER
            // 离线 .NET 工具还需按 Unity 写盘时的原始数字格式独立核对同一凭证。
            if (!matches) matches = check == Checksum(body, monoNumbers: true);
#endif
            // Mono 读取 .NET 的最短十进制时，不一定能按本机 R 格式重新构造同一字节序列。
            // 兼容校验要求原文摘要完全相同，并按当前运行库重解析后严格等于已验证的类型化正文。
            if (!matches && SaveJson.CheckedBody(fields) is string original)
                matches = check == HashText(original) &&
                    SaveJson.Stringify(SaveJson.ParseDict(original)) == SaveJson.Stringify(body);
            if (!matches) throw new InvalidDataException("航次凭证不一致");
            return trail;
        }

        internal bool AllPosesMatch(string type) => marks.TrueForAll(mark =>
            mark.Pose.Boat.ShipTypeId == type && (mark.Return == null || mark.Return.Boat.ShipTypeId == type));

        // 偶数位置为本航次的筹备起点。交船恰好在筹备期间发生，不能追改前一次返港时的船型。
        internal bool YardWindow(YardReceipt yard)
        {
            if (yard == null || yard.PassageNumber < 1 || yard.PassageNumber > Number ||
                yard.PassageId != PassageId(yard.PassageNumber) || yard.PortId != Home) return false;
            int start = 2 * (yard.PassageNumber - 1);
            var before = marks[start];
            if (before.Cursor > yard.ThroughSequence || before.Pose.Tick > yard.Tick) return false;
            if (start + 1 < marks.Count)
            {
                var after = marks[start + 1];
                if (after.Cursor < yard.ThroughSequence || after.Pose.Tick < yard.Tick) return false;
            }
            for (int i = 0; i < marks.Count; ++i)
            {
                string type = i <= start ? yard.FromType : yard.ToType;
                var mark = marks[i];
                if (mark.Pose.Boat.ShipTypeId != type ||
                    mark.Return != null && mark.Return.Boat.ShipTypeId != type ||
                    mark.Id == yard.ConfirmationId) return false;
            }
            return true;
        }

        // 未离港的筹备阶段也属于当前航次。相同物理步时用已发生的薪酬数区分上一航次。
        internal bool RefitWindow(RefitReceipt receipt, int paymentsBefore)
        {
            if (receipt == null || receipt.PassageNumber < 1 || receipt.PassageNumber > Number ||
                receipt.PassageId != PassageId(receipt.PassageNumber) || receipt.PortId != Home ||
                receipt.Owner != owner || receipt.ShipId != ship) return false;
            int initial = 2 * (receipt.PassageNumber - 1);
            var opening = marks[initial];
            if (opening.Cursor > receipt.ThroughSequence || opening.Pose.Tick > receipt.Tick) return false;
            int paid = 0;
            for (int i = 0; i < marks.Count; i++)
            {
                if (marks[i].Id == receipt.Id) return false;
                if (i <= initial && marks[i].Payment != null) paid++;
            }
            if (paid != paymentsBefore) return false;
            if (initial + 1 >= marks.Count) return true;
            var departure = marks[initial + 1];
            return receipt.ThroughSequence <= departure.Cursor && receipt.Tick <= departure.Pose.Tick;
        }

        internal bool HullWindow(HullPosting posting, int paymentsBefore)
        {
            if (posting == null || posting.PassageNumber < 1 || posting.PassageNumber > Number ||
                posting.PassageId != PassageId(posting.PassageNumber) || posting.Owner != owner ||
                posting.ShipId != ship) return false;
            int initial = 2 * (posting.PassageNumber - 1);
            var opening = marks[initial];
            if (opening.Cursor > posting.ThroughSequence || opening.Pose.Tick > posting.Tick) return false;
            int paid = 0;
            for (int i = 0; i < marks.Count; i++)
            {
                if (marks[i].Id == posting.Id) return false;
                if (i <= initial && marks[i].Payment != null) paid++;
            }
            if (paymentsBefore != paid) return false;
            if (posting.Kind == "broadside" && !AtSea(initial, posting.Tick, posting.ThroughSequence,
                posting.ShipTypeId, false)) return false;
            if (initial + 1 < marks.Count)
            {
                var departure = marks[initial + 1];
                if (departure.Pose.Tick < posting.Tick && departure.Cursor > posting.ThroughSequence ||
                    departure.Pose.Tick > posting.Tick && departure.Cursor < posting.ThroughSequence) return false;
            }
            if (initial + 2 >= marks.Count) return true;
            var close = marks[initial + 2];
            return close.Cursor >= posting.ThroughSequence && close.Pose.Tick >= posting.Tick;
        }

        private bool AtSea(int initial, long tick, int cursor, string type, bool escape)
        {
            if (initial + 1 >= marks.Count) return false;
            var departure = marks[initial + 1];
            return departure.Cursor <= cursor && departure.Pose.Tick <= tick &&
                departure.Pose.Boat.ShipTypeId == type &&
                (escape || departure.Return == null || tick <= departure.Return.Tick);
        }

        // 士气、岗位和战斗时序由战斗系统裁决。此处检查过账只能发生在相应航次的实际区间内。
        internal bool SeaWindow(SeaReceipt entry, int paymentsBefore)
        {
            if (entry == null || entry.PassageNumber < 1 || entry.PassageNumber > Number ||
                entry.PassageId != PassageId(entry.PassageNumber) || entry.Owner != owner || entry.ShipId != ship)
                return false;
            int initial = 2 * (entry.PassageNumber-1);
            int paid = 0;
            for (int i=0; i<marks.Count; ++i)
            {
                if (marks[i].Id == entry.Id) return false;
                if (i <= initial && marks[i].Payment != null) ++paid;
            }
            if (paid != paymentsBefore || entry.AtPort && Home != Goods.Town) return false;
            int begin = entry.AtPort ? initial : initial+1;
            if (begin >= marks.Count || marks[begin].Cursor > entry.ThroughSequence ||
                marks[begin].Pose.Tick > entry.Tick) return false;
            if (!entry.AtPort && !AtSea(initial,entry.Tick,entry.ThroughSequence,entry.ShipTypeId,
                entry.Kind == SeaTrade.Escape)) return false;
            return begin+1 >= marks.Count || entry.ThroughSequence <= marks[begin+1].Cursor &&
                entry.Tick <= marks[begin+1].Pose.Tick;
        }

        internal bool HailWindow(int leg,string type,long start)
        {
            if (leg<1 || leg>Number) return false;
            int index=2*leg-1;
            return index<marks.Count && marks[index].Pose.Tick<=start &&
                marks[index].Pose.Boat.ShipTypeId==type &&
                (marks[index].Return==null || start<=marks[index].Return.Tick) &&
                (index+1==marks.Count || start<=marks[index+1].Pose.Tick);
        }

        internal bool SearchWindow(int leg,long tick,int cursor)
        {
            if (leg<1 || leg>Number) return false;
            int index=2*leg-1;
            return index<marks.Count && marks[index].Pose.Tick<=tick && marks[index].Cursor<=cursor &&
                (marks[index].Return==null || tick<=marks[index].Return.Tick) &&
                (index+1==marks.Count || cursor<marks[index+1].Cursor && tick<=marks[index+1].Pose.Tick);
        }

        internal void ValidateOrders(TradeReceipt[] receipts)
        {
            int after = 0;
            for (int number = 0; number < marks.Count; number++)
            {
                var mark = marks[number];
                int through = mark.Cursor;
                if (through > receipts.Length || through > 0 && receipts[through - 1].Tick > mark.Pose.Tick ||
                    through < receipts.Length && receipts[through].Tick < mark.Pose.Tick ||
                    mark.Seal != OrderSeal(receipts, after, through)) throw new InvalidDataException("交易范围或凭证不符");
                if (number % 2 == 1)
                    for (int i = after; i < through; i++)
                        if (receipts[i].Quote.PortId != Home) throw new InvalidDataException("离港前已有异地成交");
                after = through;
            }
        }

        internal static PassageReport Project(PassageTrail trail, string opening, TradeReceipt[] orders,
            string player, string revision, ShipState ship, int money, string[] crew, VoyageSnapshot site, YardReceipt yard = null,
            IReadOnlyList<HullPosting> hulls = null, IReadOnlyList<RefitReceipt> refits = null,
            IReadOnlyList<SeaReceipt> seaOrders = null)
        {
            var start = SaveJson.ParseDict(opening);
            var cargo = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var entry in (Dictionary<string, object>)start["cargo"])
                cargo.Add(entry.Key, SaveJson.ReadInt(entry.Value));
            var costs = new TradeCosts(SaveJson.GetInt(start, "money"), cargo, orders, yard, hulls, refits, seaOrders);
            var prior = new TradeStatement(costs.Through(trail?.marks[0].Cursor ?? orders.Length, 0), null, null,
                null, null, null, Array.Empty<string>());
            var closed = new List<TradeStatement>();
            TradeStatement current = null;
            var phase = PassagePhase.Unregistered;
            if (trail != null)
            {
                for (int i = 2; i < trail.marks.Count; i += 2)
                {
                    var end = trail.marks[i];
                    var part = costs.Through(end.Cursor, i / 2);
                    if (end.Payment != null) costs.ApplyPayroll(part, end.Payment);
                    var statement = new TradeStatement(part, trail.PassageId(i / 2), trail.Home,
                        trail.marks[i - 1].Pose.Tick, end.Pose.Tick, end.Id, end.Crew,
                        trail.marks[i - 1].Return?.Tick, end.Payment);
                    if (end.Payment != null && end.Payment.ProfitAfterWages != checked(statement.OperatingBeforeWages - end.Payment.WagesDue))
                        throw new InvalidDataException("已售货物成本不能支持该薪酬凭证");
                    closed.Add(statement);
                }
                long? departed = trail.Departed ? trail.marks[trail.marks.Count - 1].Pose.Tick : (long?)null;
                current = new TradeStatement(costs.Through(orders.Length, trail.Number), trail.PassageId(trail.Number), trail.Home,
                    departed, null, null, crew, trail.ReturnTick);
                phase = !departed.HasValue ? PassagePhase.Preparing :
                    Landed(site, trail.Home) && site.Tick > departed.Value ? PassagePhase.Returned : PassagePhase.AtSea;
            }
            costs.VerifyEnd(money, ship.Cargo);
            return new PassageReport(player, ship.Id, revision, phase, prior, closed, current);
        }
    }
}
