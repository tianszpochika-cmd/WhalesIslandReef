using System;
using System.Text.Json;
using System.Threading.Tasks;
using Whalebone.Agent;

namespace UnityEngine
{
    // 仅提供查询字符串之外的三字段 JSON 请求体，实际网络、状态码和回复解析沿用游戏源码。
    internal static class JsonUtility
    {
        public static string ToJson(object data) =>
            JsonSerializer.Serialize(data, new JsonSerializerOptions { IncludeFields = true });
    }
}

internal static class GameProbe
{
    public static async Task<int> Main()
    {
        try
        {
            // 由本次测试进程的私有标准输入传入，不接受命令行凭据或公开连接文件。
            string url = Console.ReadLine(), crew = Console.ReadLine(), jwt = Console.ReadLine();
            using var client = new HarborGatewayClient(crew, url, jwt,
                DateTimeOffset.UtcNow.AddSeconds(50).ToUnixTimeMilliseconds());
            if (!client.Available) return 2;
            var raw = await client.CompleteAsync("Synthetic navigator", "What is the weather?");
            if (client.Status == ChatTransportStatus.Received)
            {
                var proposal = AgentReply.FromJson(raw);
                if (!proposal.IsValid || proposal.Action != "none" || proposal.AffinityChange != 0) return 3;
            }
            else if (raw != null) return 4;
            Console.WriteLine(client.Status);
            return 0;
        }
        catch { return 5; }
    }
}
