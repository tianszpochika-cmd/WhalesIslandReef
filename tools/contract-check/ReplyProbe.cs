using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Whalebone.Agent;
using Whalebone.Systems.Crew;

/// <summary>在临时构建中对照共享语料、检查解析值并演示越界回复的实际副作用。</summary>
internal sealed class ReplyProbe : ILLMClient
{
    private readonly string _raw;
    private int _calls;
    public string Name => "ReplyProbe";
    public bool Available => true;

    private ReplyProbe(string raw) { _raw = raw; }

    public Task<string> CompleteAsync(string system, string user)
    {
        _calls++;
        return Task.FromResult(_raw);
    }

    private static bool Matches(AgentReply reply, string raw)
    {
        using var doc = JsonDocument.Parse(raw);
        var obj = doc.RootElement;
        return reply.Speech == obj.GetProperty("speech").GetString()
            && reply.Emotion.ToString().ToLowerInvariant() == obj.GetProperty("emotion").GetString()
            && reply.AffinityChange == obj.GetProperty("affinity_change").GetDouble()
            && reply.Action == obj.GetProperty("action").GetString()
            && reply.ActionArgs.SequenceEqual(obj.TryGetProperty("action_args", out var args)
                ? args.EnumerateArray().Select(a => a.GetString()) : Array.Empty<string>());
    }

    // 仅验证即将接入的客户端请求映射，不冒充运行时已有网关传输。
    private static bool CheckRequests(string file)
    {
        using var samples = JsonDocument.Parse(File.ReadAllBytes(file));
        int passed = 0;
        foreach (var sample in samples.RootElement.EnumerateArray())
        {
            var body = sample.GetProperty("body");
            bool valid = body.ValueKind == JsonValueKind.Object
                && body.TryGetProperty("crew_id", out var id) && id.ValueKind == JsonValueKind.String
                && body.TryGetProperty("player_input", out var input) && input.ValueKind == JsonValueKind.String
                && input.GetString().Length > 0
                && (!body.TryGetProperty("persona_snapshot", out var extra) || extra.ValueKind == JsonValueKind.String);
            if (valid != sample.GetProperty("valid").GetBoolean()) continue;
            if (valid)
            {
                string crewId = body.GetProperty("crew_id").GetString();
                string text = body.GetProperty("player_input").GetString();
                string json = body.TryGetProperty("persona_snapshot", out var snapshot)
                    ? JsonSerializer.Serialize(new { crew_id = crewId, player_input = text, persona_snapshot = snapshot.GetString() })
                    : JsonSerializer.Serialize(new { crew_id = crewId, player_input = text });
                using var actual = JsonDocument.Parse(json);
                if (!JsonElement.DeepEquals(body, actual.RootElement)) continue;
            }
            passed++;
        }
        int count = samples.RootElement.GetArrayLength();
        Console.WriteLine($"C# request mapping: {passed}/{count}");
        return count > 0 && passed == count;
    }

    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 2 && !CheckRequests(args[1])) return 1;
        using var samples = JsonDocument.Parse(File.ReadAllBytes(args[0]));
        int total = 0, passed = 0;
        string bad = null;
        foreach (var item in samples.RootElement.EnumerateArray())
        {
            string raw = item.GetProperty("raw").GetString();
            string name = item.GetProperty("name").GetString();
            bool valid = item.GetProperty("valid").GetBoolean();
            if (name == "affinity_change-50") bad = raw;
            var reply = AgentReply.FromJson(raw);
            if (reply.IsValid == valid && (!valid || Matches(reply, raw))) passed++;
            else Console.WriteLine("FAIL AgentReply " + name);
            total++;
        }
        Console.WriteLine($"AgentReply: {passed}/{total}");
        if (bad == null || total == 0) return 1;
        var probe = new ReplyProbe(bad);
        var crew = CrewMember.Create("probe", "水手", "helmsman");
        using var session = new DialogueSession(crew, probe);
        var received = await session.SpeakAsync("回港分红。");
        Console.WriteLine($"+50 repeated: calls={probe._calls} affinity=0->{crew.Stats.Affinity} action={received.Action}");
        return passed == total && probe._calls == 2 && crew.Stats.Affinity == 0
            && received.IsValid && received.Action == "none" ? 0 : 1;
    }
}
