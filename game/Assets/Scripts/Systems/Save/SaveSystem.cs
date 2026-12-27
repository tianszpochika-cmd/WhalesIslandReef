using Whalebone.Systems.Factions;
// ============================================================
// SaveSystem —— 存档系统（P1B 真实实现：SQLite 存档 + 新游戏数据流）
//
// ★★★ 本文件是 P1A（调用方）与 P1B（实现方）之间的【唯一契约】 ★★★
// P0 定稿的 4 个公共方法签名（HasSave / NewGame / Save / Load）保持不变；
// 新增扩展（GameState、DbPath 测试覆盖）经 DEV_ROADMAP D1 统筹授权。
//
// 归属：Core（存档所有权，见 DEVELOPMENT_STANDARDS §1 与 DESIGN_BOUNDARIES §6）
// 红线：Systems/ 目录禁止 LLM / HttpClient / 网络代码 —— 本文件零网络依赖，
//       数据访问仅走本地 SQLite（sqlite.org 官方 sqlite3.dll，见 Db/ 目录）。
// 存储：Application.persistentDataPath/save.db（测试可通过 DbPath 覆盖到临时目录）
// ============================================================

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Events;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Survival;

namespace Whalebone.Systems.Save
{
    /// <summary>
    /// 新游戏初始化参数（P0 定稿，未修改）。
    /// </summary>
    public struct NewGameParams
    {
        /// <summary>船长名（由玩家输入/创建角色界面提供）。</summary>
        public string CaptainName;

        /// <summary>初始船型 ID；调用方未指定时由实现层回退为 "small_fishing"（DATA_MODELS §5）。</summary>
        public string ShipTypeId;

        /// <summary>只在玩家明确确认时传入刚刚预览的版本。空值只能创建空档。</summary>
        public string ConfirmedRevision;

        /// <summary>旧档覆盖确认必须同时核对其内容，尤其是没有独立修订号的 v1。</summary>
        public SavePreview ConfirmedLegacy;
    }

    /// <summary>
    /// 存档系统静态入口。
    /// </summary>
    public static partial class SaveSystem
    {
        private const string DbFileName = "save.db";
        private const int SchemaVersion = 3;

        /// <summary>
        /// 数据库路径覆盖（null = 使用默认 persistentDataPath）。仅测试 / 工具使用。
        /// </summary>
        internal static string DbPath { get; set; }

        internal static string ResolveDbPath()
        {
            if (!string.IsNullOrEmpty(DbPath)) return DbPath;
            return Path.Combine(Application.persistentDataPath, DbFileName);
        }

        // ============================================================
        // 公共 API（P0 定稿签名）
        // ============================================================

        // 测试路径完全隔离，不回退到真实的另一个产品目录。
        internal static string LegacyDbPath { get; set; }

        private static string LegacyPath => !string.IsNullOrEmpty(DbPath) ? LegacyDbPath :
            Path.GetFullPath(Path.Combine(Application.persistentDataPath, "..", "Whalebone", DbFileName));

        private static SaveStatus PathStatus()
        {
            bool current = File.Exists(ResolveDbPath());
            if (File.Exists(LegacyPath))
                return current ? SaveStatus.Conflict : SaveStatus.LegacyOnly;
            return current ? SaveStatus.Ready : SaveStatus.Missing;
        }

        /// <summary>只读核对目录、版本、完整性和关联。冲突时不自动选择文件。</summary>
        public static SavePreview Preview()
        {
            var status = PathStatus();
            return status == SaveStatus.Ready ? Inspect(ResolveDbPath()) : new SavePreview(status);
        }

        /// <summary>只有当前槽有另一份已提交且可读的世界时，才提供放弃本进程未保存进度的返回操作。</summary>
        public static bool ChangedOnDisk()
        {
            if (GameState.CurrentPlayer == null || string.IsNullOrEmpty(GameState.Revision)) return false;
            var next = Preview();
            return next.Status == SaveStatus.Ready && next.Version == SchemaVersion &&
                !string.IsNullOrEmpty(next.Revision) && next.Revision != GameState.Revision;
        }

        internal static SavePreview Inspect(string path)
        {
            if (!File.Exists(path)) return new SavePreview(SaveStatus.Missing);
            try
            {
                using var db = new SqliteDb(path, readOnly: true);
                db.Execute("BEGIN");
                int version = VersionOf(db);
                if (version > SchemaVersion) return new SavePreview(SaveStatus.NewerVersion, version: version);
                return Describe(db, ReadSnapshot(db));
            }
            catch (Exception ex) when (IsReadError(ex)) { return new SavePreview(SaveStatus.Corrupt); }
        }

        private static bool IsReadError(Exception ex) =>
            ex is InvalidOperationException || ex is IOException || ex is InvalidDataException ||
            ex is FormatException || ex is ArgumentException || ex is OverflowException ||
            ex is KeyNotFoundException || ex is UnauthorizedAccessException || ex is InvalidCastException ||
            ex is System.Security.Cryptography.CryptographicException;

        /// <summary>仅生成新的恢复候选，不替换源文件。调用者决定何时采用。</summary>
        internal static string CreateRecoveryCopy(string source, string directory)
        {
            using var db = new SqliteDb(source, readOnly: true);
            db.Execute("BEGIN");
            var state = ReadSnapshot(db) ?? throw new InvalidDataException("没有可恢复的快照");
            var sourcePreview = Describe(db, state);
            Directory.CreateDirectory(directory);
            string copy = Path.Combine(directory, NewId("recovery") + ".db");
            string pending = copy + ".pending";
            using (new FileStream(pending, FileMode.CreateNew, FileAccess.Write)) { }
            using (var dest = new SqliteDb(pending))
            {
                db.BackupTo(dest);
                dest.Execute("PRAGMA journal_mode=DELETE");
            }
            if (!sourcePreview.SameSource(Inspect(pending)))
                throw new InvalidDataException("恢复副本校验失败");
            File.Move(pending, copy);
            return copy;
        }

        /// <summary>是否有完整、可读且不存在目录冲突的存档。</summary>
        public static bool HasSave() => Preview().Status == SaveStatus.Ready;

        /// <summary>
        /// 初始化新游戏：生成 Player（船长/金钱 500/技能默认 1/圣玛格丽特港）
        /// + Ship（small_fishing，满耐久）+ 初始船员老水手，全部落库。
        /// </summary>
        public static void NewGame(NewGameParams p)
        {
            string captainName = string.IsNullOrEmpty(p.CaptainName) ? "无名船长" : p.CaptainName;
            string shipTypeId = string.IsNullOrEmpty(p.ShipTypeId) ? "small_fishing" : p.ShipTypeId;
            var rng = new System.Random();

            // --- 生成实体（全部数值初始化为默认值，后续由各系统裁决修改）---
            var player = PlayerState.CreateNew(NewId("player"), captainName);
            var shipType = ShipTypeSeed.Find(shipTypeId) ?? ShipTypeSeed.Find("small_fishing");
            var ship = ShipState.CreateNew(NewId("ship"), shipType, player.Id);

            // 玩家特质：随机 3-4 条（DATA_MODELS §1 约定 3-4 条）
            player.Traits = CrewRecruitment.RollTraits(rng);

            // 初始船员：老水手（固定含"老水手"经历特质 + 随机 2-3 条身体/性格特质 → 共 3-4 条）
            var sailor = CreateOldSailor(rng);
            ship.CrewIds.Add(sailor.Id);

            player.ShipId = ship.Id;

            var state = new Snapshot { Player = player, Ship = ship };
            state.Crew.Add(sailor);
            var approval = p.ConfirmedLegacy == null ? null : new UpgradeAttempt { Approved = p.ConfirmedLegacy };
            state.Revision = Persist(state, p.ConfirmedRevision, creating: true, upgrade: approval);
            state.Publish();
        }

        /// <summary>原子替换当前档，拒绝把过期的内存写回新存档。</summary>
        public static void Save() => SaveCurrent(GameState.CurrentShip?.HullHost?.CurrentFrame() ?? GameState.Voyage);

        /// <summary>共同提交船体、时钟、角色姿态与船员。事务失败时不发布候选位置。</summary>
        public static void SaveVoyage(VoyageSnapshot voyage)
            => SaveCurrent(voyage ?? throw new ArgumentNullException(nameof(voyage)));

        private static void SaveCurrent(VoyageSnapshot voyage)
        {
            var hullHost=GameState.CurrentShip?.HullHost;
            if (hullHost!=null && !MarketStore.SameVoyage(voyage,hullHost.CurrentFrame()))
                throw new InvalidOperationException("航行快照不是当前船位");
            var state = new Snapshot
            {
                Player = GameState.CurrentPlayer, Ship = GameState.CurrentShip,
                Crew = new List<CrewMember>(GameState.CrewAgents), Voyage = voyage
            };
            GameState.Revision = Persist(state, GameState.Revision, creating: false);
            GameState.Voyage = voyage;
            if (voyage != null) state.Player.Location = voyage.ToLocation();
        }

        /// <summary>只在完整解析当前快照后切换游戏状态。</summary>
        public static bool Load() => LoadCore(null);

        /// <summary>只加载当前格式且未经替换的菜单预览，不能跨过旧档确认。</summary>
        public static bool LoadCurrent(SavePreview approved) =>
            approved != null && approved.Version == SchemaVersion && approved.Status == SaveStatus.Ready && LoadCore(approved);

        private static bool LoadCore(SavePreview approved)
        {
            if (PathStatus() != SaveStatus.Ready) return false;
            try
            {
                using var db = new SqliteDb(ResolveDbPath(), readOnly: true);
                db.Execute("BEGIN");
                var state = ReadSnapshot(db);
                if (state == null || state.Voyage?.ConflictingIslandId != null ||
                    approved != null && !Describe(db, state).SameSource(approved)) return false;
                state.Publish();
                return true;
            }
            catch (Exception ex) when (IsReadError(ex)) { return false; }
        }

        private sealed class Snapshot
        {
            internal PlayerState Player;
            internal ShipState Ship;
            internal VoyageSnapshot Voyage;
            internal List<CrewMember> Crew = new List<CrewMember>();
            internal string Revision;
            internal MarketBook Book;
            internal PassageTrail Trail;
            internal PayrollCommit Payroll;
            internal string[] ApprovedRoster;
            internal bool PassageBackup;
            internal string Opening;
            internal TradePost Approved;
            internal YardReceipt Exchange;
            internal RefitReceipt Refit;
            internal SeaReceipt SeaOrder;
            internal SeaRecord SeaPlan;
            internal SeaDraft Combat;
            internal Locker AfterLocker;
            internal PatrolJournal Inspection,PatrolPlan;
            internal CrewMember Muster;
            internal VoyageSnapshot Delivered;
            internal Snapshot VerifiedExchange;
            internal HullChange Casualty;
            internal HullCondition DamagePlan;
            internal VesselLoading LoadPlan;
            internal WatchSnapshot WatchPlan;
            internal EventSnapshot NextEvents;
            internal bool RelieveLookout;
            internal SupplyState SupplyPlan;
            internal Dictionary<string, int> SupplyStores;
            internal Action<SupplyState> ChangeSupply;

            internal void Validate()
            {
                if (Player == null || Ship == null || string.IsNullOrEmpty(Player.Id) ||
                    string.IsNullOrEmpty(Ship.Id) || Player.ShipId != Ship.Id ||
                    Ship.CrewIds.Count != Crew.Count || Crew.Count > Ship.CrewCapacity)
                    throw new InvalidOperationException("玩家与船只关联异常");
                var ids = new HashSet<string>(Ship.CrewIds);
                foreach (var agent in Crew)
                    if (agent == null || string.IsNullOrEmpty(agent.Id) || !ids.Remove(agent.Id))
                        throw new InvalidOperationException("船员关联异常");
            }

            internal void Publish()
            {
                GameState.Reset();
                GameState.CurrentPlayer = Player;
                GameState.CurrentShip = Ship;
                GameState.Voyage = Voyage;
                GameState.PublishCrew(Crew);
                GameState.Revision = Revision;
            }
        }

        private static int VersionOf(SqliteDb db) => Convert.ToInt32(db.Query("PRAGMA user_version")[0]["user_version"]);

        private static Snapshot ReadSnapshot(SqliteDb db)
        {
            int version = VersionOf(db);
            if (version == 0 && db.Query("SELECT 1 FROM sqlite_schema LIMIT 1").Count == 0) return null;
            if (version < 1 || version > SchemaVersion ||
                (string)db.Query("PRAGMA quick_check")[0]["quick_check"] != "ok" ||
                db.Query("PRAGMA foreign_key_check").Count != 0)
                throw new InvalidDataException("不支持的存档格式或完整性检查失败");

            // 不能仅凭 user_version 区分本项目存档和其他 SQLite 文件。空表也须核对结构。
            ValidateTables(db, version);
            var players = db.Query("SELECT * FROM players LIMIT 2");
            var ships = db.Query("SELECT * FROM ships LIMIT 2");
            var crew = db.Query("SELECT * FROM crew_agents");
            if (players.Count == 0 && ships.Count == 0 && crew.Count == 0) return null;
            if (players.Count != 1 || ships.Count != 1) throw new InvalidDataException("快照不完整");
            var state = new Snapshot { Player = ReadPlayer(players[0]) };
            state.Ship = ReadShip(ships[0], db, out state.Voyage, out var passages, out var watch, out var events, out var damage,out var encounter,out var patrol);
            if (state.Voyage != null)
            {
                var saved = state.Player.Location;
                var expected = state.Voyage.ToLocation();
                if (saved.Type != expected.Type || saved.PortId != expected.PortId ||
                    saved.X != expected.X || saved.Y != expected.Y)
                    throw new InvalidDataException("玩家位置与航行快照不符");
            }
            else if (state.Player.Location.Type == "port" && state.Player.Location.PortId != PlayerState.StartingPortId)
                throw new InvalidDataException("其他岛屿须有航行快照，不能套用初始港出生点");
            foreach (var row in crew)
            {
                var agent = CrewAgentCodec.FromRow(row, allowLegacyMemory: version == 1);
                state.Crew.Add(agent);
            }
            state.Validate();
            if (version==SchemaVersion && state.Voyage != null &&
                state.Ship.ShipTypeId != state.Voyage.Boat.ShipTypeId)
                throw new InvalidDataException("船籍与航行船型不符");
            state.Revision = state.Player.Id;
            if (version >= 2)
            {
                var rows = db.Query("SELECT revision FROM save_revision WHERE player_id=?", state.Player.Id);
                if (rows.Count != 1 || string.IsNullOrEmpty(rows[0]["revision"] as string))
                    throw new InvalidDataException("缺失快照版本");
                state.Revision = (string)rows[0]["revision"];
            }
            if (state.Ship.Provisions != null && version != SchemaVersion ||
                state.Ship.Provisions == null && state.Revision.StartsWith(SupplyStore.RevisionPrefix, StringComparison.Ordinal))
                throw new InvalidDataException("补给版本标记与记录不符");
            SkiffStore.Validate(state.Voyage, state.Player, state.Ship, state.Revision, version);
            EventStore.Read(events, state.Player.Id, state.Ship, state.Voyage, state.Revision, version);
            if (watch != null)
            {
                if (version != SchemaVersion || state.Revision.IndexOf(WatchStore.Marker, StringComparison.Ordinal) < 0)
                    throw new InvalidDataException("值更版本标记缺失");
                state.Ship.WatchState = WatchStore.Decode(watch, state.Ship, state.Voyage, state.Crew);
            }
            else if (state.Revision.IndexOf(WatchStore.Marker, StringComparison.Ordinal) >= 0)
                throw new InvalidDataException("值更记录缺失");
            if (passages != null)
            {
                if (version != SchemaVersion || !state.Revision.EndsWith(PassageTrail.Marker, StringComparison.Ordinal))
                    throw new InvalidDataException("航次版本标记不一致");
                state.Trail = PassageTrail.Decode(passages, state.Player.Id, state.Ship.Id, state.Voyage);
            }
            else if (state.Revision.EndsWith(PassageTrail.Marker, StringComparison.Ordinal))
                throw new InvalidDataException("航次记录丢失");
            state.Book = version == 3 ? MarketStore.Read(db, state.Player, state.Ship, state.Voyage, state.Trail, out state.Opening)
                                      : MarketBook.Empty();
            state.Player.Office=state.Book.Office;
            if ((state.Book.Office.Entries>0)!=state.Revision.Contains(ForeignOffice.Mark) ||
                !state.Book.Office.Matches(state.Player.Reputation))
                throw new InvalidDataException("声望、港令与交易回执不一致");
            state.Ship.Installed=state.Book.Fitted;
            DamageStore.Read(damage,state.Revision,state.Ship,state.Book,state.Voyage);
            EncounterStore.Read(encounter,state.Revision,state.Player,state.Ship,state.Book,state.Trail,state.Voyage,state.Crew);
            PatrolStore.Read(patrol,state.Revision,state.Player,state.Ship,state.Trail,state.Book,state.Voyage);
            if (state.Trail != null)
            {
                var orders = PassageTrail.Ordered(db, state.Book);
                state.Trail.ValidateOrders(orders);
                if (state.Ship.Patrol!=null)
                {
                    var cases=state.Ship.Patrol.Cases;
                    for(int i=0;i<orders.Length;i++)
                    {
                        var r=orders[i];
                        if (r.Quote.Search==SearchPenalty.None) continue;
                        var proof=cases.Find(c=>c.Receipt==r.OrderId);
                        if (proof==null || !state.Trail.SearchWindow(proof.Leg,r.Tick,i))
                            throw new InvalidDataException("海上扣货不在原航次内");
                    }
                }
                if (state.Trail.HasPayrollData)
                {
                    PayrollCodec.ValidateMemories(state.Trail, state.Crew);
                    if (state.Trail.Departed)
                    {
                        var roster = state.Ship.CrewIds.ToArray();
                        Array.Sort(roster, StringComparer.Ordinal);
                        if (!PassageTrail.SameMembers(state.Trail.LockedCrew, roster) ||
                            state.Trail.ReturnTick.HasValue && state.Voyage.BerthId != state.Trail.Home)
                            throw new InvalidDataException("未结航次的出港名册或已返泊位不符");
                    }
                }
                if (state.Trail.Payments.Count > 0 || state.Book.Yard != null || state.Book.HullPostingCount!=0 || state.Book.Refits.Count!=0 || state.Book.SeaOrders.Count!=0 || state.Ship.Patrol!=null)
                    PassageTrail.Project(state.Trail, state.Opening, orders, state.Player.Id, state.Revision,
                        state.Ship, state.Player.Money, state.Ship.CrewIds.ToArray(), state.Voyage, state.Book.Yard, state.Book.HullPostings, state.Book.Refits,state.Book.SeaOrders);
            }
            return state;
        }

        private static void ValidateTables(SqliteDb db, int version)
        {
            var tables = db.Query(@"SELECT name FROM sqlite_schema
                WHERE type IN ('table','view') AND name NOT GLOB 'sqlite_*'");
            if (tables.Count != (version == 1 ? 5 : version == 2 ? 6 : 9)) throw new InvalidDataException("未知存档表结构");
            Check("players", "id,name,money,skills_json,traits_json,reputation_json,inventory_json,ship_id,location_json,play_seconds");
            Check("ships", "id,ship_type_id,name,hull,cargo_json,cannons,loaded_count,supplies_json,crew_json,upgrades_json,state_json,ship_log_json");
            Check("crew_agents", "id,name,role,culture,traits_json,stats_json,persona_json,memory_json,relations_json");
            Check("trait_defs", "id,name,category,desc,stat_mods_json,persona_note,event_mods_json");
            Check("ship_type_defs", "id,name,speed,turn,cargo_max,crew_max,cannon_max,hull_max,draft,price");
            if (version >= 2) Check("save_revision", "player_id,revision");
            if (version == 3)
            {
                Check("market_state", "player_id,revision,market_day,receipt_count,town_json,village_json,rules_version,opening_json");
                Check("asset_postings", "player_id,sequence,kind,source_id,tick");
                Check("trade_receipts", "player_id,order_id,revision,port_id,ship_id,side,item_id,units,gross,tax,delta,issued,tick");
            }

            void Check(string table, string expected)
            {
                var names = new HashSet<string>(expected.Split(','));
                var columns = db.Query(@"SELECT name FROM pragma_table_info(?)
                    WHERE EXISTS (SELECT 1 FROM sqlite_schema WHERE name=? AND type='table')", table, table);
                foreach (var column in columns)
                    if (!names.Remove((string)column["name"])) throw new InvalidDataException("未知存档列");
                if (names.Count != 0) throw new InvalidDataException("存档表或列缺失");
            }
        }

        // 历史人船分离只允许读取预览，不能在新的提交中制造无法继续的世界。
        // 乘合法小艇登陆另有母船与系泊凭证校验，不要求母船占据主泊位。
        private static void RequireShoreAccess(VoyageSnapshot frame)
        {
            if (frame?.Mode == "shore" && frame.BerthId == null && frame.Skiff == null)
                throw new InvalidOperationException("岸上快照缺少可返回的船只泊位");
        }

        private static string Persist(Snapshot state, string expected, bool creating,
            Action<SqliteDb, Snapshot> prepare = null, UpgradeAttempt upgrade = null)
        {
            state.Validate();
            RequireShoreAccess(state.Voyage);
            if (state.Voyage?.ConflictingIslandId != null)
                throw new InvalidOperationException("船位与新增岛岸冲突，无法提交");
            using var db = OpenWritable();
            string revision = NewId("snapshot");
            ForeignOffice verifiedOffice=null;
            Dictionary<string,int> scores=null;
            db.WriteTransaction(() =>
            {
                var old = ReadSnapshot(db);
                if (old?.Revision != expected || (!creating && old?.Player.Id != state.Player.Id))
                {
                    if (prepare != null) throw new TradeChangedException();
                    throw new InvalidOperationException("存档已变化，请重新确认");
                }
                if (!creating) MarketStore.RequireSameAssets(old.Player, old.Ship, state.Player, state.Ship);
                if (creating && old != null && VersionOf(db) < SchemaVersion && upgrade == null)
                    throw new InvalidOperationException("覆盖旧档前必须确认完整预览");
                if (creating && old?.Voyage?.Mode == "shore" && old.Voyage.BerthId == null && old.Voyage.Skiff == null)
                    throw new InvalidOperationException("船长与泊船分离，原存档仅供预览");
                if (!creating && old.Trail?.Departed == true)
                {
                    var roster = state.Ship.CrewIds.ToArray();
                    Array.Sort(roster, StringComparer.Ordinal);
                    // 对历史子版本 v1，过渡前只允许写回磁盘上已有的实际名单，不接受本次临时增删。
                    var savedRoster = old.Ship.CrewIds.ToArray();
                    Array.Sort(savedRoster, StringComparer.Ordinal);
                    if (!PassageTrail.SameMembers(old.Trail.HasPayrollData ? old.Trail.LockedCrew : savedRoster, roster))
                        throw new InvalidOperationException("航次结算前不能替换离港名册");
                }
                if (!creating) ProtectSupply(db, old, state, prepare != null);
                ProtectLegacy(db, old, upgrade);
                MigrateAndSeed(db, old);
                if (creating) db.Execute("DELETE FROM market_state");
                if (!creating) state.Trail = old.Trail;
                prepare?.Invoke(db, old);
                if (!creating && old.Ship.Climate != state.Ship.Climate)
                    throw new InvalidOperationException("存档的气象版本已改变");
                state.Trail?.InvalidateReturn(state.Voyage);
                if (state.Payroll != null && (state.Approved != null || state.LoadPlan != null))
                    throw new InvalidOperationException("同笔事务不能混入贸易和发薪");
                if (state.Refit!=null && (creating || state.Approved!=null || state.Payroll!=null ||
                    state.Exchange!=null || state.ApprovedRoster!=null || state.LoadPlan!=null ||
                    state.Casualty!=null || state.NextEvents!=null || state.ChangeSupply!=null ||
                    state.Voyage?.Skiff!=null || state.Refit.Tick!=state.Voyage?.Tick))
                    throw new InvalidDataException("改装不能与其他资产处置同时进行");
                if (!creating) revision = PrepareSkiff(db, old, state) + revision;
                if (!creating) PrepareSupply(state, old);
                var watch = creating ? null : PrepareWatch(state, old);
                var events = creating ? null : PrepareEvents(state, old);
                // 在原船和同一时钟上冻结值更、事件、补给。交付位置仅用于本次候选写入。
                if (state.Exchange != null)
                {
                    if (creating || state.Delivered == null || state.Delivered.Tick != state.Voyage.Tick ||
                        state.Delivered.Seed != state.Voyage.Seed || state.Exchange.Tick != state.Voyage.Tick ||
                        state.Delivered.Boat.ShipTypeId != state.Exchange.ToType ||
                        state.Payroll != null || state.Approved != null || state.LoadPlan != null ||
                        state.NextEvents != null || state.ChangeSupply != null)
                        throw new InvalidDataException("交船与其他提交冲突");
                    state.Voyage = state.Delivered;
                }
                // 操作宿主可能在事务中才生成现场快照，交船也会替换候选船位。
                if (prepare != null) RequireShoreAccess(state.Voyage);
                if (!creating)
                {
                    PrepareDamage(state,old);
                    PrepareEncounter(state,old);
                    PreparePatrol(state,old);
                    if (state.PatrolPlan!=null) revision+=PatrolStore.Marker;
                    if (state.SeaPlan!=null) revision+=EncounterStore.Marker;
                }
                if (state.DamagePlan!=null) revision += DamageStore.Marker;
                if (events != null) revision = EventStore.Marker + revision;
                if (watch != null) revision = WatchStore.Marker + revision;
                if (state.SupplyPlan != null) revision = SupplyStore.RevisionPrefix + revision;
                var office=creating?new ForeignOffice():old.Book.Office;
                scores=office.Project(state.Player.Reputation);
                if (office.Entries>0) revision+=ForeignOffice.Mark;
                if (state.Trail != null) revision += PassageTrail.Marker;
                if (!creating) MarketStore.RequireSameAssets(old.Player, old.Ship, state.Player, state.Ship);
                string opening = creating ? MarketStore.MakeOpening(state.Player, state.Ship, revision) : old.Opening;
                db.Execute("DELETE FROM players; DELETE FROM ships; DELETE FROM crew_agents");
                WritePlayer(db, state.Player, state.Voyage?.ToLocation() ?? state.Player.Location, state.Approved, state.Payroll?.Receipt, state.Exchange, state.Refit,state.SeaOrder,scores);
                WriteShip(db, state.Player.Id, state.Ship, state.Voyage, state.LoadPlan, state.SupplyPlan, state.SupplyStores, state.Trail, watch, events, state.Exchange, state.DamagePlan, state.Refit,state.SeaOrder,state.SeaPlan,state.PatrolPlan);
                if (creating) MarketStore.Initialize(db, state.Player.Id, opening);
                foreach (var agent in state.Crew)
                    WriteCrew(db, state.Payroll?.After(agent) ?? agent.Capture());
                db.Execute("INSERT INTO save_revision(player_id,revision) VALUES(?,?)", state.Player.Id, revision);
                var check = ReadSnapshot(db);
                var expectedBook = creating ? MarketBook.Empty() : old.Book;
                if (check == null || check.Revision != revision || check.Opening != opening ||
                    !expectedBook.SameJournal(check.Book) ||
                    !ForeignOffice.SameScores(scores,check.Player.Reputation) ||
                    check.Ship.Climate != state.Ship.Climate ||
                    !WatchMatches(check, watch) ||
                    !DamageMatches(check,state) || !SameEncounter(state,check) || !SamePatrol(state,check) ||
                    (state.Combat!=null || state.Muster!=null || state.SeaOrder!=null || state.Inspection!=null) &&
                        !EventStore.SameActors(state.Crew,check.Crew) ||
                    check.Ship.EventHistory?.Check != events?.Check ||
                    (state.NextEvents != null || state.Casualty?.Kind=="tow") && !EventStore.SameActors(state.Crew, check.Crew) ||
                    !SupplyStore.Same(check.Ship.Provisions, state.SupplyPlan) ||
                    !PassageTrail.Same(check.Trail, state.Trail) ||
                    state.ApprovedRoster != null && !new HashSet<string>(state.ApprovedRoster, StringComparer.Ordinal).SetEquals(check.Ship.CrewIds) ||
                    !SupplyState.SameStores(check.Ship.Supplies, state.SupplyStores ?? state.Ship.Supplies) ||
                    state.Payroll != null && !state.Payroll.Matches(check.Crew) ||
                    !MarketStore.MatchesApproved(check.Player, check.Ship, state.Player, state.Ship, state.Approved,
                        state.LoadPlan, state.Payroll?.Receipt, state.Exchange, state.Refit,state.SeaOrder) ||
                    !MarketStore.SameVoyage(check.Voyage, state.Voyage))
                    throw new InvalidDataException("提交前状态与批准结果不符");
                verifiedOffice=check.Book.Office;
                state.AfterLocker=check.Ship.Magazine;
                if (state.Casualty?.Kind=="tow" || state.SeaOrder?.AtPort==true) state.VerifiedExchange=check;
                if (state.Refit!=null)
                {
                    CheckRefit(state,check);
                    state.VerifiedExchange=check;
                }
                if (state.Exchange != null)
                {
                    CheckDelivery(state, check);
                    state.VerifiedExchange = check;
                }
            });
            // 交船、改装和拖救后所有场景宿主都需重新绑定。COMMIT 成功前绝不发布候选快照。
            if (state.VerifiedExchange != null)
            {
                state.VerifiedExchange.Publish();
                return revision;
            }
            state.Player.Office=verifiedOffice;
            state.Player.Reputation=scores;
            if ((state.Casualty!=null || state.Combat!=null) && state.LoadPlan!=null)
                state.LoadPlan.Publish(ref state.Ship.Hull,ref state.Ship.Cargo);
            if (state.DamagePlan!=null)
            {
                state.Ship.Damage=state.DamagePlan;
                state.Ship.State["tilt"]=DamageStore.ListDegrees(state.DamagePlan,state.Voyage.Boat.ShipTypeId,
                    (int)state.Voyage.Boat.CargoMass);
                state.Ship.State["flooding"]=state.DamagePlan.Flood;
                state.Ship.HullHost?.Published(state.DamagePlan);
            }
            PublishSea(state);
            PublishPatrol(state);
            state.Ship.Tender?.Published();
            if (state.NextEvents != null) state.Ship.EventHistory = state.NextEvents;
            if (state.Payroll != null) state.Payroll.Publish(state.Player);
            if (state.WatchPlan != null)
            {
                state.Ship.WatchState = state.WatchPlan;
                state.Ship.WatchHost?.Published(state.WatchPlan);
            }
            // 与航行、市场及角色共用同一事务。提交成功之前不改变现场的仓储与时钟游标。
            if (state.SupplyPlan != null)
            {
                state.Ship.Provisions = state.SupplyPlan;
                state.Ship.Supplies = state.SupplyStores;
            }
            return revision;
        }

        private static SqliteDb OpenWritable()
        {
            if (File.Exists(LegacyPath)) throw new InvalidOperationException("请先核对历史存档目录");
            return new SqliteDb(ResolveDbPath());
        }

        // ============================================================
        // 建表与种子
        // ============================================================

        private static readonly string SchemaSql =
@"CREATE TABLE IF NOT EXISTS players(
  id TEXT PRIMARY KEY,
  name TEXT NOT NULL,
  money INTEGER NOT NULL DEFAULT 0,
  skills_json TEXT NOT NULL,
  traits_json TEXT NOT NULL,
  reputation_json TEXT NOT NULL,
  inventory_json TEXT NOT NULL,
  ship_id TEXT,
  location_json TEXT NOT NULL,
  play_seconds INTEGER NOT NULL DEFAULT 0
);
CREATE TABLE IF NOT EXISTS ships(
  id TEXT PRIMARY KEY,
  ship_type_id TEXT NOT NULL,
  name TEXT NOT NULL,
  hull INTEGER NOT NULL DEFAULT 0,
  cargo_json TEXT NOT NULL,
  cannons INTEGER NOT NULL DEFAULT 0,
  loaded_count INTEGER NOT NULL DEFAULT 0,
  supplies_json TEXT NOT NULL,
  crew_json TEXT NOT NULL,
  upgrades_json TEXT NOT NULL,
  state_json TEXT NOT NULL,
  ship_log_json TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS crew_agents(
  id TEXT PRIMARY KEY,
  name TEXT NOT NULL,
  role TEXT NOT NULL,
  culture TEXT NOT NULL,
  traits_json TEXT NOT NULL,
  stats_json TEXT NOT NULL,
  persona_json TEXT NOT NULL,
  memory_json TEXT NOT NULL,
  relations_json TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS trait_defs(
  id TEXT PRIMARY KEY,
  name TEXT NOT NULL,
  category TEXT NOT NULL,
  desc TEXT NOT NULL,
  stat_mods_json TEXT NOT NULL,
  persona_note TEXT NOT NULL,
  event_mods_json TEXT NOT NULL
);
CREATE TABLE IF NOT EXISTS ship_type_defs(
  id TEXT PRIMARY KEY,
  name TEXT NOT NULL,
  speed REAL NOT NULL,
  turn REAL NOT NULL,
  cargo_max INTEGER NOT NULL,
  crew_max INTEGER NOT NULL,
  cannon_max INTEGER NOT NULL,
  hull_max INTEGER NOT NULL,
  draft REAL NOT NULL,
  price INTEGER NOT NULL
);
PRAGMA user_version = 1;
";

        internal static void EnsureSchemaAndSeed()
        {
            using var db = OpenWritable();
            db.WriteTransaction(() =>
            {
                var state = ReadSnapshot(db);
                ProtectLegacy(db, state);
                MigrateAndSeed(db, state);
                var check = ReadSnapshot(db);
                if (state != null && (check == null || check.Opening != state.Opening ||
                    !MarketStore.MatchesApproved(check.Player, check.Ship, state.Player, state.Ship, null, null) ||
                    !MarketStore.SameVoyage(check.Voyage, state.Voyage) || !state.Book.SameJournal(check.Book)))
                    throw new InvalidDataException("升级改变了原始资产");
            });
        }

        private static void MigrateAndSeed(SqliteDb db, Snapshot existing)
        {
            if (VersionOf(db) == 0) db.Execute(SchemaSql);
            if (VersionOf(db) == 1)
            {
                // EnsureSchemaAndSeed 也能单独触发升级，不能等下一次 Save 才补齐版本化记忆。
                foreach (var row in db.Query("SELECT * FROM crew_agents"))
                {
                    var crew = CrewAgentCodec.FromRow(row, allowLegacyMemory: true);
                    if (!SaveJson.ParseDict((string)row["memory_json"]).ContainsKey("version"))
                        db.Execute("UPDATE crew_agents SET memory_json=? WHERE id=?",
                            CrewAgentCodec.EncodeMemory(crew.Memory.ExportSnapshot()), crew.Id);
                }
                db.Execute(@"CREATE TABLE save_revision(
                    player_id TEXT PRIMARY KEY REFERENCES players(id) ON DELETE CASCADE,
                    revision TEXT NOT NULL);
                    INSERT INTO save_revision SELECT id,id FROM players;
                    PRAGMA user_version = 2;");
            }
            if (VersionOf(db) == 2)
            {
                MarketStore.Migrate(db);
                if (existing != null)
                {
                    existing.Opening = MarketStore.MakeOpening(existing.Player, existing.Ship, existing.Revision);
                    MarketStore.Initialize(db, existing.Player.Id, existing.Opening);
                }
            }
            if (VersionOf(db) != SchemaVersion) throw new InvalidDataException("无法迁移存档");

            foreach (var t in TraitSeed.All)
            {
                db.Execute(
                    "INSERT OR IGNORE INTO trait_defs(id,name,category,desc,stat_mods_json,persona_note,event_mods_json) VALUES(?,?,?,?,?,?,?)",
                    t.Id, t.Name, t.Category.ToString(), t.Desc,
                    SaveJson.Stringify(t.StatMods), t.PersonaNote,
                    SaveJson.Stringify(t.EventMods));
            }

            foreach (var s in ShipTypeSeed.All)
            {
                db.Execute(
                    "INSERT OR IGNORE INTO ship_type_defs(id,name,speed,turn,cargo_max,crew_max,cannon_max,hull_max,draft,price) VALUES(?,?,?,?,?,?,?,?,?,?)",
                    s.Id, s.Name, (double)s.Speed, (double)s.Turn, s.CargoMax, s.CrewMax,
                    s.CannonMax, s.HullMax, (double)s.Draft, s.Price);
            }
        }

        // ============================================================
        // Player 行读写
        // ============================================================

        private static void WritePlayer(SqliteDb db, PlayerState p, LocationRef location, TradePost approved, PayrollReceipt payroll, YardReceipt yard, RefitReceipt refit,SeaReceipt sea,Dictionary<string,int> scores)
        {
            db.Execute(
                "INSERT INTO players(id,name,money,skills_json,traits_json,reputation_json,inventory_json,ship_id,location_json,play_seconds) VALUES(?,?,?,?,?,?,?,?,?,?)",
                p.Id, p.Name, approved?.MoneyAfter ?? payroll?.MoneyAfter ?? yard?.MoneyAfter ?? refit?.MoneyAfter ?? sea?.MoneyAfter ?? p.Money,
                SaveJson.Stringify(EnumDictToStrings(p.Skills)),
                SaveJson.Stringify(p.Traits),
                SaveJson.Stringify(scores),
                SaveJson.Stringify(p.Inventory),
                p.ShipId,
                SaveJson.Stringify(LocationToObj(location)),
                p.PlaySeconds);
        }

        private static PlayerState ReadPlayer(Dictionary<string, object> row)
        {
            var p = new PlayerState
            {
                Id = SaveJson.RequiredString(row, "id"),
                Name = SaveJson.RequiredString(row, "name"),
                Money = SaveJson.GetInt(row, "money"),
                ShipId = SaveJson.RequiredString(row, "ship_id"),
                PlaySeconds = SaveJson.GetInt(row, "play_seconds"),
            };

            p.Skills = CrewAgentCodec.ReadSkills(SaveJson.ParseDict(SaveJson.RequiredString(row, "skills_json")));
            p.Traits = CrewAgentCodec.ReadTraitIds(row);
            FillIntDict(p.Reputation, SaveJson.RequiredString(row, "reputation_json"));
            FillIntDict(p.Inventory, SaveJson.RequiredString(row, "inventory_json"));
            var loc = SaveJson.ParseDict(SaveJson.RequiredString(row, "location_json"));
            SaveJson.RequireFields(loc, "type", "portId", "x", "y");
            p.Location.Type = SaveJson.RequiredString(loc, "type");
            p.Location.PortId = SaveJson.RequiredString(loc, "portId");
            p.Location.X = SaveJson.GetFloat(loc, "x");
            p.Location.Y = SaveJson.GetFloat(loc, "y");
            if (!(p.Location.Type is "port" or "open_sea")
                || (p.Location.Type == "port" && string.IsNullOrEmpty(p.Location.PortId)))
                throw new InvalidDataException("玩家位置无效");

            return p;
        }

        // ============================================================
        // Ship 行读写
        // ============================================================

        private static void WriteShip(SqliteDb db,string owner, ShipState s, VoyageSnapshot voyage, VesselLoading loadPlan,
            SupplyState supply, Dictionary<string, int> stores, PassageTrail trail, Dictionary<string, object> watch,
            EventSnapshot events, YardReceipt yard, HullCondition damage, RefitReceipt refit,SeaReceipt sea,SeaRecord encounter,PatrolJournal patrol)
        {
            // 旧字段保留为数值字典，嵌套快照单独编解码，防止经 float 丢失精度。
            var state = new Dictionary<string, object>();
            foreach (var entry in s.State)
            {
                if (entry.Key == "voyage" || entry.Key == "weather_model" || entry.Key == SupplyStore.Key || entry.Key == PassageTrail.Key || entry.Key == WatchStore.Key || entry.Key == EventStore.Key || entry.Key == DamageStore.Key || entry.Key==EncounterStore.Key || entry.Key==PatrolStore.Key)
                    throw new InvalidDataException("航行与补给使用保留字段");
                state.Add(entry.Key, entry.Value);
            }
            if (voyage != null) state.Add("voyage", voyage.ToFields());
            if (s.Climate == WeatherModel.Coastal) state.Add("weather_model", (int)s.Climate);
            else if (s.Climate != WeatherModel.Legacy) throw new InvalidDataException("未知气象版本");
            if (supply != null) state.Add(SupplyStore.Key, SupplyStore.Encode(supply, s.Id, voyage.Seed));
            if (trail != null) state.Add(PassageTrail.Key, trail.Encode());
            if (watch != null) state.Add(WatchStore.Key, watch);
            if (events != null) state.Add(EventStore.Key, EventStore.Encode(events));
            if (patrol!=null) state.Add(PatrolStore.Key,PatrolStore.Encode(patrol,owner,s.Id,voyage));
            if (encounter!=null) state.Add(EncounterStore.Key,EncounterStore.Encode(encounter,owner,s.Id,voyage));
            if (damage!=null)
            {
                state["tilt"]=DamageStore.ListDegrees(damage,voyage.Boat.ShipTypeId,(int)voyage.Boat.CargoMass);
                state["flooding"]=damage.Flood;
                int durability=yard!=null ? ShipTypeSeed.Find(yard.ToType).HullMax : loadPlan?.Hull ?? s.Hull;
                state.Add(DamageStore.Key,DamageStore.Encode(damage,s.Id,durability,voyage));
            }

            var logList = new List<object>();
            foreach (var e in s.ShipLog)
                logList.Add(new Dictionary<string, object> { ["time"] = e.Time, ["kind"] = e.Kind, ["text"] = e.Text });

            db.Execute(
                "INSERT INTO ships(id,ship_type_id,name,hull,cargo_json,cannons,loaded_count,supplies_json,crew_json,upgrades_json,state_json,ship_log_json) VALUES(?,?,?,?,?,?,?,?,?,?,?,?)",
                s.Id, yard?.ToType ?? s.ShipTypeId, DeliveredName(s, yard),
                yard != null ? ShipTypeSeed.Find(yard.ToType).HullMax : loadPlan?.Hull ?? s.Hull,
                SaveJson.Stringify(loadPlan?.Cargo ?? s.Cargo),
                sea?.GunsAfter??s.Cannons, encounter?.Active==true ? encounter.Battle.PlayerLoaded :
                    encounter!=null || sea?.AtPort==true ? 0 : s.LoadedCount,
                SaveJson.Stringify(stores ?? s.Supplies),
                SaveJson.Stringify(s.CrewIds),
                SaveJson.Stringify(AfterWork(s,yard,refit)),
                SaveJson.Stringify(state),
                SaveJson.Stringify(logList));
        }

        private static ShipState ReadShip(Dictionary<string, object> row, SqliteDb db, out VoyageSnapshot voyage, out object passages, out object watch, out object events, out object damage,out object encounter,out object patrol)
        {
            var s = new ShipState
            {
                Id = SaveJson.RequiredString(row, "id"),
                ShipTypeId = SaveJson.RequiredString(row, "ship_type_id"),
                Name = SaveJson.RequiredString(row, "name"),
                Hull = SaveJson.GetInt(row, "hull"),
                Cannons = SaveJson.GetInt(row, "cannons"),
                LoadedCount = SaveJson.GetInt(row, "loaded_count"),
            };

            // hullMax 不落库：回查 ship_type_defs（数据单一事实源）
            var typeRows = db.Query("SELECT hull_max,crew_max FROM ship_type_defs WHERE id = ?", s.ShipTypeId);
            if (typeRows.Count != 1) throw new InvalidDataException("船型不存在");
            s.HullMax = SaveJson.GetInt(typeRows[0], "hull_max");
            s.CrewCapacity = SaveJson.GetInt(typeRows[0], "crew_max");

            FillIntDict(s.Cargo, SaveJson.RequiredString(row, "cargo_json"));
            FillIntDict(s.Supplies, SaveJson.RequiredString(row, "supplies_json"));
            FillIntDict(s.Upgrades, SaveJson.RequiredString(row, "upgrades_json"));
            var state = SaveJson.ParseDict(SaveJson.RequiredString(row, "state_json"));
            voyage = state.TryGetValue("voyage", out var raw) ? VoyageSnapshot.FromFields(raw) : null;
            if (state.TryGetValue(PatrolStore.Key,out patrol) && patrol==null)
                throw new InvalidDataException("巡查字段为空");
            if (state.TryGetValue(EncounterStore.Key,out encounter) && encounter==null)
                throw new InvalidDataException("海上遭遇记录为空");
            if (state.TryGetValue(DamageStore.Key,out damage) && damage==null)
                throw new InvalidDataException("船损记录为空");
            if (state.TryGetValue(EventStore.Key, out events) && events == null)
                throw new InvalidDataException("事件记录不能为空");
            if (state.TryGetValue(WatchStore.Key, out watch) && watch == null)
                throw new InvalidDataException("值更字段不能为空");
            if (state.TryGetValue(PassageTrail.Key, out passages) && passages == null)
                throw new InvalidDataException("航次记录不能为空");
            if (state.TryGetValue("weather_model", out var code))
            {
                if (!(code is long value) || value != (long)WeatherModel.Coastal)
                    throw new InvalidDataException("不支持该气象版本");
                s.Climate = WeatherModel.Coastal;
            }
            foreach (var key in state.Keys)
                if (key != "voyage" && key != "weather_model" && key != SupplyStore.Key && key != PassageTrail.Key && key != WatchStore.Key && key != EventStore.Key && key != DamageStore.Key && key!=EncounterStore.Key && key!=PatrolStore.Key) s.State[key] = SaveJson.GetFloat(state, key);
            s.CrewIds = SaveJson.RequiredStrings(SaveJson.ParseArray(SaveJson.RequiredString(row, "crew_json")));
            if (state.TryGetValue(SupplyStore.Key, out var provisions))
                s.Provisions = SupplyStore.Read(provisions, s, voyage);
            foreach (var item in SaveJson.ParseArray(SaveJson.RequiredString(row, "ship_log_json")))
            {
                if (!(item is Dictionary<string, object> e)) throw new InvalidDataException("航海日志条目格式错误");
                SaveJson.RequireFields(e, "time", "kind", "text");
                s.ShipLog.Add(new ShipLogEntry
                {
                    Time = SaveJson.RequiredString(e, "time"),
                    Kind = SaveJson.RequiredString(e, "kind"),
                    Text = SaveJson.RequiredString(e, "text"),
                });
            }
            return s;
        }

        // ============================================================
        // 船员快照行读写
        // ============================================================

        private static void WriteCrew(SqliteDb db, CrewSnapshot agent)
        {
            var row = CrewAgentCodec.ToRow(agent);
            db.Execute(
                "INSERT INTO crew_agents(id,name,role,culture,traits_json,stats_json,persona_json,memory_json,relations_json) VALUES(?,?,?,?,?,?,?,?,?)",
                row["id"], row["name"], row["role"], row["culture"],
                row["traits_json"], row["stats_json"], row["persona_json"],
                row["memory_json"], row["relations_json"]);
        }

        // ============================================================
        // 新游戏生成辅助
        // ============================================================

        /// <summary>创建初始船员"老水手"：固定含 trait_old_sailor + 随机 2-3 条（共 3-4 条）。</summary>
        private static CrewMember CreateOldSailor(System.Random rng)
        {
            string id = NewId("crew");

            var traitIds = CrewRecruitment.RollTraits(rng, veteran: true);

            return new CrewMember(new CrewSnapshot
            {
                Id = id, Name = CrewAgentCodec.OldSailorName, Role = CrewAgentCodec.RoleDeckhand,
                Culture = CrewAgentCodec.CultureEng, TraitIds = traitIds,
                Backstory = "在加勒比海域漂泊了数十年的老水手，见过飓风、海盗和沉船。",
                SpeechStyle = "低沉沙哑，说话带海风味的俚语。"
            });
        }

        private static string NewId(string prefix)
        {
            return prefix + "_" + Guid.NewGuid().ToString("N");
        }

        // ============================================================
        // 序列化辅助
        // ============================================================

        private static Dictionary<string, object> EnumDictToStrings(Dictionary<SkillType, int> source)
        {
            var result = new Dictionary<string, object>();
            foreach (var kv in source) result[kv.Key.ToString()] = kv.Value;
            return result;
        }

        private static Dictionary<string, object> LocationToObj(LocationRef loc)
        {
            return new Dictionary<string, object>
            {
                ["type"] = loc.Type,
                ["portId"] = loc.PortId ?? "",
                ["x"] = loc.X,
                ["y"] = loc.Y,
            };
        }

        private static void FillIntDict(Dictionary<string, int> target, string json)
        {
            foreach (var kv in SaveJson.ParseDict(json)) target[kv.Key] = SaveJson.ReadInt(kv.Value);
        }
    }
}
