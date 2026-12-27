#if !UNITY_5_3_OR_NEWER
using System;
using Whalebone.Systems.Crew;
using System.Threading.Tasks;

namespace Whalebone.Agent
{
    // ============================================================
    // 本地 CLI 演示入口（仅用于骨架验证，Unity 内由 UI 对话系统替代）
    // 用法：
    //   dotnet run -- --mock                模拟 LLM 演示闭环（无网络）
    //   dotnet run                           本地 Ollama（需已运行）
    // ============================================================
    public static class Bootstrap
    {
        public static async Task<int> Main(string[] args)
        {
            Console.WriteLine("=== 鲸骨航线 · 纯 Agent 骨架自检 ===");
            int failed = AgentCoreTests.RunAll();
            Console.WriteLine(failed == 0 ? ">> 全部自测通过" : ">> 有 " + failed + " 项自测失败！");
            Console.WriteLine();

            bool mock = Array.IndexOf(args, "--mock") >= 0;
            using var local = mock ? null : new OllamaClient();
            ILLMClient llm;
            if (mock)
            {
                llm = new MockClient();
                Console.WriteLine("[链路] 使用 Mock 模型（演示用）");
            }
            else
            {
                llm = local;
                Console.WriteLine(await local.ProbeAsync() ? "[链路] 本机 Ollama 可用" : "[链路] 无可用模型，使用离线模板");
            }

            // ---- 创建一名船员 ----
            var agent = CrewMember.Create("crew_01", "老耗子", traitIds: new[] { "trait_old_sailor", "trait_greedy" });
            using var session = new DialogueSession(agent, llm);

            Console.WriteLine(">> 船上有船员：【" + agent.DisplayName + "】" + CrewMember.RoleName(agent.Role));
            Console.WriteLine(">> 输入说的话与他交谈；输入 stats 看状态；输入 exit 退出。");
            Console.WriteLine();

            while (true)
            {
                Console.Write("你 > ");
                string input = Console.ReadLine();
                if (input == null) break;
                input = input.Trim();
                if (input == "exit") break;
                if (input == "stats")
                {
                    var stats = agent.Stats;
                    Console.WriteLine($"     id = {agent.Id}");
                    Console.WriteLine($"     morale = {stats.Morale}");
                    Console.WriteLine($"     loyalty = {stats.Loyalty}");
                    Console.WriteLine($"     health = {stats.Health}");
                    Console.WriteLine($"     fatigue = {stats.Fatigue}");
                    Console.WriteLine($"     affinity = {stats.Affinity}");
                    Console.WriteLine("     叛变风险等级 = " + stats.Warning);
                    continue;
                }
                if (input.Length == 0) continue;

                AgentReply reply;
                try { reply = await session.SpeakAsync(input); }
                catch (Exception e) { Console.WriteLine("    [错误] " + e.Message); continue; }

                Console.WriteLine("    " + agent.DisplayName + "（" + reply.Emotion + "）> " + reply.Speech);
                if (reply.Action != "none") Console.WriteLine("    [动作] " + reply.Action);
                if (session.LastAffinityDelta != 0f)
                    Console.WriteLine("    [好感] " + (session.LastAffinityDelta > 0 ? "+" : "") + session.LastAffinityDelta + " → 当前 " + agent.Stats.Affinity);
            }
            Console.WriteLine("=== 演示结束 ===");
            return failed == 0 ? 0 : 1;
        }
    }

    // ---- Mock 模型：返回固定结构化 JSON，验证闭环逻辑 ----
    public class MockClient : ILLMClient
    {
        public string Name => "Mock";
        public bool Available => true;
        private int _n = 0;
        private static readonly string[] Replies =
        {
            "{\"speech\":\"海风腥得很，这趟怕是要来风暴。\",\"emotion\":\"suspicious\",\"affinity_change\":1,\"action\":\"none\"}",
            "{\"speech\":\"船长待我不薄，这杯酒我先敬您。\",\"emotion\":\"happy\",\"affinity_change\":3,\"action\":\"toast\"}",
            "{\"speech\":\"拖欠的饷银要是再不给，兄弟们可要说话了。\",\"emotion\":\"angry\",\"affinity_change\":-5,\"action\":\"warn_pay\"}",
            "{\"speech\":\"风浪再大，我老耗子也不会丢下船。\",\"emotion\":\"sad\",\"affinity_change\":0,\"action\":\"none\"}"
        };
        public Task<string> CompleteAsync(string system, string user)
        {
            return Task.FromResult(Replies[_n++ % Replies.Length]);
        }
    }
}
#endif
