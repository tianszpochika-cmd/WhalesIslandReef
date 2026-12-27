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
    /// <summary>v3 仅持久化已核准的投影和经济日志。初值来自真实新游戏或已有快照。</summary>
    internal static class MarketStore
    {
        internal static void Migrate(SqliteDb db)
        {
            // 玩家行在同一事务内重建，故外键延迟到提交。清除旧市场只限确认新游戏。
            db.Execute(@"CREATE TABLE market_state(
                player_id TEXT PRIMARY KEY REFERENCES players(id) DEFERRABLE INITIALLY DEFERRED,
                revision INTEGER NOT NULL, market_day INTEGER NOT NULL, receipt_count INTEGER NOT NULL,
                town_json TEXT NOT NULL, village_json TEXT NOT NULL, rules_version INTEGER NOT NULL,
                opening_json TEXT NOT NULL);
                CREATE TABLE trade_receipts(
                player_id TEXT NOT NULL REFERENCES market_state(player_id) ON DELETE CASCADE,
                order_id TEXT NOT NULL, revision INTEGER NOT NULL, port_id TEXT NOT NULL, ship_id TEXT NOT NULL,
                side INTEGER NOT NULL, item_id TEXT NOT NULL, units INTEGER NOT NULL,
                gross INTEGER NOT NULL, tax INTEGER NOT NULL, delta INTEGER NOT NULL,
                issued INTEGER NOT NULL, tick INTEGER NOT NULL,
                PRIMARY KEY(player_id, order_id), UNIQUE(player_id, revision));
                CREATE TABLE asset_postings(
                player_id TEXT NOT NULL REFERENCES market_state(player_id) ON DELETE CASCADE,
                sequence INTEGER NOT NULL, kind TEXT NOT NULL, source_id TEXT NOT NULL, tick INTEGER NOT NULL,
                PRIMARY KEY(player_id, sequence), UNIQUE(player_id, kind, source_id));
                PRAGMA user_version=3;");
        }

        internal static string MakeOpening(PlayerState player, ShipState ship, string revision)
        {
            // 开账后不可变。旧版余额、耐久及货物不是新游戏默认值。
            var type = ShipTypeSeed.Find(ship.ShipTypeId) ?? throw new InvalidDataException("未知船型");
            VesselLoading.CheckMass(ship.Cargo, type.CargoMax, null, type.Id);
            return SaveJson.Stringify(new Dictionary<string, object>
            {
                ["version"] = 1, ["owner"] = player.Id, ["ship"] = ship.Id,
                ["type"] = ship.ShipTypeId, ["revision"] = revision, ["money"] = player.Money,
                ["hull"] = ship.Hull, ["max_hull"] = ship.HullMax, ["slots"] = type.CargoMax, ["cargo"] = ship.Cargo
            });
        }

        internal static void Initialize(SqliteDb db, string playerId, string opening)
        {
            var book = MarketBook.Empty();
            db.Execute("INSERT INTO market_state VALUES(?,?,?,?,?,?,?,?)", playerId, book.Revision,
                book.Day, book.Count, Pack(book, book.Town), Pack(book, book.Village), MarketBook.RulesVersion, opening);
        }

        // 按订单顺序保存可反查的天气依据。读档时先用历史时刻重算，再核对这里的记录。
        // 此字段不参与定价，不能用存入的倍率覆盖天气模型。未发生过天气交易的港口沿用旧格式。
        private static List<object> Observations(MarketBook book, string port)
        {
            var entries = new List<object>();
            foreach (var receipt in book.WeatherOrders)
            {
                var q = receipt.Quote;
                if (q.PortId != port) continue;
                var w = q.Weather;
                // 港口内按唯一修订号索引。订单号由原账本核验，外部更名仍走航次重新确认流程。
                entries.Add(new List<object> { q.Revision, q.Issued, receipt.Tick, (long)w.Seed,
                    (long)w.Model, (long)w.Condition, (long)w.BasisPoints });
                if (q.Warrant!=null)
                {
                    var rule=q.Warrant;
                    var row=(List<object>)entries[entries.Count-1];
                    row.AddRange(new object[] { (long)rule.Authority,(long)rule.Other,rule.War,
                        rule.Inspection,rule.Wanted,(long)rule.Reputation,rule.Recognized,q.Covert,q.Seized,
                        (long)rule.RebateBps,rule.ReleaseAt,rule.ClearAt });
                    if (q.Search!=SearchPenalty.None) row.Add((long)q.Search);
                }
            }
            return entries;
        }

        // 同一笔换购在市场和资产流水各有一份可相互核对的投影，旧开账文本始终不改。
        private const string YardKey = "shipyardV1";

        private static Dictionary<string, object> YardFields(YardReceipt yard)
        {
            var data = new Dictionary<string, object>
            {
                ["id"] = yard.ConfirmationId, ["owner"] = yard.Owner, ["ship"] = yard.ShipId,
                ["port"] = yard.PortId, ["from"] = yard.FromType, ["to"] = yard.ToType,
                ["passage"] = yard.PassageId, ["number"] = (long)yard.PassageNumber,
                ["through"] = (long)yard.ThroughSequence, ["sequence"] = yard.PostingSequence,
                ["revision"] = yard.Revision, ["tick"] = yard.Tick, ["age"] = (long)yard.AgeDays,
                ["hull"] = (long)yard.OldHull, ["before"] = (long)yard.MoneyBefore,
                ["charge"] = (long)yard.Charge, ["allowance"] = (long)yard.Allowance,
                ["due"] = (long)yard.Due, ["after"] = (long)yard.MoneyAfter
            };
            // 按字段名字序编码，以免依赖 Dictionary 实现细节。摘要只校验一致性。
            var keys = new List<string>(data.Keys);
            keys.Sort(StringComparer.Ordinal);
            var fields = new List<object> { YardReceipt.Source };
            foreach (var key in keys) { fields.Add(key); fields.Add(data[key]); }
            using var hash = SHA256.Create();
            data.Add("seal", Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(SaveJson.Stringify(fields)))));
            return data;
        }

        private static void VerifyYard(Dictionary<string, object> data, YardReceipt yard)
        {
            if (!data.TryGetValue(YardKey, out var raw) || !(raw is Dictionary<string, object> actual))
                throw new InvalidDataException("镇上船坞凭证缺失");
            var expected = YardFields(yard);
            if (actual.Count != expected.Count) throw new InvalidDataException("船坞凭证字段不符");
            foreach (var field in expected)
                if (!actual.TryGetValue(field.Key, out var value) || !Equals(field.Value, value))
                    throw new InvalidDataException("船坞凭证与历史重放不符");
            data.Remove(YardKey);
        }

        private static string Pack(MarketBook book, TradePort port)
        {
            var stock = new Dictionary<string, int>();
            foreach (var pair in port.Stock) stock.Add(pair.Key, pair.Value);
            var data = new Dictionary<string, object>
            {
                ["stock"] = stock, ["cash"] = port.Cash, ["tax"] = port.Treasury,
                ["tariffBps"] = port.TariffBps, ["eventBps"] = port.EventBps
            };
            if (port.Id == Goods.Town && book.Yard != null) data.Add(YardKey, YardFields(book.Yard));
            if (port.Id == Goods.Town && book.HullPostingCount != 0)
                data.Add(HullPostingStore.Key, HullPostingStore.Pack(book));
            if (port.Id == Goods.Town && book.Refits.Count != 0)
                data.Add(RefitStore.Key, RefitStore.Pack(book));
            if (port.Id == Goods.Town && book.SeaOrders.Count != 0)
                data.Add(SeaStore.Key, SeaStore.Pack(book));
            var weather = Observations(book, port.Id);
            if (weather.Count != 0) data.Add("weatherV1", weather);
            return SaveJson.Stringify(data);
        }

        private static long Number(Dictionary<string, object> row, string name) =>
            row[name] is long n ? n : throw new InvalidDataException("市场整数无效 " + name);

        private static void CheckPort(MarketBook book, TradePort expected, Dictionary<string, object> row, string key)
        {
            var data = SaveJson.ParseDict(SaveJson.RequiredString(row, key));
            if (expected.Id == Goods.Town && book.Yard != null) VerifyYard(data, book.Yard);
            if (expected.Id == Goods.Town && book.HullPostingCount != 0)
            {
                if (!data.TryGetValue(HullPostingStore.Key, out var all) || !(all is List<object> changes) ||
                    changes.Count != book.HullPostingCount) throw new InvalidDataException("船货明细与资产流水数量不符");
                data.Remove(HullPostingStore.Key);
            }
            if (expected.Id == Goods.Town && book.Refits.Count != 0)
            {
                if (!data.TryGetValue(RefitStore.Key, out var fits) || !(fits is List<object> records) ||
                    records.Count != book.Refits.Count) throw new InvalidDataException("改装凭证数量不符");
                data.Remove(RefitStore.Key);
            }
            if (expected.Id == Goods.Town && book.SeaOrders.Count != 0)
            {
                if (!data.TryGetValue(SeaStore.Key, out var sea) || !(sea is List<object> actions) ||
                    actions.Count != book.SeaOrders.Count) throw new InvalidDataException("战斗流水数量不符");
                data.Remove(SeaStore.Key);
            }
            var weather = Observations(book, expected.Id);
            if (weather.Count > 0)
            {
                if (!data.TryGetValue("weatherV1", out var raw) || !(raw is List<object> rows) ||
                    rows.Count != weather.Count) throw new InvalidDataException("港口天气凭证缺失");
                for (int i = 0; i < rows.Count; i++)
                {
                    var entry = (List<object>)weather[i];
                    if (!(rows[i] is List<object> actual) || actual.Count != entry.Count)
                        throw new InvalidDataException("港口天气凭证格式无效");
                    for (int j = 0; j < entry.Count; j++)
                        if (!Equals(entry[j], actual[j])) throw new InvalidDataException("港口天气与成交不符");
                }
                data.Remove("weatherV1");
            }
            SaveJson.RequireFields(data, "stock", "cash", "tax", "tariffBps", "eventBps");
            if (!(data["stock"] is Dictionary<string, object> stock) || stock.Count != expected.Stock.Count ||
                Number(data, "cash") != expected.Cash || Number(data, "tax") != expected.Treasury ||
                Number(data, "tariffBps") != expected.TariffBps || Number(data, "eventBps") != expected.EventBps)
                throw new InvalidDataException("港口账簿与回执不符");
            foreach (var pair in expected.Stock)
                if (Number(stock, pair.Key) != pair.Value)
                    throw new InvalidDataException("港口库存与回执不符");
        }

        private static AssetReplay Opening(string json, string player, ShipState ship)
        {
            var initial = SaveJson.ParseDict(json);
            SaveJson.RequireFields(initial, "version", "owner", "ship", "type", "revision", "money",
                "hull", "max_hull", "slots", "cargo");
            var type = ShipTypeSeed.Find(SaveJson.RequiredString(initial, "type"));
            if (type == null || Number(initial, "version") != 1 || SaveJson.RequiredString(initial, "owner") != player ||
                SaveJson.RequiredString(initial, "ship") != ship.Id ||
                string.IsNullOrWhiteSpace(SaveJson.RequiredString(initial, "revision")) ||
                Number(initial, "max_hull") != type.HullMax || Number(initial, "slots") != type.CargoMax ||
                !(initial["cargo"] is Dictionary<string, object> raw))
                throw new InvalidDataException("开账归属或船型不匹配");
            var cargo = new Dictionary<string, int>();
            foreach (var pair in raw) cargo.Add(pair.Key, SaveJson.ReadInt(pair.Value));
            VesselLoading.CheckMass(cargo, type.CargoMax, null, type.Id);
            return new AssetReplay(SaveJson.GetInt(initial, "money"),
                VesselLoading.Describe(ship.Id, type.CargoMax, SaveJson.GetInt(initial, "hull"), type.HullMax, cargo, type.Id), type.Id);
        }

        private static void CheckDesign(SqliteDb db, string id)
        {
            var spec = HullDesign.Find(id);
            var seed = ShipTypeSeed.Find(id);
            var rows = db.Query("SELECT cargo_max,crew_max,cannon_max,hull_max,price FROM ship_type_defs WHERE id=?", id);
            if (spec == null || seed == null || rows.Count != 1 ||
                seed.CargoMax != spec.CargoSlots || seed.CrewMax != spec.CrewLimit ||
                seed.CannonMax != spec.CannonLimit || seed.HullMax != spec.MaxHull || seed.Price != spec.ListPrice ||
                Number(rows[0],"cargo_max") != spec.CargoSlots || Number(rows[0],"crew_max") != spec.CrewLimit ||
                Number(rows[0],"cannon_max") != spec.CannonLimit || Number(rows[0],"hull_max") != spec.MaxHull ||
                Number(rows[0],"price") != spec.ListPrice)
                throw new InvalidDataException("船型种子与账簿载荷或标价不符");
        }

        private static void CheckVessel(SqliteDb db, ShipState ship, VoyageSnapshot voyage,
            PassageTrail trail, MarketBook book, AssetReplay projection)
        {
            if (ship.ShipTypeId != projection.ShipTypeId ||
                voyage != null && voyage.Boat.ShipTypeId != ship.ShipTypeId)
                throw new InvalidDataException("船型与资产历史或实时船位不符");
            if (book.Yard == null)
            {
                if (ship.ShipTypeId == YardReceipt.Replacement && (trail != null || voyage != null || book.PostingCount != 0))
                    throw new InvalidDataException("无换船来源的纵帆船仅可读取初始种子");
                if (trail != null && !trail.AllPosesMatch(ship.ShipTypeId))
                    throw new InvalidDataException("未交船的航次中出现另一船型");
            }
            else CheckDesign(db, YardReceipt.Original);
            CheckDesign(db, ship.ShipTypeId);
            var current = HullDesign.Find(ship.ShipTypeId);
            if (ship.HullMax != current.MaxHull || ship.CrewCapacity != current.CrewLimit ||
                ship.CrewIds.Count > current.CrewLimit || ship.Cannons < 0 || ship.Cannons > current.CannonLimit ||
                book.SeaOrders.Count > 0 && ship.Cannons != book.Guns ||
                ship.LoadedCount < 0 || ship.LoadedCount > ship.Cannons || projection.Capacity != RefitRules.Slots(current.Id, book.Fitted) ||
                RefitRules.Decode(ship.ShipTypeId, ship.Upgrades) != book.Fitted)
                throw new InvalidDataException("在册船只与有效载荷不符");
            VesselLoading.CheckMass(ship.Cargo, projection.Capacity, voyage?.Boat, ship.ShipTypeId, book.Fitted);
        }

        internal static MarketBook Read(SqliteDb db, PlayerState player, ShipState ship, VoyageSnapshot voyage,
            PassageTrail trail, out string opening)
        {
            var rows = db.Query("SELECT * FROM market_state LIMIT 2");
            if (rows.Count != 1 || SaveJson.RequiredString(rows[0], "player_id") != player.Id)
                throw new InvalidDataException("市场世界身份错误");
            var state = rows[0];
            if (Number(state, "rules_version") != MarketRulesV1.Version)
                throw new InvalidDataException("未知市场规则版本");
            opening = SaveJson.RequiredString(state, "opening_json");
            var assets = Opening(opening, player.Id, ship);
            var book = MarketBook.Empty();
            long previous = 0, sequence = 0;
            int deliveryCursor = 0;
            HullPostingStore hulls = null;
            RefitStore refits = null;
            SeaStore seaStore = null;
            var journal = db.Query(@"SELECT p.player_id AS owner,p.kind,p.source_id,p.sequence,p.tick AS posted,r.*
                FROM asset_postings p LEFT JOIN trade_receipts r
                ON p.player_id=r.player_id AND p.source_id=r.order_id AND p.kind IN ('trade-v1','provision-v1',?,?,?,?,?)
                ORDER BY p.sequence", MarketWeather.Source,ForeignOffice.Legal,ForeignOffice.Covert,ForeignOffice.PaidSearch,ForeignOffice.HeldSearch);
            foreach (var row in journal)
            {
                // 后续航损、奖励必须各自持有可验凭证。禁止把外部传来的金额当作已授权事件。
                if (Number(row, "sequence") != ++sequence || SaveJson.RequiredString(row, "owner") != player.Id)
                    throw new InvalidDataException("资产流水序号或归属异常");
                string kind = SaveJson.RequiredString(row, "kind");
                if (kind == SeaReceipt.Source)
                {
                    long posted = Number(row,"posted");
                    if (voyage == null || trail == null || posted < previous || posted > voyage.Tick)
                        throw new InvalidDataException("战斗时刻或航次无效");
                    seaStore ??= new SeaStore(state);
                    seaStore.Replay(book,assets,trail,player.Id,SaveJson.RequiredString(row,"source_id"),posted,sequence);
                    previous = posted;
                    continue;
                }
                if (kind == RefitReceipt.Source)
                {
                    long posted = Number(row, "posted");
                    if (voyage == null || trail == null || posted < previous || posted > voyage.Tick)
                        throw new InvalidDataException("改装时间或航次缺失");
                    refits ??= new RefitStore(state);
                    refits.Replay(book, assets, trail, player.Id, SaveJson.RequiredString(row, "source_id"), posted, sequence);
                    previous = posted;
                    continue;
                }
                if (kind == HullPosting.Source)
                {
                    long posted = Number(row, "posted");
                    if (voyage == null || trail == null || posted < previous || posted > voyage.Tick)
                        throw new InvalidDataException("船损时钟或航次缺失");
                    hulls ??= new HullPostingStore(state);
                    hulls.Replay(book, assets, trail, player.Id, SaveJson.RequiredString(row, "source_id"), posted, sequence);
                    previous = posted;
                    continue;
                }
                if (kind == YardReceipt.Source)
                {
                    long posted = Number(row, "posted");
                    var town = SaveJson.ParseDict(SaveJson.RequiredString(state, "town_json"));
                    if (voyage == null || trail == null || trail.Home != Goods.Town || posted < previous ||
                        posted > voyage.Tick || book.Yard != null || !town.TryGetValue(YardKey, out var value) ||
                        !(value is Dictionary<string, object> proof))
                        throw new InvalidDataException("船坞时间、归属或来源无效");
                    int number = SaveJson.GetInt(proof, "number");
                    if (number < 1 || number > trail.Number) throw new InvalidDataException("交易航次未知");
                    var receipt = assets.ReplayYard(book, player.Id, SaveJson.RequiredString(row, "source_id"),
                        trail.PassageId(number), number, posted);
                    if (receipt.PostingSequence != sequence || !trail.YardWindow(receipt))
                        throw new InvalidDataException("换船时刻或航次边界不符");
                    previous = posted;
                    continue;
                }
                if (kind == PayrollRulesV1.Source)
                {
                    if (trail == null || book.PayrollCount >= trail.Payments.Count || voyage == null)
                        throw new InvalidDataException("缺失航次薪酬凭证");
                    var payroll = trail.Payments[book.PayrollCount];
                    if (payroll.ConfirmationId != SaveJson.RequiredString(row, "source_id") ||
                        payroll.PaidTick != Number(row, "posted") || payroll.PaidTick < previous ||
                        payroll.PaidTick > voyage.Tick)
                        throw new InvalidDataException("工资流水与凭证不符");
                    assets.ReplayPayroll(book, payroll);
                    previous = payroll.PaidTick;
                    continue;
                }
                var side = (TradeSide)SaveJson.GetInt(row, "side");
                var search=kind==ForeignOffice.PaidSearch ? SearchPenalty.Fine :
                    kind==ForeignOffice.HeldSearch ? SearchPenalty.Custody : SearchPenalty.None;
                bool governed=kind==ForeignOffice.Legal || kind==ForeignOffice.Covert || search!=SearchPenalty.None;
                bool weather = kind == MarketWeather.Source || governed;
                if (weather ? side != TradeSide.Buy && side != TradeSide.Sell :
                    kind != (side == TradeSide.Provision ? ProvisionRulesV1.Source : "trade-v1"))
                    throw new InvalidDataException("未知资产流水来源");
                long issued = Number(row, "issued"), tick = Number(row, "tick");
                if (voyage == null || issued < previous || tick > voyage.Tick || tick < issued ||
                    Number(row, "posted") != tick || SaveJson.RequiredString(row, "player_id") != player.Id ||
                    SaveJson.RequiredString(row, "ship_id") != ship.Id ||
                    SaveJson.RequiredString(row, "order_id") != SaveJson.RequiredString(row, "source_id"))
                    throw new InvalidDataException("成交时间、流水或船只不符");
                long day = MarketRulesV1.DayAt(tick);
                if (MarketRulesV1.DayAt(issued) != day) throw new InvalidDataException("跨日旧报价");
                book.Advance(day);
                assets.ReplayTrade(book, player.Id, SaveJson.RequiredString(row, "order_id"),
                    SaveJson.RequiredString(row, "port_id"), (TradeSide)SaveJson.GetInt(row, "side"),
                    SaveJson.RequiredString(row, "item_id"), SaveJson.GetInt(row, "units"),
                    Number(row, "revision"), issued, tick, Number(row, "gross"), Number(row, "tax"), Number(row, "delta"),
                    weather ? voyage.Seed : (int?)null, ship.Climate,governed,kind==ForeignOffice.Covert || search!=SearchPenalty.None,search);
                if (side == TradeSide.Provision && (ship.Provisions == null ||
                    !ship.Provisions.MatchDelivery(book.Find(SaveJson.RequiredString(row, "order_id")), ref deliveryCursor)))
                    throw new InvalidDataException("船舶补给入库与成交凭证不一致");
                previous = tick;
            }
            if (book.Provisions.Orders != (ship.Provisions?.Deliveries ?? 0))
                throw new InvalidDataException("补给来源与数量记录不一致");
            long cursor = Number(state, "market_day");
            if (cursor < book.Day || cursor > (voyage == null ? 0 : MarketRulesV1.DayAt(voyage.Tick)))
                throw new InvalidDataException("市场游标越界");
            book.Advance(cursor);
            if (book.PayrollCount != (trail?.Payments.Count ?? 0) || sequence != book.PostingCount ||
                book.Count != Number(state, "receipt_count") || book.Revision != Number(state, "revision") ||
                Number(db.Query("SELECT count(*) AS n FROM trade_receipts")[0], "n") != book.Count)
                throw new InvalidDataException("市场账簿缺行或版本错误");
            CheckPort(book, book.Town, state, "town_json");
            CheckPort(book, book.Village, state, "village_json");
            if (!assets.Matches(player.Money, ship.Hull, ship.Cargo))
                throw new InvalidDataException("玩家资产与历史流水不符");
            CheckVessel(db, ship, voyage, trail, book, assets);
            return book;
        }

        internal static void Write(SqliteDb db, string playerId, MarketBook book, TradeReceipt receipt)
        {
            if (receipt != null)
            {
                var q = receipt.Quote;
                db.Execute("INSERT INTO trade_receipts VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?)",
                    playerId, receipt.OrderId, q.Revision, q.PortId, q.ShipId, (int)q.Side, q.ItemId,
                    q.Units, q.Gross, q.Tax, q.Delta, q.Issued, receipt.Tick);
                db.Execute("INSERT INTO asset_postings VALUES(?,?,?,?,?)",
                    playerId, book.PostingCount, q.Side == TradeSide.Provision ? ProvisionRulesV1.Source :
                        q.Search==SearchPenalty.Fine ? ForeignOffice.PaidSearch :
                        q.Search==SearchPenalty.Custody ? ForeignOffice.HeldSearch :
                        q.Covert ? ForeignOffice.Covert : q.Warrant!=null ? ForeignOffice.Legal :
                        q.Weather != null ? MarketWeather.Source : "trade-v1",
                    receipt.OrderId, receipt.Tick);
            }
            db.Execute(@"UPDATE market_state SET revision=?,market_day=?,receipt_count=?,town_json=?,village_json=?
                WHERE player_id=?", book.Revision, book.Day, book.Count, Pack(book, book.Town), Pack(book, book.Village), playerId);
        }

        /// <summary>调用方已核验现场船长会话与操作距离。预检不改市场，不足额时仍返回可展示的估价。</summary>
        internal static YardStatus PreviewYard(MarketBook book, PlayerState player, ShipState ship,
            PassageTrail trail, VoyageSnapshot site, out ShipyardEstimate estimate)
        {
            estimate = null;
            if (book == null || player == null || ship == null || trail == null || trail.Home != Goods.Town ||
                ship.Id != player.ShipId || !PassageTrail.Landed(site, Goods.Town)) return YardStatus.NoAccess;
            if (book.AwaitingTow) return YardStatus.NoAccess;
            if (book.Yard != null || ship.ShipTypeId == YardReceipt.Replacement) return YardStatus.SameDesign;
            if (ship.ShipTypeId != YardReceipt.Original || site.Boat.ShipTypeId != ship.ShipTypeId ||
                (site.Boat.LastTick != site.Tick && !(site.Tick == 0 && site.Boat.LastTick == -1)) ||
                player.Money < 0 || ship.CrewIds == null || ship.Cargo == null)
                return YardStatus.Invalid;
            var original = HullDesign.Find(YardReceipt.Original);
            if (ship.HullMax != original.MaxHull || ship.Hull < 0 || ship.Hull > ship.HullMax ||
                ship.LoadedCount < 0 || ship.LoadedCount > ship.Cannons)
                return YardStatus.InvalidManifest;
            if (RefitRules.Decode(original.Id, ship.Upgrades) != book.Fitted) return YardStatus.InvalidManifest;
            var hold = VesselLoading.Describe(ship.Id, RefitRules.Slots(original.Id, book.Fitted), ship.Hull,
                ship.HullMax, ship.Cargo, original.Id, book.Fitted);
            if (!hold.TryGetUsage(out int slots, out int kg) || kg > hold.MaxKilograms ||
                FishingBoat.Restore(site.Boat).CargoMass != kg) return YardStatus.InvalidManifest;
            var weather = new WeatherClock(site.Seed, site.Tick, ship.Climate).Current;
            var visit = new YardVisit(Goods.Town, true, trail.Departed, slots, ship.CrewIds.Count,
                ship.Cannons, 2 * IslandChart.Town.PierHalfWidth, 5, 2.5 + weather.Tide);
            var status = ShipyardPlan.Replace(visit, new HullSurvey(original, ship.Hull, kg, refit: book.Fitted),
                YardReceipt.Replacement, out var plan);
            if (status != YardStatus.Ready) return status;
            long age = MarketRulesV1.DayAt(site.Tick);
            if (age < book.Day || age > int.MaxValue) return YardStatus.Invalid;
            estimate = ShipyardEstimate.Exchange(player.Money, original.ListPrice, (int)age, ship.Hull,
                ship.HullMax, plan.After.Design.ListPrice);
            return YardStatus.Ready;
        }

        internal static YardReceipt PrepareYard(MarketBook book, PlayerState player, ShipState ship,
            PassageTrail trail, VoyageSnapshot site, string confirmationId)
        {
            if (PreviewYard(book, player, ship, trail, site, out var estimate) != YardStatus.Ready ||
                !estimate.Affordable) throw new InvalidOperationException("船坞资格或余额不足");
            return new YardReceipt(book, player.Id, ship.Id, confirmationId, trail.PassageId(trail.Number),
                trail.Number, site.Tick, player.Money, ship.Hull);
        }

        internal static void WriteYard(SqliteDb db, string owner, MarketBook book, YardReceipt receipt)
        {
            if (receipt == null || receipt.Owner != owner)
                throw new InvalidOperationException("换船回执归属不符");
            book.RecordYard(receipt);
            db.Execute("INSERT INTO asset_postings VALUES(?,?,?,?,?)", owner, book.PostingCount,
                YardReceipt.Source, receipt.ConfirmationId, receipt.Tick);
            Write(db, owner, book, null);
        }

        internal static void RequirePostingCursor(SqliteDb db, MarketBook book, PlayerState player, VoyageSnapshot frame)
        {
            var check = db.Query(@"SELECT revision,receipt_count,
                (SELECT COUNT(*) FROM asset_postings WHERE player_id=?) AS postings,
                COALESCE((SELECT tick FROM asset_postings WHERE player_id=? ORDER BY sequence DESC LIMIT 1),0) AS previous
                FROM market_state WHERE player_id=?", player.Id, player.Id, player.Id);
            if (check.Count != 1 || Number(check[0],"revision") != book.Revision ||
                Number(check[0],"receipt_count") != book.Count || Number(check[0],"postings") != book.PostingCount ||
                Number(check[0],"previous") > frame.Tick)
                throw new InvalidOperationException("船货变更早于既有流水或账簿版本已过期");
        }

        /// <summary>原柜台完成现场核验后调用。以支付前船体和资产重新核对，未提交前不发布余额或改装。</summary>
        internal static RefitReceipt PostRefit(SqliteDb db, MarketBook book, PlayerState player, ShipState ship,
            PassageTrail trail, VoyageSnapshot frame, string id, TrialRefit target)
        {
            if (db == null || book == null || player == null || ship == null || ship.Id != player.ShipId ||
                trail == null || trail.Home != Goods.Town || trail.Departed || !PassageTrail.Landed(frame, Goods.Town) ||
                frame.Boat.ShipTypeId != ship.ShipTypeId || !ship.State.TryGetValue("flooding", out var water) ||
                water != 0 || book.Fitted != RefitRules.Decode(ship.ShipTypeId, ship.Upgrades))
                throw new InvalidOperationException("本船不在首镇筹备，或存在积水、改装记录异常");
            var design = HullDesign.Find(ship.ShipTypeId);
            if (design == null || ship.HullMax != design.MaxHull || ship.CrewIds.Count > design.CrewLimit ||
                ship.Cannons < 0 || ship.Cannons > design.CannonLimit)
                throw new InvalidOperationException("改装现场船型与名册不符");
            VesselLoading.CheckMass(ship.Cargo, RefitRules.Slots(design.Id, book.Fitted), frame.Boat, design.Id, book.Fitted);
            RequirePostingCursor(db, book, player, frame);
            var receipt = new RefitReceipt(book, player.Id, ship.Id, ship.ShipTypeId, trail.PassageId(trail.Number),
                trail.Number, frame.Tick, id, target, player.Money, ship.Hull, ship.Cargo);
            if (!trail.RefitWindow(receipt, book.PayrollCount)) throw new InvalidOperationException("改装归属无效");
            book.RecordRefit(receipt);
            db.Execute("INSERT INTO asset_postings VALUES(?,?,?,?,?)", player.Id, receipt.PostingSequence,
                RefitReceipt.Source, receipt.Id, receipt.Tick);
            Write(db, player.Id, book, null);
            return receipt;
        }

        /// <summary>只接受同一事务内主管系统已核准的原船现场和变化结果。不得在此分配货物或改现金。</summary>
        internal static void PostHull(SqliteDb db, MarketBook book, PlayerState player, ShipState ship,
            PassageTrail trail, VoyageSnapshot frame, string id, string kind, int hullAfter,
            IDictionary<string,int> cargoAfter, string recoveredFrom)
        {
            if (db == null || book == null || player == null || ship == null || trail == null || frame == null ||
                ship.Id != player.ShipId || frame.Boat.ShipTypeId != ship.ShipTypeId)
                throw new InvalidOperationException("船货变更须绑定原船、玩家与航次");
            var type = HullDesign.Find(ship.ShipTypeId);
            if (type == null || type.MaxHull != ship.HullMax) throw new InvalidOperationException("船型或耐久上限无效");
            if (book.Fitted != RefitRules.Decode(type.Id, ship.Upgrades))
                throw new InvalidOperationException("船损前的改装位与账本不符");
            VesselLoading.CheckMass(ship.Cargo, RefitRules.Slots(type.Id, book.Fitted), frame.Boat, type.Id, book.Fitted);
            RequirePostingCursor(db, book, player, frame);
            if (kind == "broadside" && (!trail.Departed || trail.ReturnTick.HasValue ||
                frame.Skiff != null || frame.Mode == "shore" || frame.BerthId != null))
                throw new InvalidOperationException("战斗船损须在实际出海期间结算");
            var change = new HullPosting(book, player.Id, ship.Id, ship.ShipTypeId, trail.PassageId(trail.Number),
                trail.Number, frame.Tick, id, kind, recoveredFrom, ship.Hull, ship.Cargo, hullAfter, cargoAfter);
            if (!trail.HullWindow(change, book.PayrollCount)) throw new InvalidOperationException("船货变更归属无效");
            book.RecordHull(change);
            db.Execute("INSERT INTO asset_postings VALUES(?,?,?,?,?)", player.Id, change.PostingSequence,
                HullPosting.Source, change.Id, change.Tick);
            Write(db, player.Id, book, null);
        }

        /// <summary>只接收战斗系统核准的实际变化。传入的船只可以是同一事务内船损过账后的临时投影。</summary>
        internal static SeaReceipt PostSea(SqliteDb db, MarketBook book, PlayerState player, ShipState ship,
            PassageTrail trail, VoyageSnapshot frame, string id, SeaTrade kind, string battleId,
            int solid, int chain, int grape, IDictionary<string,int> cargoAfter)
        {
            if (db == null || book == null || player == null || ship == null || trail == null || frame == null ||
                player.ShipId != ship.Id || frame.Boat.ShipTypeId != ship.ShipTypeId || frame.Skiff != null ||
                frame.ConflictingIslandId != null || book.Guns != ship.Cannons ||
                book.Fitted != RefitRules.Decode(ship.ShipTypeId, ship.Upgrades))
                throw new InvalidOperationException("装备或交锋现场与实船不符");
            if (kind == SeaTrade.Outfit || kind == SeaTrade.Restock)
            {
                if (trail.Departed || trail.Home != Goods.Town || !PassageTrail.Landed(frame,Goods.Town) ||
                    kind == SeaTrade.Outfit && ship.LoadedCount != 0)
                    throw new InvalidOperationException("装备或补弹须在首镇整备期");
            }
            // 抵达泊位或正在登记返港的同一帧，仍允许以无奖励的撤退结束原战局。
            else if (!trail.Departed || kind != SeaTrade.Escape &&
                (frame.Mode == "shore" || frame.BerthId != null || trail.ReturnTick.HasValue))
                throw new InvalidOperationException("战斗记录要求实际离港");
            VesselLoading.CheckMass(ship.Cargo, RefitRules.Slots(ship.ShipTypeId, book.Fitted),
                frame.Boat, ship.ShipTypeId, book.Fitted);
            RequirePostingCursor(db,book,player,frame);
            var order = new SeaReceipt(book,player.Id,ship.Id,ship.ShipTypeId,trail.PassageId(trail.Number),
                trail.Number,frame.Tick,id,kind,battleId,solid,chain,grape,player.Money,ship.Cargo,cargoAfter);
            if (!trail.SeaWindow(order,book.PayrollCount)) throw new InvalidOperationException("战斗归属无效");
            book.RecordSea(order);
            db.Execute("INSERT INTO asset_postings VALUES(?,?,?,?,?)",player.Id,order.PostingSequence,
                SeaReceipt.Source,order.Id,order.Tick);
            Write(db,player.Id,book,null);
            return order;
        }

        internal static void WritePayroll(SqliteDb db, string owner, MarketBook book, PayrollReceipt receipt)
        {
            book.RecordPayroll();
            db.Execute("INSERT INTO asset_postings VALUES(?,?,?,?,?)", owner, book.PostingCount,
                PayrollRulesV1.Source, receipt.ConfirmationId, receipt.PaidTick);
            Write(db, owner, book, null);
        }

        internal static void RequireSameAssets(PlayerState saved, ShipState ship, PlayerState player, ShipState active)
        {
            if (!ForeignOffice.SameScores(saved.Reputation,player.Reputation) ||
                !MatchesApproved(saved, ship, player, active, null, null))
                throw new InvalidOperationException("活动资产与已提交快照不符");
        }

        internal static bool MatchesApproved(PlayerState actual, ShipState ship, PlayerState player,
            ShipState expected, TradePost money, VesselLoading load, PayrollReceipt payroll = null, YardReceipt yard = null,
            RefitReceipt refit = null, SeaReceipt sea = null)
        {
            if (actual.Id != player.Id || actual.ShipId != expected.Id || ship.Id != expected.Id ||
                ship.ShipTypeId != (yard?.ToType ?? expected.ShipTypeId) ||
                actual.Money != (money?.MoneyAfter ?? payroll?.MoneyAfter ?? yard?.MoneyAfter ?? refit?.MoneyAfter ?? sea?.MoneyAfter ?? player.Money) ||
                ship.Hull != (yard != null ? HullDesign.Find(yard.ToType).MaxHull : load?.Hull ?? expected.Hull)) return false;
            if (yard != null && (load != null || money != null || payroll != null || yard.Owner != player.Id ||
                yard.ShipId != ship.Id || expected.ShipTypeId != yard.FromType || expected.Hull != yard.OldHull ||
                player.Money != yard.MoneyBefore || !PassageTrail.SameMembers(ship.CrewIds, expected.CrewIds))) return false;
            if (ship.Cannons != (sea?.GunsAfter ?? expected.Cannons)) return false;
            if (sea != null)
            {
                if (yard != null || money != null || payroll != null || refit != null ||
                    sea.Owner != player.Id || sea.ShipId != expected.Id || sea.ShipTypeId != expected.ShipTypeId ||
                    sea.GunsBefore != expected.Cannons || sea.MoneyBefore != player.Money ||
                    !SeaReceipt.SameItems(sea.CargoAfter,ship.Cargo) ||
                    load == null && !SeaReceipt.SameItems(sea.CargoBefore,expected.Cargo)) return false;
            }
            var upgrades = expected.Upgrades;
            if (refit != null)
            {
                if (yard != null || money != null || load != null || payroll != null || refit.Owner != player.Id ||
                    refit.ShipId != expected.Id || refit.ShipTypeId != expected.ShipTypeId ||
                    refit.MoneyBefore != player.Money || refit.Hull != expected.Hull ||
                    refit.Before != RefitRules.Decode(expected.ShipTypeId, upgrades) ||
                    !PassageTrail.SameMembers(ship.CrewIds, expected.CrewIds)) return false;
                upgrades = RefitRules.With(expected.ShipTypeId, upgrades, refit.After);
            }
            else if (yard != null && RefitRules.Decode(expected.ShipTypeId, upgrades) != TrialRefit.None)
                upgrades = RefitRules.With(expected.ShipTypeId, upgrades, TrialRefit.None);
            if (!Whalebone.Systems.Survival.SupplyState.SameStores(ship.Upgrades, upgrades)) return false;
            var cargo = load?.Cargo ?? expected.Cargo;
            if (cargo.Count != ship.Cargo.Count) return false;
            foreach (var pair in cargo)
                if (!ship.Cargo.TryGetValue(pair.Key, out int n) || n != pair.Value) return false;
            return true;
        }

        internal static bool SameVoyage(VoyageSnapshot left, VoyageSnapshot right)
        {
            if (left == null || right == null) return left == right;
            return left.Seed == right.Seed && left.Tick == right.Tick && left.Mode == right.Mode &&
                left.ShoreId == right.ShoreId && left.BerthId == right.BerthId &&
                left.X == right.X && left.Y == right.Y && left.Z == right.Z && left.Yaw == right.Yaw &&
                SkiffStore.Same(left.Skiff, right.Skiff) && SameVessel(left.Boat, right.Boat);
        }

        internal static bool SameVessel(VesselSnapshot left, VesselSnapshot right)
        {
            var fields = left.ToFields();
            var expected = right.ToFields();
            if (fields.Count != expected.Count) return false;
            foreach (var pair in fields)
                if (!expected.TryGetValue(pair.Key, out var value) || !Equals(pair.Value, value)) return false;
            return true;
        }
    }
}
