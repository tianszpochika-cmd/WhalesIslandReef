using System;
using Whalebone.Systems.Crew;
using System.Threading;
using System.Threading.Tasks;

namespace Whalebone.Agent
{
    /// <summary>一个船员一次仅允许一条在途请求。重试沿用序号，只有最后一步能提交。</summary>
    public sealed class DialogueSession : IDisposable
    {
        private readonly CrewMember _agent;
        private readonly ILLMClient _llm;
        private readonly CancellationToken _conversation;
        private readonly object _gate = new object();
        /// <summary>最近一轮实际结算值，达到上限时可小于模型提议。</summary>
        public float LastAffinityDelta { get; private set; }

        /// <summary>最近提交的一轮是否使用本地模板。</summary>
        public bool LastUsedTemplate { get; private set; }
        private long _lastRequest;
        private bool _busy;
        private bool _closed;
        private readonly int _timeoutMs;
        private readonly bool _retryInvalid;
        private readonly Func<bool> _canCommit;

        /// <summary>本机原始候选最多重试一次。接网关时传 retryInvalid=false，由网关负责重试。</summary>
        public DialogueSession(CrewMember agent, ILLMClient llm,
            bool retryInvalid = true, int timeoutMs = 25000, Func<bool> canCommit = null)
        {
            if (timeoutMs <= 0) throw new ArgumentOutOfRangeException(nameof(timeoutMs));
            _agent = agent ?? throw new ArgumentNullException(nameof(agent));
            _llm = llm ?? throw new ArgumentNullException(nameof(llm));
            _timeoutMs = timeoutMs;
            _retryInvalid = retryInvalid;
            _canCommit = canCommit;
            _conversation = _agent.BeginConversation();
        }

        /// <summary>自动分配新序号。UI 重发同一条消息时应使用带 requestId 的重载。</summary>
        public Task<AgentReply> SpeakAsync(string playerInput, CancellationToken token = default)
            => SubmitAsync(playerInput, null, token);

        /// <summary>调用者在同一会话内使用单调递增的正序号。重复或乱序请求在调用模型前拒绝。</summary>
        public Task<AgentReply> SpeakAsync(string playerInput, long requestId, CancellationToken token = default)
            => SubmitAsync(playerInput, requestId, token);

        private async Task<AgentReply> SubmitAsync(string input, long? sequence, CancellationToken token)
        {
            if (string.IsNullOrEmpty(input)) throw new ArgumentException("对话输入为空。", nameof(input));
            token.ThrowIfCancellationRequested();
            CancellationTokenSource lease;
            lock (_gate)
            {
                if (_closed) throw new ObjectDisposedException(nameof(DialogueSession));
                if (_busy) throw new InvalidOperationException("上一条对话仍在等待。");
                long id = sequence ?? checked(_lastRequest + 1);
                if (id <= _lastRequest) throw new InvalidOperationException("重复或过期的对话序号。");
                lease = CancellationTokenSource.CreateLinkedTokenSource(_conversation, token);
                _lastRequest = id;
                _busy = true;
            }

            try
            {
                string system = CrewAgent.BuildContext(_agent);
                AgentReply reply = await GetReplyAsync(system, input, lease.Token);
                lock (_gate)
                {
                    lease.Token.ThrowIfCancellationRequested();
                    if (_closed || (_canCommit != null && !_canCommit())) throw new OperationCanceledException();
                    // 传输失败和解析失败只反馈给玩家，不占正式轮次或进入摘要。
                    if (reply == null)
                    {
                        LastAffinityDelta = 0;
                        LastUsedTemplate = true;
                        return TemplateFallback.Reply(_agent, input);
                    }
                    LastAffinityDelta = _agent.CommitDialogue(_conversation, input, reply.Speech, reply.AffinityChange);
                    LastUsedTemplate = false;
                    return reply;
                }
            }
            finally
            {
                lease.Dispose();
                lock (_gate) _busy = false;
            }
        }

        private async Task<AgentReply> GetReplyAsync(string system, string input, CancellationToken token)
        {
            if (!_llm.Available) return null;
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(token);
            budget.CancelAfter(_timeoutMs);
            var expired = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = budget.Token.Register(() => expired.TrySetResult(true));
            for (int i = 0; i < (_retryInvalid ? 2 : 1); i++)
            {
                if (budget.IsCancellationRequested) break;
                string raw;
                try
                {
                    var request = _llm is ICancellableLLMClient cancellable
                        ? cancellable.CompleteAsync(system, input, budget.Token)
                        : _llm.CompleteAsync(system, input);
                    if (await Task.WhenAny(request, expired.Task) != request)
                    {
                        // 老传输接口未必支持取消。观察迟到的异常，不再处理返回的数据。
                        _ = request.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                        break;
                    }
                    raw = await request;
                }
                catch (Exception e) when (e is TimeoutException || e is OperationCanceledException
                    || e is System.Net.Http.HttpRequestException || e is System.IO.IOException)
                {
                    break;
                }
                if (budget.IsCancellationRequested) break;
                var reply = AgentReply.FromJson(raw);
                if (reply.IsValid) return reply;
            }
            return null;
        }

        /// <summary>切换存档、场景或玩家时释放，任何迟到结果都不能写入数值和记忆。</summary>
        public void Dispose()
        {
            lock (_gate)
            {
                if (_closed) return;
                _closed = true;
            }
            _agent.EndConversation(_conversation);
        }
    }
}
