#if !UNITY_5_3_OR_NEWER
using Whalebone.Systems.Crew;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Whalebone.Agent
{
    // ============================================================
    // 纯自测（无网络、无第三方依赖）：
    // 覆盖 强逻辑数值 / JSON 解析 / Persona 组装 / 分支锁
    // 在 Unity 里可对应为 Edit Mode 单元测试
    // ============================================================
    public static class AgentCoreTests
    {
        public static int RunAll()
        {
            int failed = 0;
            failed += Check("JSON 解析字符串+数字+数组", TestReplyParse);
            failed += Check("JSON 转义（引号/反斜杠）", TestReplyEscape);
            failed += Check("叛变风险随忠诚下降而上升", TestMutinyRisk);
            failed += Check("好感度夹取 ±100", TestAffinityClamp);
            failed += Check("Persona prompt 包含 JSON 指令与约束", TestPersonaPrompt);
            failed += Check("分支锁：低好感锁求情分支", TestBranchLock);
            failed += Check("两次越界拒绝、第二次合法、网关单次", () => Task.Run(TestRetry).GetAwaiter().GetResult());
            failed += Check("在途、重放与乱序请求", () => Task.Run(TestReplay).GetAwaiter().GetResult());
            failed += Check("取消或替换会话后迟到回复隔离", () => Task.Run(TestLate).GetAwaiter().GetResult());
            failed += Check("超时、断线、离线模板", () => Task.Run(TestOffline).GetAwaiter().GetResult());
            failed += Check("逐轮恢复 1–20 轮、8 轮窗口、摘要超时保留事实", TestMemory);
            failed += Check("长期事件 Top3 稳定排序、时间、重复恢复与深拷贝", TestMemoryEvents);
            failed += Check("角色隔离及坏快照原子拒绝", TestIsolation);
            failed += Check("百轮长文本摘要预算与恢复", TestLongHistory);
            failed += Check("切层后验证过劳、越权、志愿任职和技能特质", TestCrew);
            failed += Check("取消令牌传至客户端、实际结算与短路", () => Task.Run(TestTransport).GetAwaiter().GetResult());
            failed += Check("1675 年、角色隔离、公开承诺与长上下文", () => Task.Run(TestPrivacy).GetAwaiter().GetResult());
            return failed;
        }

        private static int Check(string name, Func<bool> test)
        {
            bool ok = false;
            try { ok = test(); }
            catch (Exception e) { Console.WriteLine("[EX] " + name + " : " + e.Message); return 1; }
            Console.WriteLine((ok ? "[OK] " : "[FAIL] ") + name);
            return ok ? 0 : 1;
        }

        private static bool TestReplyParse()
        {
            string json = "{\"speech\":\"起风了，收帆！\",\"emotion\":\"afraid\",\"affinity_change\":-3,\"action\":\"trim_sail\",\"action_args\":[\"main\",\"fast\"]}";
            var r = AgentReply.FromJson(json);
            return r.IsValid
                && r.Speech == "起风了，收帆！"
                && r.Emotion == Emotion.Afraid
                && r.AffinityChange == -3f
                && r.Action == "trim_sail"
                && r.ActionArgs.Length == 2 && r.ActionArgs[1] == "fast";
        }

        private static bool TestReplyEscape()
        {
            string json = "{\"speech\":\"他说\\\"今天\\\"不走，\\\\反斜杠\\\\\",\"emotion\":\"sad\",\"affinity_change\":0,\"action\":\"none\"}";
            var r = AgentReply.FromJson(json);
            return r.Speech == "他说\"今天\"不走，\\反斜杠\\" && r.Action == "none";
        }

        private static bool TestMutinyRisk()
        {
            var low = CreateCrew().Stats;
            var high = new CrewMember(new CrewSnapshot
            {
                Id = "risk", Name = "水手", Culture = "eng", Role = "deckhand",
                Loyalty = 15, Morale = 20, Fatigue = 95
            }).Stats;
            return low.Warning == MutinyRisk.Low && high.Warning == MutinyRisk.Critical &&
                   Math.Abs(high.GetMutinyRisk() - .52f) < .00001f;
        }

        private static bool TestAffinityClamp()
        {
            var stats = CreateCrew().Stats;
            foreach (int bad in new[] { -11, 11, 50, int.MaxValue })
            {
                try { stats.ApplyAffinityChange(bad); return false; }
                catch (ArgumentOutOfRangeException) { }
                if (stats.Affinity != 0) return false;
            }
            for (int i = 0; i < 11; i++) stats.ApplyAffinityChange(10);
            if (stats.Affinity != 100 || stats.ApplyAffinityChange(10) != 0) return false;
            for (int i = 0; i < 21; i++) stats.ApplyAffinityChange(-10);
            return stats.Affinity == -100 && stats.ApplyAffinityChange(-10) == 0;
        }

        private static bool TestPersonaPrompt()
        {
            var crew = CrewMember.Create("test", "老耗子", traitIds: new[] { "trait_greedy" });
            string prompt = CrewAgent.BuildCliPrompt(CrewAgent.BuildContext(crew));
            return prompt.Contains("老耗子") && prompt.Contains("贪婪")
                && prompt.Contains("affinity_change") && prompt.Contains("约束");
        }

        private static bool TestBranchLock()
        {
            var member = new CrewMember(new CrewSnapshot
            {
                Id = "branch", Name = "水手", Culture = "eng", Role = "deckhand",
                Affinity = -80, Loyalty = 30
            });
            if (!member.Stats.IsBranchLocked("plead") || member.Stats.IsBranchLocked("intimidate")) return false;
            var data = member.Capture();
            data.Affinity = 10;
            data.Loyalty = 90;
            var next = new CrewMember(data);
            return !next.Stats.IsBranchLocked("plead") && next.Stats.IsBranchLocked("intimidate");
        }

        private const string Bad = "{\"speech\":\"坏数据\",\"emotion\":\"happy\",\"affinity_change\":50,\"action\":\"steer\"}";
        private const string Good = "{\"speech\":\"听到了。\",\"emotion\":\"happy\",\"affinity_change\":10,\"action\":\"none\"}";

        private sealed class FakeClient : ILLMClient
        {
            private readonly Func<int, Task<string>> _respond;
            internal int Calls;
            internal FakeClient(Func<int, Task<string>> respond) { _respond = respond; }
            public string Name => "Fake";
            public bool Available { get; set; } = true;
            public Task<string> CompleteAsync(string system, string user) => _respond(++Calls);
        }

        private static CrewMember CreateCrew(string id = "sailor") =>
            CrewMember.Create(id, "老水手", "helmsman");

        private static async Task<bool> TestRetry()
        {
            var agent = CreateCrew();
            var invalid = new FakeClient(i => Task.FromResult(Bad));
            using var first = new DialogueSession(agent, invalid);
            var fallback = await first.SpeakAsync("试航");
            if (!fallback.IsValid || fallback.Action != "none" || invalid.Calls != 2
                || agent.Stats.Affinity != 0 || agent.Memory.ExportSnapshot().TurnCount != 0
                || !first.LastUsedTemplate || agent.Memory.BuildMemorySection().Contains("坏数据")) return false;
            var retry = new FakeClient(i => Task.FromResult(i == 1 ? Bad : Good));
            using var second = new DialogueSession(agent, retry);
            var accepted = await second.SpeakAsync("转舵");
            if (accepted.Speech != "听到了。" || agent.Stats.Affinity != 10 || retry.Calls != 2) return false;
            using var gateway = new DialogueSession(agent, invalid, retryInvalid: false);
            return (await gateway.SpeakAsync("航向")).Action == "none"
                && agent.Stats.Affinity == 10 && invalid.Calls == 3 && agent.Memory.ExportSnapshot().TurnCount == 1;
        }

        private static async Task<bool> TestReplay()
        {
            var agent = CreateCrew();
            var response = new TaskCompletionSource<string>();
            var client = new FakeClient(i => response.Task);
            using var session = new DialogueSession(agent, client);
            var first = session.SpeakAsync("转舵", 4);
            try { await session.SpeakAsync("转舵", 4); return false; }
            catch (InvalidOperationException) { }
            response.SetResult(Good);
            await first;
            foreach (long id in new long[] { 4, 1 })
            {
                try { await session.SpeakAsync("转舵", id); return false; }
                catch (InvalidOperationException) { }
            }
            return agent.Stats.Affinity == 10 && client.Calls == 1;
        }

        private static async Task<bool> TestLate()
        {
            var agent = CreateCrew();
            foreach (bool replace in new[] { false, true })
            {
                var response = new TaskCompletionSource<string>();
                var client = new FakeClient(i => response.Task);
                using var session = new DialogueSession(agent, client);
                using var cts = new CancellationTokenSource();
                var first = session.SpeakAsync("秘密", 1, cts.Token);
                if (replace) new DialogueSession(agent, client).Dispose();
                else cts.Cancel();
                try { await first; return false; }
                catch (OperationCanceledException) { }
                response.SetResult(Good);
                if (agent.Stats.Affinity != 0 || !string.IsNullOrEmpty(agent.Memory.BuildMemorySection())) return false;
            }
            return true;
        }

        private static async Task<bool> TestOffline()
        {
            var agent = CreateCrew();
            var late = new TaskCompletionSource<string>();
            var client = new FakeClient(i => i == 1 ? late.Task : throw new System.IO.IOException("断线"));
            using var session = new DialogueSession(agent, client, timeoutMs: 40);
            if ((await session.SpeakAsync("超时")).Action != "none") return false;
            late.SetResult(Good);
            if ((await session.SpeakAsync("断线")).Action != "none") return false;
            client.Available = false;
            var offline = await session.SpeakAsync("离线");
            return offline.IsValid && offline.Action == "none" && agent.Stats.Affinity == 0 && client.Calls == 2
                && agent.Memory.ExportSnapshot().TurnCount == 0 && !agent.Memory.BuildMemorySection().Contains("听到了。");
        }

        private static bool TestMemory()
        {
            var crew = CreateCrew();
            for (int i = 1; i <= 20; i++)
            {
                string input = i == 1 ? "回港分红" : "去第" + i + "站";
                crew.Memory.RecordDialogue(input, "收到" + i, _ => throw new TimeoutException());
                var data = crew.Memory.ExportSnapshot();
                if (data.TurnCount != i || data.Recent.Count != Math.Min(i, 8)
                    || data.Pending.Count != i % 10 || !data.Recent[0].EndsWith("收到" + Math.Max(1, i - 7), StringComparison.Ordinal))
                    return false;
                if (i <= 8 && !crew.Memory.BuildMemorySection().Contains("回港分红")) return false;
                if (i == 9 && (crew.Memory.BuildMemorySection().Contains("回港分红") || data.Summary != "")) return false;
                if (i >= 10 && !data.Summary.Contains("回港分红")) return false;
                if (i == 20 && !data.Summary.Contains("去第20站")) return false;
                string expected = crew.Memory.BuildMemorySection();
                var next = CreateCrew();
                next.Memory.Restore(data);
                if (next.Memory.BuildMemorySection() != expected) return false;
                data.Pending.Clear();
                data.Recent.Clear();
                if (next.Memory.BuildMemorySection() != expected) return false;
                crew = next;
            }
            return true;
        }

        private static bool TestMemoryEvents()
        {
            var memory = CreateCrew().Memory;
            memory.RecordEvent("decision", "承诺", 0.8f);
            memory.RecordEvent("event", "风暴", 0.8f);
            memory.RecordEvent("event", "停泊", 0.2f);
            memory.RecordEvent("event", "搁浅", 0.9f);
            string expected = memory.BuildMemorySection();
            if (expected != "event：「搁浅」\ndecision：「承诺」\nevent：「风暴」") return false;
            var snapshot = memory.ExportSnapshot();
            var time = snapshot.Events[0].Time;
            var restored = CreateCrew().Memory;
            restored.Restore(snapshot);
            restored.Restore(snapshot);
            snapshot.Events[0].Text = "篡改";
            snapshot.Events[0].Time = default;
            var next = restored.ExportSnapshot();
            return restored.BuildMemorySection() == expected && memory.BuildMemorySection() == expected
                && next.Events.Count == 4 && next.Events[0].Text == "承诺" && next.Events[0].Time == time;
        }

        private static bool TestIsolation()
        {
            var a = CreateCrew("a");
            a.Memory.RecordEvent("decision", "甲的私事", 1);
            var b = CreateCrew("b");
            b.Memory.RecordDialogue("回港", "去港口");
            b.Memory.RecordEvent("event", "岸边", 0.5f);
            if (ReferenceEquals(a.Memory, b.Memory)) return false;
            string before = b.Memory.BuildMemorySection();
            var badVersion = b.Memory.ExportSnapshot();
            badVersion.Version++;
            var badEvent = b.Memory.ExportSnapshot();
            badEvent.Events[0].Importance = float.NaN;
            var badBatch = b.Memory.ExportSnapshot();
            badBatch.Pending[0] = "异文";
            foreach (var invalid in new[] { a.Memory.ExportSnapshot(), badVersion, badEvent, badBatch })
            {
                try { b.Memory.Restore(invalid); return false; }
                catch (ArgumentException) { }
                if (before != b.Memory.BuildMemorySection()) return false;
            }
            return !before.Contains("甲的私事") && !a.Memory.BuildMemorySection().Contains("回港");
        }

        private static bool TestLongHistory()
        {
            var crew = CreateCrew();
            string words = new string('帆', 70) + "🪝";
            for (int i = 0; i < 100; ++i)
                crew.Memory.RecordDialogue(words, words);
            var snapshot = crew.Memory.ExportSnapshot();
            var restored = CreateCrew();
            restored.Memory.Restore(snapshot);
            return restored.Memory.BuildMemorySection() == crew.Memory.BuildMemorySection()
                && snapshot.Summary.Contains("第91至100轮") && snapshot.Summary.Length <= 1600;
        }

        private static bool TestCrew()
        {
            var crew = CrewMember.Create("a", "水手", traitIds: new[] { "trait_old_sailor" });
            if (crew.CheckCommand("steer", true) != CrewDecision.WrongRole ||
                crew.TryVolunteer("helmsman", false) != CrewDecision.Unauthorized ||
                crew.TryVolunteer("helmsman", true) != CrewDecision.Allowed ||
                crew.CheckCommand("steer", true) != CrewDecision.Allowed ||
                crew.Stats.EffectiveSkill(SkillType.Sailing) != 2) return false;
            crew.Stats.TickDaily(fatigueDelta: 85);
            return crew.CheckCommand("steer", true) == CrewDecision.TooTired;
        }

        private sealed class Cancellable : ICancellableLLMClient
        {
            public string Name => "cancellable";
            public bool Available => true;
            internal bool Wait;
            internal string Context;
            internal CancellationToken Received;
            public Task<string> CompleteAsync(string system, string user) => throw new Exception("令牌未传递");
            public async Task<string> CompleteAsync(string system, string user, CancellationToken token)
            {
                Context = system;
                Received = token;
                if (Wait) await Task.Delay(Timeout.Infinite, token);
                return Good;
            }
        }

        private static async Task<bool> TestTransport()
        {
            var crew = CreateCrew();
            var delayed = new TaskCompletionSource<string>();
            bool nearby = true;
            using (var guarded = new DialogueSession(crew, new FakeClient(_ => delayed.Task), canCommit: () => nearby))
            {
                var pending = guarded.SpeakAsync("请稍等");
                nearby = false;
                delayed.SetResult(Good);
                try { await pending; return false; } catch (OperationCanceledException) { }
                if (crew.Memory.ExportSnapshot().TurnCount != 0 || crew.Stats.Affinity != 0) return false;
            }
            var client = new Cancellable { Wait = true };
            using var session = new DialogueSession(crew, client);
            using var cts = new CancellationTokenSource();
            var request = session.SpeakAsync("换船", cts.Token);
            cts.Cancel();
            try { await request; return false; } catch (OperationCanceledException) { }
            if (!client.Received.IsCancellationRequested || crew.Memory.ExportSnapshot().TurnCount != 0)
                return false;
            client.Wait = false;
            for (int i = 0; i < 11; i++) await session.SpeakAsync("返港");
            if (session.LastAffinityDelta != 0 || crew.Stats.Affinity != 100 || session.LastUsedTemplate)
                return false;
            client.Wait = true;
            using var limited = new DialogueSession(crew, client, timeoutMs: 50);
            var fallback = await limited.SpeakAsync("报风向");
            return limited.LastUsedTemplate && fallback.Action == "none" && client.Received.IsCancellationRequested
                && crew.Memory.ExportSnapshot().TurnCount == 11 && limited.LastAffinityDelta == 0;
        }

        private static async Task<bool> TestPrivacy()
        {
            var source = new CrewSnapshot
            {
                Id = "PRIVATE_ID", Name = "米格尔", Culture = "spa", Role = "lookout", Affinity = -73,
                TraitIds = { "trait_old_sailor" }, Relations = { ["PRIVATE_TARGET"] = 89 },
                Constraints = { "PRIVATE_PROMPT" }, Backstory = "PRIVATE_HISTORY"
            };
            var crew = new CrewMember(source);
            crew.Memory.RecordEvent("private", "PRIVATE_EVENT", 1);
            crew.Memory.RecordEvent("captain_pledge", "回来分第一网鱼", .01f);
            for (int i = 0; i < 8; i++) crew.Memory.RecordEvent("public", "已知" + i + new string('鱼', 500), 1);
            for (int i = 0; i < 60; i++) crew.Memory.RecordDialogue("第" + i + "轮" + new string('船', 620), "收到");
            var client = new Cancellable();
            using var one = new DialogueSession(crew, client);
            await one.SpeakAsync("我们约定了什么？");
            string text = client.Context;
            if (text.Length > 4000 || !text.Contains("1675") || !text.Contains("米格尔")
                || !text.Contains("西班牙") || !text.Contains("瞭望员") || !text.Contains("老水手")
                || !text.Contains("回来分第一网鱼") || !text.Contains("第59轮") || text.Contains("PRIVATE")
                || text.Contains("affinity_change") || text.Contains("-73") || text.Contains("已知2")) return false;
            using var two = new DialogueSession(CreateCrew("b"), client);
            await two.SpeakAsync("我们约定了什么？");
            return !client.Context.Contains("分第一网鱼") && !client.Context.Contains("米格尔");
        }
    }
}
#endif
