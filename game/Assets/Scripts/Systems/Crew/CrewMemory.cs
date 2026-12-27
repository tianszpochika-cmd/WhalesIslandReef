using System;
using System.Collections.Generic;
using System.Linq;

namespace Whalebone.Systems.Crew
{
    /// <summary>长期事件的存档字段。恢复时以原始 UTC 时间替换创建时间。</summary>
    public sealed class MemoryEvent
    {
        public DateTime Time;
        public float Importance;
        public string Kind;
        public string Text;

        /// <summary>记录事件种类、实际发生的事实及其重要性。</summary>
        public MemoryEvent(string kind, string text, float importance)
        {
            Time = DateTime.UtcNow;
            Kind = kind;
            Text = text;
            Importance = importance;
        }

        internal MemoryEvent Copy() => (MemoryEvent)MemberwiseClone();

        internal bool Valid => Time != default && !string.IsNullOrEmpty(Kind)
            && !string.IsNullOrEmpty(Text) && Importance >= 0 && Importance <= 1;
    }

    /// <summary>按录入顺序保存全量事件。Recent 和 Pending 中每一项都是完整的一问一答。</summary>
    public sealed class MemorySnapshot
    {
        public const int CurrentVersion = 1;
        public int Version = CurrentVersion;
        public string CrewId;
        public int TurnCount;
        public string Summary = "";
        public List<string> Recent = new List<string>();
        public List<string> Pending = new List<string>();
        public List<MemoryEvent> Events = new List<MemoryEvent>();
    }

    /// <summary>船员的三层记忆。摘要批次独立保存，避免第九轮存档后丢失第一轮信息。</summary>
    public sealed class CrewMemory
    {
        public const int MaxShortContext = 8;
        public const int SummarizeEvery = 10;
        private const int SummaryLimit = 1600;

        private readonly string _crewId;
        private List<MemoryEvent> _events = new List<MemoryEvent>();
        private readonly object _gate;
        private List<string> _recent = new List<string>();
        private List<string> _pending = new List<string>();
        private string _summary = "";
        private int _turnCount;

        internal CrewMemory(string crewId, object gate)
        {
            _crewId = crewId;
            _gate = gate;
        }

        /// <summary>保存完整的一轮。每十轮做本地摘录，外部纯文本压缩器不可用时仍保留对话事实。</summary>
        public void RecordDialogue(string player, string agent, Func<IReadOnlyList<string>, string> compress = null)
        {
            string turn = "船长：" + player + "\n船员：" + agent;
            lock (_gate)
            {
                _turnCount = checked(_turnCount + 1);
                _recent.Add(turn);
                if (_recent.Count > MaxShortContext) _recent.RemoveAt(0);
                _pending.Add(turn);
                if (_pending.Count != SummarizeEvery) return;
                string batch = null;
                if (compress != null)
                {
                    try { batch = compress(_pending.ToArray()); }
                    catch (Exception) { /* 压缩失败，保留下方可离线复算的原文摘录。 */ }
                }
                if (string.IsNullOrWhiteSpace(batch))
                    batch = string.Join("；", _pending.Select(t => Prefix(t.Replace('\n', ' '), 72)));
                // 近期批次在前。超出上下文预算时淘汰最旧的摘要，长期事件仍单独保存。
                _summary = Prefix("第" + (_turnCount - SummarizeEvery + 1) + "至" + _turnCount + "轮：" + batch
                    + (_summary.Length == 0 ? "" : "\n" + _summary), SummaryLimit);
                _pending.Clear();
            }
        }

        private static string Prefix(string text, int length)
        {
            if (text.Length <= length) return text;
            length--; // 为省略号留位
            if (char.IsHighSurrogate(text[length - 1])) length--;
            return text.Substring(0, length) + "…";
        }

        /// <summary>由事件所有者记录已裁决的事实。</summary>
        public void RecordEvent(string kind, string text, float importance)
        {
            if (kind != null && kind.StartsWith(CrewPayReaction.Prefix, StringComparison.Ordinal))
                throw new ArgumentException("薪酬事件只接受已经过核验的账本记录", nameof(kind));
            var entry = new MemoryEvent(kind, text, importance);
            if (!entry.Valid) throw new ArgumentException("无效的船员记忆事件。");
            lock (_gate) _events.Add(entry);
        }

        // 已封存事件的时间戳必须与同一事务写入数据库的快照一致。
        internal void AppendPayment(MemoryEvent item)
        {
            if (!item.Valid || !item.Kind.StartsWith(CrewPayReaction.Prefix, StringComparison.Ordinal))
                throw new ArgumentException("无效的薪酬记录");
            lock (_gate) _events.Add(item);
        }

        /// <summary>本地核对全部记忆层。外部通信不得直接发送这份文本。</summary>
        public string BuildMemorySection()
        {
            lock (_gate)
            {
                var parts = new List<string>();
                if (_summary.Length > 0) parts.Add("航程摘要：" + _summary);
                foreach (var e in _events.OrderByDescending(e => e.Importance).Take(3)) parts.Add(e.Kind + "：「" + e.Text + "」");
                parts.AddRange(_recent);
                return string.Join("\n", parts);
            }
        }

        /// <summary>导出独立快照，调用方可以在不影响当前会话的情况下序列化。</summary>
        public MemorySnapshot ExportSnapshot()
        {
            lock (_gate)
            {
                return new MemorySnapshot
                {
                    CrewId = _crewId, TurnCount = _turnCount, Summary = _summary,
                    Recent = new List<string>(_recent), Pending = new List<string>(_pending),
                    Events = _events.Select(e => e.Copy()).ToList()
                };
            }
        }

        /// <summary>先验版本、归属、轮次及重叠区间，失败不改变当前记忆。旧空档由调用方跳过。</summary>
        internal void Restore(MemorySnapshot snapshot)
        {
            if (snapshot == null || snapshot.Version != MemorySnapshot.CurrentVersion || snapshot.CrewId != _crewId
                || snapshot.TurnCount < 0 || snapshot.TurnCount == int.MaxValue
                || snapshot.Summary == null || snapshot.Summary.Length > SummaryLimit
                || (snapshot.TurnCount >= SummarizeEvery) != (snapshot.Summary.Length != 0)
                || snapshot.Recent == null || snapshot.Recent.Count != Math.Min(snapshot.TurnCount, MaxShortContext)
                || snapshot.Pending == null || snapshot.Pending.Count != snapshot.TurnCount % SummarizeEvery
                || snapshot.Recent.Any(string.IsNullOrEmpty) || snapshot.Pending.Any(string.IsNullOrEmpty)
                || snapshot.Events == null || snapshot.Events.Any(e => e == null || !e.Valid))
                throw new ArgumentException("船员记忆快照与当前角色或数据版本不符。", nameof(snapshot));
            int overlap = Math.Min(snapshot.Recent.Count, snapshot.Pending.Count);
            if (!snapshot.Recent.Skip(snapshot.Recent.Count - overlap)
                .SequenceEqual(snapshot.Pending.Skip(snapshot.Pending.Count - overlap)))
                throw new ArgumentException("待摘要内容与近期对话不一致。", nameof(snapshot));

            var recent = new List<string>(snapshot.Recent);
            var pending = new List<string>(snapshot.Pending);
            lock (_gate)
            {
                _events = snapshot.Events.Select(e => e.Copy()).ToList();
                _turnCount = snapshot.TurnCount;
                _summary = snapshot.Summary;
                _recent = recent;
                _pending = pending;
            }
        }
    }
}
