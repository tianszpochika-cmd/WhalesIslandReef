using System.Threading;
using Whalebone.Systems.Crew;
using System.Threading.Tasks;
#if !UNITY_5_3_OR_NEWER
using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
#endif

namespace Whalebone.Agent
{
    /// <summary>仅返回原始候选文本，解析与提交在 DialogueSession 内完成。</summary>
    public interface ILLMClient
    {
        string Name { get; }
        bool Available { get; }
        Task<string> CompleteAsync(string system, string user);
    }

    /// <summary>支持主动中断的传输可选实现，避免停止等待后上游仍长时间占用资源。</summary>
    public interface ICancellableLLMClient : ILLMClient
    {
        /// <summary>取消令牌覆盖整轮请求的等待、重试和超时。</summary>
        Task<string> CompleteAsync(string system, string user, CancellationToken token);
    }

#if !UNITY_5_3_OR_NEWER
    /// <summary>本机 CLI 诊断专用。游戏构建不含上游接口和凭据。</summary>
    public sealed class OllamaClient : ICancellableLLMClient, IDisposable
    {
        public string Name => "Ollama(" + Model + ")";
        public bool Available { get; private set; }
        public string Model { get; }
        private readonly HttpClient _http;

        /// <summary>绑定回环服务，拒绝外网地址和自动重定向。</summary>
        public OllamaClient(string baseUrl = "http://127.0.0.1:11434", string model = "qwen2.5:3b")
        {
            var endpoint = new Uri(baseUrl, UriKind.Absolute);
            if (!endpoint.IsLoopback || endpoint.Scheme != Uri.UriSchemeHttp)
                throw new ArgumentException("Ollama 诊断仅支持 HTTP 回环地址。", nameof(baseUrl));
            Model = model;
            _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
            {
                BaseAddress = endpoint,
                Timeout = TimeSpan.FromSeconds(25)
            };
        }

        /// <summary>探测服务是否可访问。</summary>
        public async Task<bool> ProbeAsync()
        {
            try
            {
                using var response = await _http.GetAsync("/api/tags");
                Available = response.IsSuccessStatusCode;
            }
            catch (HttpRequestException) { Available = false; }
            catch (OperationCanceledException) { Available = false; }
            return Available;
        }

        /// <summary>仅读取 message.content，拒绝损坏的上游信封。</summary>
        public Task<string> CompleteAsync(string system, string user)
            => CompleteAsync(system, user, CancellationToken.None);

        /// <summary>支持取消诊断连接和响应体读取。</summary>
        public async Task<string> CompleteAsync(string system, string user, CancellationToken token)
        {
            var body = JsonSerializer.Serialize(new
            {
                model = Model, stream = false,
                messages = new[] { new { role = "system", content = CrewAgent.BuildCliPrompt(system) }, new { role = "user", content = user } }
            });
            using var request = new StringContent(body, Encoding.UTF8, "application/json");
            using var response = await _http.PostAsync("/api/chat", request, token);
            response.EnsureSuccessStatusCode();
            try
            {
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("message", out var message)
                    && message.ValueKind == JsonValueKind.Object
                    && message.TryGetProperty("content", out var content)
                    && content.ValueKind == JsonValueKind.String)
                    return content.GetString();
            }
            catch (JsonException) { /* 坏信封与空响应均按无效候选处理。 */ }
            return null;
        }

        /// <summary>关闭诊断连接。</summary>
        public void Dispose() => _http.Dispose();
    }
#endif

    /// <summary>离线模板不改变好感，也不宣称任何指令已执行。</summary>
    public static class TemplateFallback
    {
        /// <summary>返回与角色相关的中性台词，不在船员间共享可变计数器。</summary>
        public static AgentReply Reply(CrewMember member, string playerInput)
        {
            return AgentReply.Template(member.Role == "helmsman"
                ? "我得先看着航向，船长。"
                : "海风太大，我没听清，船长。");
        }
    }
}
