using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;

namespace Whalebone.Systems.Crew
{
    /// <summary>船员接受或拒绝任务的原因。允许只表示人员就绪，目标系统仍需自行裁决。</summary>
    public enum CrewDecision { Allowed, UnknownAction, Unauthorized, WrongRole, TooTired, Unfit, Refused }

    /// <summary>单一船员实体。角色身份、岗位、特质引用、数值和记忆通过同一把锁生成存档副本。</summary>
    public sealed class CrewMember
    {
        private readonly object _gate = new object();
        private readonly string _backstory, _speechStyle;
        private readonly List<string> _legacyConstraints;
        private readonly Dictionary<string, int> _relations;
        private CancellationTokenSource _conversation;
        private bool _retired;

        public string Id { get; }
        public string DisplayName { get; }
        public string Role { get; private set; }
        public string Culture { get; }
        public IReadOnlyList<string> TraitIds { get; }
        public IReadOnlyDictionary<string, int> Relations { get; }
        public CrewStats Stats { get; }
        public CrewMemory Memory { get; }

        /// <summary>创建角色。角色名用于显示，岗位和文化均使用数据模型中的稳定 ID。</summary>
        public static CrewMember Create(string id, string name, string role = "deckhand", string culture = "eng",
            IEnumerable<string> traitIds = null)
            => new CrewMember(new CrewSnapshot
            {
                Id = id, Name = name, Role = role, Culture = culture,
                TraitIds = traitIds == null ? new List<string>() : new List<string>(traitIds)
            });

        internal CrewMember(CrewSnapshot data)
        {
            RoleName(data.Role);
            if (string.IsNullOrWhiteSpace(data.Id) || string.IsNullOrWhiteSpace(data.Name)
                || !(data.Culture is "eng" or "spa" or "fra" or "por" or "carib"))
                throw new ArgumentException("角色身份、岗位或文化标识无效");
            Id = data.Id;
            DisplayName = data.Name;
            Role = data.Role;
            Culture = data.Culture;
            var seen = new HashSet<string>();
            foreach (var id in data.TraitIds)
                if (!seen.Add(id) || TraitSeed.Find(id) == null) throw new ArgumentException("未知或重复特质");
            TraitIds = new List<string>(data.TraitIds).AsReadOnly();
            _relations = new Dictionary<string, int>(data.Relations);
            foreach (var entry in _relations)
                if (string.IsNullOrWhiteSpace(entry.Key) || entry.Value < -100 || entry.Value > 100)
                    throw new ArgumentException("无效的关系记录");
            Relations = new ReadOnlyDictionary<string, int>(_relations);
            _backstory = data.Backstory;
            _speechStyle = data.SpeechStyle;
            _legacyConstraints = new List<string>(data.Constraints);
            Stats = new CrewStats(data, _gate);
            Memory = new CrewMemory(Id, _gate);
            if (data.Memory != null) Memory.Restore(data.Memory);
        }

        // 多名收款人的整笔事务按稳定 ID 顺序持有同一角色锁，提交后发布完毕才释放。
        internal object PaymentGate => _gate;

        internal CrewSnapshot PaymentBaseline()
        {
            lock (_gate)
            {
                if (_retired) throw new InvalidOperationException("不能向离开的旧船员结算");
                return Capture();
            }
        }

        internal bool CheckPayment(CrewPayReaction payment, bool publish)
        {
            lock (_gate) return !_retired && payment.CheckLocked(this, publish);
        }

        internal CrewSnapshot Capture()
        {
            lock (_gate)
            {
                var copy = new CrewSnapshot
                {
                    Id = Id, Name = DisplayName, Role = Role, Culture = Culture,
                    TraitIds = new List<string>(TraitIds), Relations = new Dictionary<string, int>(_relations),
                    Backstory = _backstory, SpeechStyle = _speechStyle,
                    Constraints = new List<string>(_legacyConstraints), Memory = Memory.ExportSnapshot()
                };
                Stats.Capture(copy);
                return copy;
            }
        }

        /// <summary>当前岗位中文名。权限判断只使用稳定标识。</summary>
        public static string RoleName(string role) => role switch
        {
            "helmsman" => "舵手", "lookout" => "瞭望员", "gunner" => "炮手",
            "cook" => "厨师", "medic" => "医生", "carpenter" => "木工",
            "deckhand" => "普通水手", _ => throw new ArgumentException("未知岗位", nameof(role))
        };

        // 同一实例不能由两个值更时钟计时。该绑定不写入角色快照，读档后必须用新实例重新核对。
        private object _watchOwner;
        internal bool ClaimWatch(object owner)
        {
            lock (_gate)
            {
                if (_retired || _watchOwner != null || owner == null) return false;
                _watchOwner = owner;
                return true;
            }
        }

        internal void ReleaseWatch(object owner)
        {
            lock (_gate)
                if (ReferenceEquals(_watchOwner, owner)) _watchOwner = null;
        }

        internal bool OnWatchRoster(object owner)
        {
            lock (_gate) return !_retired && ReferenceEquals(_watchOwner, owner);
        }

        // 查询只复用接令门槛，不调用 TryVolunteer，也不改变成员既有职业。
        internal CrewDecision AssessWatch(WatchPost post)
        {
            lock (_gate)
            {
                if (_retired) return CrewDecision.Unauthorized;
                string job = post == WatchPost.Helm ? "helmsman" : "lookout";
                if (Role != "deckhand" && Role != job) return CrewDecision.WrongRole;
                return Readiness();
            }
        }

        // 只读职业与既有接令门槛。不能变更岗位，也不扩展甲板命令表。
        internal CrewDecision AssessGunnery()
        {
            lock (_gate)
            {
                if (_retired) return CrewDecision.Unauthorized;
                return Role == "gunner" ? Readiness() : CrewDecision.WrongRole;
            }
        }

        // 是否可以参与接舷。被占用的岗位另由同一时刻的值更名册排除。
        internal CrewDecision AssessBoarding()
        {
            lock (_gate) return _retired ? CrewDecision.Unauthorized : Readiness();
        }

        internal bool CanMuster()
        {
            lock (_gate) return !_retired && (Role=="gunner" ||
                Role=="deckhand" && Readiness()==CrewDecision.Allowed);
        }

        // 只允许舰上宿主为已经获准的在册候选换岗。
        internal void Muster()
        {
            lock (_gate)
            {
                if (!CanMuster()) throw new InvalidOperationException("不能改变当前战斗岗位");
                Role=Role=="gunner" ? "deckhand" : "gunner";
            }
        }

        private CrewDecision Readiness()
        {
            if (Stats.Health < 30) return CrewDecision.Unfit;
            if (Stats.Fatigue >= 80) return CrewDecision.TooTired;
            if (Stats.Loyalty < 20 || Stats.Morale < 15) return CrewDecision.Refused;
            return CrewDecision.Allowed;
        }

        /// <summary>仅裁定当前岗位与身体状态。调用方提供已核对的指挥权，不能把台词当授权。</summary>
        public CrewDecision CheckCommand(string action, bool authorized)
        {
            lock (_gate)
            {
                if (!authorized || _retired) return CrewDecision.Unauthorized;
                bool permitted;
                switch (action)
                {
                    case "steer": permitted = Role == "helmsman"; break;
                    case "trim_sail":
                    case "drop_anchor":
                    case "weigh_anchor": permitted = Role is "deckhand" or "helmsman"; break;
                    case "report": permitted = Role is "deckhand" or "helmsman" or "lookout"; break;
                    default: return CrewDecision.UnknownAction;
                }
                return permitted ? Readiness() : CrewDecision.WrongRole;
            }
        }

        /// <summary>首航值班只接受甲板、舵手与瞭望岗位。船员过劳时仍可卸下值班职责。</summary>
        public CrewDecision TryVolunteer(string role, bool authorized)
        {
            lock (_gate)
            {
                if (!authorized || _retired) return CrewDecision.Unauthorized;
                // 交舵入口不能直接撤销炮位。招募候选与值更流程仍可按原有规则调整瞭望。
                if (Role=="gunner" && role=="helmsman") return CrewDecision.WrongRole;
                if (!(role is "deckhand" or "helmsman" or "lookout")) return CrewDecision.WrongRole;
                var result = role == "deckhand" ? CrewDecision.Allowed : Readiness();
                if (result == CrewDecision.Allowed) Role = role;
                return result;
            }
        }

        /// <summary>收回舵权时允许强制交班。不得误改瞭望员等其他岗位。</summary>
        public void RelieveHelm()
        {
            lock (_gate)
                if (Role == "helmsman") Role = "deckhand";
        }

        /// <summary>为当前实例开启独占会话，替换时立即作废旧会话。</summary>
        public CancellationToken BeginConversation()
        {
            CancellationTokenSource previous;
            CancellationToken token;
            lock (_gate)
            {
                if (_retired) throw new ObjectDisposedException(nameof(CrewMember));
                previous = _conversation;
                _conversation = new CancellationTokenSource();
                token = _conversation.Token;
            }
            Cancel(previous);
            return token;
        }

        /// <summary>只接受当前会话已验证的一轮回复，返回实际结算的好感变化。</summary>
        public float CommitDialogue(CancellationToken conversation, string player, string reply, int proposal)
        {
            if (string.IsNullOrEmpty(player) || string.IsNullOrEmpty(reply)) throw new ArgumentException("对话为空");
            if (proposal < -10 || proposal > 10) throw new ArgumentOutOfRangeException(nameof(proposal));
            lock (_gate)
            {
                if (_conversation == null || _conversation.Token != conversation || conversation.IsCancellationRequested)
                    throw new OperationCanceledException();
                Memory.RecordDialogue(player, reply);
                return Stats.ApplyAffinityChange(proposal);
            }
        }

        /// <summary>关闭已有会话。释放旧句柄不得影响新会话。</summary>
        public void EndConversation(CancellationToken conversation)
        {
            CancellationTokenSource current;
            lock (_gate)
            {
                if (_conversation == null || _conversation.Token != conversation) return;
                current = _conversation;
                _conversation = null;
            }
            Cancel(current);
        }

        internal void Retire()
        {
            CancellationTokenSource current;
            lock (_gate)
            {
                _retired = true;
                current = _conversation;
                _conversation = null;
            }
            Cancel(current);
        }

        private static void Cancel(CancellationTokenSource current)
        {
            if (current == null) return;
            try { current.Cancel(); }
            finally { current.Dispose(); }
        }
    }
}
