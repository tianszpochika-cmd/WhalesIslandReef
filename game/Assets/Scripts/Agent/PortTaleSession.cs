using System;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Save;

namespace Whalebone.Agent
{
    // 正式入口仅在经过启动器确认的本地会话中绑定已有的本人客户端。
    internal interface ITaleChannel : IDisposable
    {
        bool Available { get; }
        bool LastReplyFromModel { get; }
        ChatTransportStatus Status { get; }
        Task<string> CompleteAsync(string context, string request, CancellationToken token);
    }

    internal sealed class LocalTaleChannel : ITaleChannel
    {
        private readonly HarborGatewayClient client;
        internal LocalTaleChannel(string id) => client = HarborGatewayClient.ForSession(id);
        public bool Available => client.Available;
        public bool LastReplyFromModel => client.LastReplyFromModel;
        public ChatTransportStatus Status => client.Status;
        public Task<string> CompleteAsync(string context, string request, CancellationToken token)
            => client.CompleteAsync(context, request, token);
        public void Dispose() => client.Dispose();
    }

    /// <summary>
    /// 由柜台在游戏线程为当前所选船员创建。Preview 不发送。每次确认只能使用最近一次预览。
    /// 面板隐藏、换页或失焦必须 Cancel。换人、换语言或退出世界必须 Dispose。唯一可跨线程的动作是取消外部 token。
    /// </summary>
    public sealed class PortTaleSession : IDisposable
    {
        private readonly SaveSystem.SavedTradeHost host;
        private readonly CrewMember member;
        private readonly Func<bool> focused;
        private readonly bool english;
        private readonly Func<string, ITaleChannel> open;
        private readonly TimeSpan deadline;
        private readonly int ownerThread = Environment.CurrentManagedThreadId;
        private readonly ShipState ship = GameState.CurrentShip;
        private readonly PlayerState player = GameState.CurrentPlayer;
        private ITaleChannel pending;
        private TalePreview approval;
        private CancellationTokenSource flight;
        private bool disposed, reading;
        private int generation;
        private static int sending;

        /// <summary>只读前景状态，不查询磁盘。防止同帧双击或换船员后重入。</summary>
        public bool Busy => reading || Volatile.Read(ref sending) != 0;

        public PortTaleSession(SaveSystem.SavedTradeHost host, CrewMember member,
            Func<bool> isVisibleAndFocused, bool english)
            : this(host, member, isVisibleAndFocused, english,
                Environment.GetEnvironmentVariable("WIR_ALLOW_LOCAL_TALES") == "1" &&
                SynchronizationContext.Current != null ? id => new LocalTaleChannel(id) : null,
                TimeSpan.FromSeconds(24)) { }

        internal PortTaleSession(SaveSystem.SavedTradeHost host, CrewMember member,
            Func<bool> isVisibleAndFocused, bool english, Func<string, ITaleChannel> open, TimeSpan deadline)
        {
            this.host = host ?? throw new ArgumentNullException(nameof(host));
            this.member = member ?? throw new ArgumentNullException(nameof(member));
            focused = isVisibleAndFocused ?? throw new ArgumentNullException(nameof(isVisibleAndFocused));
            this.english = english;
            this.open = open;
            this.deadline = deadline;
        }

        private bool OnOwner => ownerThread == Environment.CurrentManagedThreadId;

        private void RequireOwner()
        {
            if (!OnOwner) throw new InvalidOperationException("港口问询必须回到创建它的游戏线程");
        }

        private bool OnBoard()
        {
            if (ship == null || player == null || !ReferenceEquals(ship, GameState.CurrentShip) ||
                !ReferenceEquals(player, GameState.CurrentPlayer) || player.ShipId != ship.Id ||
                ship.CrewIds == null || !ship.CrewIds.Contains(member.Id)) return false;
            foreach (var live in GameState.CrewAgents)
                if (ReferenceEquals(member, live)) return true;
            return false;
        }

        private bool Seen(int version) => OnOwner && !disposed && version == generation &&
            OnBoard() && focused() && !disposed && version == generation && OnBoard();

        private TaleTopic Read(TaleShare share, int version, out TaleStatus status)
        {
            status = TaleStatus.Unavailable;
            if (!Seen(version)) return null;
            var news = SaveSystem.ReadPortNews(host);
            if (news == null || !Seen(version)) return null;
            var topic = TaleTopic.From(news, share, member.Role, english);
            status = topic == null ? TaleStatus.NoNews : TaleStatus.Ready;
            return topic;
        }

        /// <summary>只有创建预览、提交前和收到结果后才读取本港。渲染帧不得轮询此方法。</summary>
        public TalePreview Preview(TaleShare share = TaleShare.LocalOnly)
        {
            RequireOwner();
            if (disposed) return new TalePreview(TaleStatus.Cancelled, share);
            if (Busy)
            {
                if (!reading) ForgetApproval();
                return new TalePreview(TaleStatus.Busy, share);
            }
            reading = true;
            try
            {
                ForgetApproval();
                int version = generation;
                var topic = Read(share, version, out var status);
                if (version != generation) return new TalePreview(TaleStatus.Cancelled, share);
                if (topic == null) return new TalePreview(status, share);
                // 旧招聘编号可能拼入船长 ID。未授权的格式连传输对象都不创建。
                if (!Regex.IsMatch(member.Id, @"\Acrew_[a-f0-9]{32}\z", RegexOptions.CultureInvariant))
                    return new TalePreview(TaleStatus.CrewUnsupported, share, topic);
                pending = open?.Invoke(member.Id);
                if (pending == null || !pending.Available)
                {
                    ForgetApproval();
                    return new TalePreview(TaleStatus.Offline, share, topic);
                }
                return approval = new TalePreview(TaleStatus.Ready, share, topic);
            }
            finally { reading = false; }
        }

        /// <summary>只从明确的确认操作调用。await 保留 Unity 同步上下文，查询和反馈复核均在创建线程。</summary>
        public async Task<TaleResult> TellAsync(TalePreview approved, CancellationToken token = default)
        {
            RequireOwner();
            if (disposed) return new TaleResult(TaleStatus.Cancelled);
            if (Busy) return new TaleResult(TaleStatus.Busy);
            if (approved == null || !ReferenceEquals(approved, approval) || !approved.CanRequest)
                return new TaleResult(TaleStatus.Changed);
            if (Interlocked.CompareExchange(ref sending, 1, 0) != 0)
                return new TaleResult(TaleStatus.Busy);

            using var channel = pending;
            approval = null;
            pending = null;
            int version = generation;
            using var live = CancellationTokenSource.CreateLinkedTokenSource(token);
            flight = live;
            bool Cancelled() => !OnOwner || disposed || generation != version || live.IsCancellationRequested;
            try
            {
                if (Cancelled()) return new TaleResult(TaleStatus.Cancelled);
                var current = Read(approved.Share, version, out _);
                if (Cancelled()) return new TaleResult(TaleStatus.Cancelled);
                if (!approved.Topic.StillMatches(current)) return new TaleResult(TaleStatus.Changed);
                if (!channel.Available) return new TaleResult(TaleStatus.Offline, current.Fact);

                string raw = null;
                TaleStatus status;
                try
                {
                    var timer = Task.Delay(deadline, live.Token);
                    var reply = channel.CompleteAsync(current.Context, current.Request, live.Token);
                    var first = await Task.WhenAny(reply, timer);
                    if (first == timer)
                    {
                        _ = DrainAsync(reply);
                        status = TaleStatus.Timeout;
                    }
                    else
                    {
                        raw = await reply;
                        status = ConvertStatus(channel);
                    }
                }
                catch (OperationCanceledException) { status = TaleStatus.Timeout; }
                catch (Exception) { status = TaleStatus.Offline; } // 不向面板或日志输出传输异常、身份或正文。

                if (Cancelled()) return new TaleResult(TaleStatus.Cancelled);
                var now = Read(approved.Share, version, out _);
                if (Cancelled()) return new TaleResult(TaleStatus.Cancelled);
                if (!current.StillMatches(now)) return new TaleResult(TaleStatus.Changed);
                if (status != TaleStatus.Received) return new TaleResult(status, now.Fact);
                var parsed = AgentReply.FromJson(raw);
                if (!now.Accepts(parsed)) return new TaleResult(TaleStatus.Rejected, now.Fact);
                if (Cancelled()) return new TaleResult(TaleStatus.Cancelled);
                return new TaleResult(TaleStatus.Received, now.Fact, parsed.Speech);
            }
            finally
            {
                flight = null;
                try { live.Cancel(); }
                finally { Volatile.Write(ref sending, 0); }
            }
        }

        private static TaleStatus ConvertStatus(ITaleChannel channel)
        {
            var status = channel.Status;
            if (status == ChatTransportStatus.Timeout) return TaleStatus.Timeout;
            if (status == ChatTransportStatus.InvalidReply) return TaleStatus.Rejected;
            if (!channel.Available || status != ChatTransportStatus.Received) return TaleStatus.Offline;
            return channel.LastReplyFromModel ? TaleStatus.Received : TaleStatus.Rejected;
        }

        // 有的底层实现可能忽略取消。等待其释放时不捕获 Unity 上下文，不再引用本地世界，也不公布迟到的结果。
        private static async Task DrainAsync(Task reply)
        {
            try { await reply.ConfigureAwait(false); }
            catch (Exception) { }
        }

        private void ForgetApproval()
        {
            approval = null;
            pending?.Dispose();
            pending = null;
        }

        public void Cancel()
        {
            RequireOwner();
            ++generation;
            ForgetApproval();
            flight?.Cancel();
        }

        public void Dispose()
        {
            RequireOwner();
            if (disposed) return;
            disposed = true;
            Cancel();
        }
    }
}
