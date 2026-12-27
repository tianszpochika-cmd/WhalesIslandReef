using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace Whalebone.Agent
{
    /// <summary>本机网关的传输结果。收到合法提议也不能视为已执行或已扣款。</summary>
    public enum ChatTransportStatus
    {
        Offline, Pending, Received, Unauthorized, Quota, Throttled, Timeout, InvalidReply, Unreachable, Cancelled, Expired, Template
    }

    /// <summary>每名船员绑定一个可取消的回环客户端。只接受游戏会话令牌，不持有模型服务凭据。</summary>
    public sealed class HarborGatewayClient : ICancellableLLMClient, IDisposable
    {
        [Serializable]
        private sealed class ChatRequest
        {
            public string crew_id;
            public string player_input;
            public string persona_snapshot;
        }

        private readonly string _crewId;
        private readonly Uri _endpoint;
        private readonly HttpClient _client;
        private bool _disposed;
        private readonly long _expiresAt;
        private bool Expired => _client != null && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= _expiresAt;
        private ChatTransportStatus _status;

        /// <summary>不暴露连接地址或令牌的传输标识。</summary>
        public string Name => "Harbor gateway";
        /// <summary>只有成功绑定当前船员、URL 和登录身份才发起请求。</summary>
        public bool Available => !_disposed && _client != null && !Expired;
        /// <summary>最近一次传输的状态，供对话面板区分拒绝与格式错误。</summary>
        public ChatTransportStatus Status { get => Expired ? ChatTransportStatus.Expired : _status; private set => _status = value; }

        // 传闻只接受有明确模型来源的合法回包。普通对话仍兼容无来源头的旧网关。
        internal bool LastReplyFromModel { get; private set; }

        /// <summary>默认无登录配置时直接离线。开发入口由回环网关启动器以进程环境注入。</summary>
        public static HarborGatewayClient ForSession(string crewId)
        {
            long.TryParse(Environment.GetEnvironmentVariable("WIR_GATEWAY_EXPIRES_AT_MS"), out long expiresAt);
            return new HarborGatewayClient(crewId, Environment.GetEnvironmentVariable("WIR_GATEWAY_URL"),
                Environment.GetEnvironmentVariable("WIR_SESSION_JWT"), expiresAt);
        }

        /// <summary>只绑定现有 OpenAPI 路径。即使系统配置了代理也不向外转发本机身份。</summary>
        public HarborGatewayClient(string crewId, string endpoint, string jwt, long expiresAt)
        {
            if (string.IsNullOrWhiteSpace(crewId)) throw new ArgumentException("缺少船员身份", nameof(crewId));
            _crewId = crewId;
            _expiresAt = expiresAt;
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttp || uri.Host != "127.0.0.1" || uri.Port < 1 ||
                uri.UserInfo.Length != 0 || uri.PathAndQuery != "/api/v1/agent/chat" || uri.Fragment.Length != 0 ||
                string.IsNullOrWhiteSpace(jwt) || jwt.Length > 8192 ||
                !AuthenticationHeaderValue.TryParse("Bearer " + jwt, out var auth) || auth.Parameter != jwt)
                return;
            _endpoint = uri;
            _client = new HttpClient(new HttpClientHandler
            {
                UseCookies = false, UseProxy = false, AllowAutoRedirect = false
            })
            {
                Timeout = TimeSpan.FromSeconds(22),
                MaxResponseContentBufferSize = 64 * 1024
            };
            _client.DefaultRequestHeaders.Authorization = auth;
        }

        /// <summary>兼容基础接口，不在客户端重复重试。</summary>
        public Task<string> CompleteAsync(string system, string user) =>
            CompleteAsync(system, user, CancellationToken.None);

        /// <summary>传递精选上下文和发言。服务拒绝或无效回复只能走离线处理。</summary>
        public async Task<string> CompleteAsync(string system, string user, CancellationToken token)
        {
            LastReplyFromModel = false;
            token.ThrowIfCancellationRequested();
            if (!Available) return null;
            if (string.IsNullOrWhiteSpace(user) || user.Length > 512) throw new ArgumentException("无效发言");
            Status = ChatTransportStatus.Pending;
            var json = JsonUtility.ToJson(new ChatRequest
            {
                crew_id = _crewId, player_input = user, persona_snapshot = Limit(system ?? "")
            });
            try
            {
                using var body = new StringContent(json, Encoding.UTF8, "application/json");
                using var response = await _client.PostAsync(_endpoint, body, token);
                token.ThrowIfCancellationRequested();
                if (response.StatusCode != HttpStatusCode.OK)
                {
                    Status = (int)response.StatusCode switch
                    {
                        401 or 403 => ChatTransportStatus.Unauthorized,
                        402 => ChatTransportStatus.Quota,
                        429 => ChatTransportStatus.Throttled,
                        408 or 504 => ChatTransportStatus.Timeout,
                        _ => ChatTransportStatus.Unreachable
                    };
                    return null;
                }
                var data = await response.Content.ReadAsByteArrayAsync();
                token.ThrowIfCancellationRequested();
                if (Expired) return null;
                var raw = new UTF8Encoding(false, true).GetString(data);
                return AcceptReply(raw, response.Content.Headers.ContentType?.MediaType,
                    response.Headers.TryGetValues("X-WIR-Reply-Source", out var values) ? values : null);
            }
            catch (OperationCanceledException)
            {
                Status = token.IsCancellationRequested ? ChatTransportStatus.Cancelled : ChatTransportStatus.Timeout;
                token.ThrowIfCancellationRequested();
                return null;
            }
            catch (DecoderFallbackException)
            {
                Status = ChatTransportStatus.InvalidReply;
                return null;
            }
            catch (Exception e) when (e is HttpRequestException || e is IOException || e is ObjectDisposedException)
            {
                Status = ChatTransportStatus.Unreachable;
                token.ThrowIfCancellationRequested();
                return null;
            }
        }

        internal string AcceptReply(string raw, string mediaType, IEnumerable<string> values)
        {
            LastReplyFromModel = false;
            if (mediaType != "application/json" ||
                !AgentReply.FromJson(raw).IsValid)
            {
                Status = ChatTransportStatus.InvalidReply;
                return null;
            }
            // 旧服务未声明此可选头时兼容原始成功对象。绝不能从台词猜测来源。
            if (values != null)
            {
                using var source = values.GetEnumerator();
                string value = source.MoveNext() ? source.Current : null;
                if (source.MoveNext() || (value != "model" && value != "template"))
                {
                    Status = ChatTransportStatus.InvalidReply;
                    return null;
                }
                if (value == "template")
                {
                    Status = ChatTransportStatus.Template;
                    return null;
                }
                LastReplyFromModel = true;
            }
            Status = ChatTransportStatus.Received;
            return raw;
        }

        private static string Limit(string text)
        {
            if (text.Length <= 4096) return text;
            // 给姓名、背景与定性状态保留开头，也保留最新轮次和知识边界。
            int left = char.IsHighSurrogate(text[2045]) ? 2045 : 2046;
            int right = text.Length - 2046;
            if (char.IsLowSurrogate(text[right])) right++;
            return text.Substring(0, left) + "\n…\n" + text.Substring(right);
        }

        /// <summary>关闭场景时取消所有在途请求。</summary>
        public void Dispose()
        {
            _disposed = true;
            _client?.Dispose();
        }
    }
}
