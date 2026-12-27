using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using Whalebone.Agent;
using IslandTrial;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Events;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Save.Tests
{
    [NonParallelizable]
    public sealed class TaleReplayTests
    {
        private sealed class Channel : ITaleChannel
        {
            internal readonly TaskCompletionSource<string> Answer =
                new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal string Context, Request, Id;
            internal int Calls, Opens, Ends;
            internal CancellationToken Token;
            public bool Available { get; set; } = true;
            public bool LastReplyFromModel { get; set; } = true;
            public ChatTransportStatus Status { get; set; } = ChatTransportStatus.Received;
            public Task<string> CompleteAsync(string context, string request, CancellationToken token)
            {
                ++Calls;
                Token = token;
                Context = context;
                Request = request;
                return Answer.Task; // 故意忽略取消，验证迟到回答永不发布。
            }
            public void Dispose() => ++Ends;
        }

        private sealed class Pump : SynchronizationContext
        {
            private readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();
            public override void Post(SendOrPostCallback cb, object state) => queue.Add(() => cb(state));
            internal T Finish<T>(Task<T> task)
            {
                while (!task.IsCompleted)
                {
                    if (queue.TryTake(out var work, 3000)) work();
                    else Assert.Fail("no owner-thread continuation");
                }
                return task.GetAwaiter().GetResult();
            }
        }

        private SynchronizationContext previous;
        private Pump pump;
        private string file;
        private int owner;
        private bool visible, authorized;
        private int offThread, reads;
        private FishingBoat boat;
        private WeatherClock clock;
        private IslandSite port;
        private SaveSystem.SavedTradeHost host;
        private CrewMember member;
        private Channel channel;
        private Action readHook;

        [SetUp]
        public void Begin()
        {
            previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(pump = new Pump());
            owner = Environment.CurrentManagedThreadId;
            visible = authorized = true;
            offThread = reads = 0;
            readHook = null;
            file = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "tale-"+Guid.NewGuid().ToString("N"), "save.db"));
            GameState.Reset();
            SaveSystem.DbPath = file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(file));
            SaveSystem.NewGame(new NewGameParams { CaptainName = "PRIVATE_CAPTAIN" });
            Bind();
        }

        private void Bind()
        {
            channel = new Channel();
            var old = GameState.Voyage;
            member = GameState.CrewAgents.First();
            port = IslandChart.Town;
            boat = old == null ? new FishingBoat(port.BerthX, port.BerthZ, 90) : FishingBoat.Restore(old.Boat);
            if (old == null) boat.AssignHelm(HelmSource.None);
            clock = new WeatherClock(old?.Seed ?? 68, old?.Tick ?? 0, GameState.CurrentShip.Climate);
            host = SaveSystem.OpenTradeHost(boat, () =>
            {
                CheckThread();
                ++reads;
                readHook?.Invoke();
                return new VoyageSnapshot(clock.Seed, clock.Tick, boat.ExportSnapshot(), "shore",
                    port.LandingX, port.LandingY, port.LandingZ, 0);
            }, () => { CheckThread(); return authorized ? port.Id : null; });
        }

        [TearDown]
        public void End()
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            GameState.Reset();
            SaveSystem.DbPath = SaveSystem.LegacyDbPath = null;
            Assert.Zero(offThread);
        }

        private void CheckThread()
        {
            if (Environment.CurrentManagedThreadId != owner) Interlocked.Increment(ref offThread);
        }

        private PortTaleSession Session(CrewMember selected = null, bool english = false, int timeout = 9000)
            => new PortTaleSession(host, selected ?? member, () => { CheckThread(); return visible; }, english,
                id => { CheckThread(); ++channel.Opens; channel.Id = id; return channel; },
                TimeSpan.FromMilliseconds(timeout));

        private static string Reply(string speech, string action = "none", string args = "[]", int affinity = 0)
            => "{\"speech\":\"" + speech + "\",\"emotion\":\"neutral\",\"affinity_change\":" + affinity
                + ",\"action\":\"" + action + "\",\"action_args\":" + args + "}";

        [Test]
        public void Tales_OfflineAndNoNewsKeepOnlyVerifiedCard()
        {
            Assert.IsTrue(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WIR_ALLOW_LOCAL_TALES")));
            using var local = new PortTaleSession(host, member, () => visible, false);
            var only = local.Preview();
            Assert.AreEqual(TaleStatus.Offline, only.Status);
            Assert.IsNotEmpty(only.Fact);
            Assert.IsFalse(only.CanRequest);
            Assert.IsFalse(pump.Finish(local.TellAsync(only)).HasSpeech);
            using var replay = Session();
            Assert.AreEqual(TaleStatus.NoNews, replay.Preview(TaleShare.ShareTrade).Status);
            Assert.AreEqual(TaleStatus.NoNews, replay.Preview(TaleShare.ShareSighting).Status);
            Assert.AreEqual(TaleStatus.NoNews, replay.Preview((TaleShare)77).Status);
            authorized = false;
            Assert.AreEqual(TaleStatus.Unavailable, replay.Preview().Status);
            Assert.Zero(channel.Opens);
        }

        [Test]
        public void Tales_IdentityIsTheSelectedLiveMemberOnly()
        {
            var copy = CrewMember.Create(member.Id, "COPY");
            using var same = Session(copy);
            Assert.AreEqual(TaleStatus.Unavailable, same.Preview().Status);
            var legacy = CrewMember.Create("crew_player_anyone_0", "Old");
            GameState.PublishCrew(new[] { legacy });
            GameState.CurrentShip.CrewIds.Add(legacy.Id);
            using var old = Session(legacy);
            var review = old.Preview();
            Assert.AreEqual(TaleStatus.CrewUnsupported, review.Status);
            Assert.IsFalse(review.CanRequest);
            Assert.IsNotEmpty(review.Fact);
            Assert.Zero(channel.Opens);
            Assert.IsFalse(pump.Finish(old.TellAsync(review)).HasSpeech);
            Assert.Zero(channel.Calls);
            Assert.AreEqual("crew_player_anyone_0", legacy.Id);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Tales_ApprovalSendsMinimalInputOnceWithoutStateWrites(bool english)
        {
            using var session = Session(english: english);
            member.Memory.RecordDialogue("SECRET_LOG", "NAME PRIVATE");
            var affinity = member.Stats.Affinity;
            var memory = member.Memory.ExportSnapshot();
            var money = GameState.CurrentPlayer.Money;
            var revision = GameState.Revision;
            var before = File.ReadAllBytes(file);
            var preview = session.Preview();
            Assert.IsTrue(preview.CanRequest);
            Assert.Zero(channel.Calls);
            string speech = preview.Fact + (english ? " I feel rather curious." : "我心里有些好奇。");
            var request = session.TellAsync(preview);
            Assert.IsTrue(session.Busy);
            Assert.AreEqual(1, channel.Calls);
            Assert.AreEqual(member.Id, channel.Id);
            Assert.IsTrue(channel.Context.Contains(preview.Fact));
            Assert.LessOrEqual(channel.Request.Length, 512);
            Assert.LessOrEqual(channel.Context.Length, 4096);
            foreach (string value in new[] { "PRIVATE", "SECRET", member.DisplayName, member.Id,
                GameState.CurrentShip.Id, GameState.CurrentPlayer.Id, "500", "sugar", "蔗糖", "海湾村", "Cove Village" })
                Assert.IsFalse((channel.Context+channel.Request).Contains(value), "unexpected private or other-port data");
            Assert.AreEqual(TaleStatus.Busy, session.Preview().Status);
            Assert.AreEqual(TaleStatus.Busy, pump.Finish(session.TellAsync(preview)).Status);
            using var second = Session();
            Assert.AreEqual(TaleStatus.Busy, second.Preview().Status);
            Task.Run(() => channel.Answer.SetResult(Reply(speech))).GetAwaiter().GetResult();
            var result = pump.Finish(request);
            Assert.IsTrue(result.HasSpeech);
            Assert.AreEqual(speech, result.Speech);
            Assert.AreEqual(preview.Fact, result.Fact);
            Assert.AreEqual(TaleStatus.Changed, pump.Finish(session.TellAsync(preview)).Status);
            Assert.AreEqual(1, channel.Calls);
            Assert.AreEqual(1, channel.Ends);
            Assert.IsFalse(session.Busy);
            Assert.AreEqual(affinity, member.Stats.Affinity);
            Assert.AreEqual(memory.TurnCount, member.Memory.ExportSnapshot().TurnCount);
            CollectionAssert.AreEqual(memory.Recent, member.Memory.ExportSnapshot().Recent);
            Assert.AreEqual(money, GameState.CurrentPlayer.Money);
            Assert.AreEqual(revision, GameState.Revision);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(file));
        }

        // Direct player input with the existing island pilot. Every receipt is created by the
        // domain market through its proper counter. No prebuilt player DB and no wallet edits.
        private void SailTo(IslandSite destination)
        {
            var sea = new SeaSampler();
            var pilot = new IslandPilot(port,destination);
            boat.AssignHelm(HelmSource.Player);
            void Order(VesselCommand action, double value=0)
            {
                var status = boat.Command(HelmSource.Player,action,value);
                if (status != VesselCommandResult.Applied && status != VesselCommandResult.AlreadySet)
                    Assert.Fail("Rejected control " + status);
            }
            while (pilot.TryPlan(boat,clock.Next,out var plan))
            {
                if (plan.Weigh) Order(VesselCommand.WeighAnchor);
                Order(VesselCommand.Sail,plan.Sail);
                Order(VesselCommand.Rudder,plan.Rudder);
                if (plan.Row && boat.Row(HelmSource.Player,plan.Drive,plan.Turn)!=VesselCommandResult.Applied)
                    Assert.Fail("Rowing rejected");
                if (plan.Drop) Order(VesselCommand.DropAnchor);
                var result = boat.Step(clock.Next,sea,IslandChart.CanOccupy);
                if (result != VesselStepResult.Advanced && result != VesselStepResult.Anchored)
                    Assert.Fail("Navigation blocked");
                clock.Advance();
            }
            boat.AssignHelm(HelmSource.None);
            Assert.AreSame(destination,IslandChart.MooredAt(boat));
            port=destination;
            if (port.HasMarket) Assert.AreEqual(TradeCommit.Committed,host.AdvanceMarketDay());
        }

        private void Trade(string order, TradeSide side, string id, int units, MarketCondition condition, int delta)
        {
            var market = new Market(host);
            var price = market.Quote(side,id,units);
            Assert.AreEqual(TradeStatus.Ready,price.Status);
            Assert.AreEqual(condition, price.Quote.Weather.Condition);
            Assert.AreEqual(delta, price.Quote.Delta);
            Assert.AreEqual(TradeStatus.Applied,market.Execute(order,price.Quote).Status);
        }

        [Test]
        public void Tales_ShareOnlyTheChosenPastTradeAcrossColdLoad()
        {
            Trade("town-buy",TradeSide.Buy,"sugar",10,MarketCondition.Normal,-139);
            SailTo(IslandChart.Islet);
            SailTo(IslandChart.Village);
            Trade("village-sell",TradeSide.Sell,"sugar",10,MarketCondition.HighWind,187);
            Trade("village-buy",TradeSide.Buy,"herbs",6,MarketCondition.HighWind,-95);
            SailTo(IslandChart.Town);
            Trade("town-sell",TradeSide.Sell,"herbs",6,MarketCondition.Normal,113);
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Bind();
            using var session = Session();
            var news = SaveSystem.ReadPortNews(host);
            Assert.IsNotNull(news?.OtherTrade);
            var here = session.Preview();
            Assert.IsFalse(here.Fact.Contains("海湾村"));
            var approved = session.Preview(TaleShare.ShareTrade);
            Assert.IsTrue(approved.CanRequest);
            Assert.IsTrue(approved.Fact.StartsWith("听船长说，以前在海湾村"));
            Assert.IsTrue(approved.Fact.Contains(news.OtherTrade.Side == TradeSide.Buy ? "买过" : "卖过"));
            Assert.AreEqual(TaleStatus.Changed, pump.Finish(session.TellAsync(here)).Status);
            Assert.Zero(channel.Calls);
            channel.Answer.SetResult(Reply(approved.Fact+"我很惊讶。"));
            var result = pump.Finish(session.TellAsync(approved));
            Assert.IsTrue(result.HasSpeech);
            Assert.IsFalse(channel.Context.Any(char.IsDigit));
            Assert.IsFalse(channel.Context.Contains(here.Fact));
            Assert.IsTrue(channel.Context.Contains(approved.Fact));
            Assert.AreEqual(566, GameState.CurrentPlayer.Money);
        }

        [Test]
        public void Tales_SightingIsReportedHistoryAndNotPersonalOrCurrent()
        {
            var book = MarketBook.Empty();
            var hold = new TradeHold("boat", 40, 1000, 100, 100, new Dictionary<string, int>());
            var local = new TradeContext("world", "person", 1, 40000, 1, true, 500, hold, book.Town);
            var data = new[]
            {
                new EventRecord(VoyageEvent.WreckClue, 1250, 0, 10, "private", Goods.Village, 0),
                new EventRecord(VoyageEvent.RationFight, 3750, 0, 10, "private", Goods.Village, 0)
            };
            var report = new PortNews(local, new WeatherClock(68,40000).Current, Array.Empty<TradeReceipt>(), data);
            Assert.AreEqual(NewsAge.Outdated, report.OtherEventAge);
            var zh = TaleTopic.From(report,TaleShare.ShareSighting,member.Role,false);
            var en = TaleTopic.From(report,TaleShare.ShareSighting,member.Role,true);
            Assert.AreEqual("听船长说，海湾村附近有过沉船线索。", zh.Fact);
            Assert.IsTrue(en.Fact.Contains("once a clue to a wreck near Cove Village"));
            Assert.IsFalse(zh.Context.Contains("private"));
            Assert.IsFalse(en.Context.Contains("private"));
            Assert.IsFalse(zh.Accepts(AgentReply.FromJson(Reply("我发现了沉船。我很高兴。"))));
            Assert.IsTrue(zh.Accepts(AgentReply.FromJson(Reply(zh.Fact+"我倒犯嘀咕。"))));
        }

        [Test]
        public void Tales_HeaderRulesKeepOrdinaryBackwardCompatibility()
        {
            using var client = new HarborGatewayClient(member.Id, null, null, 0);
            var raw = Reply("回放。");
            Assert.AreEqual(raw, client.AcceptReply(raw, "application/json", new[] {"model"}));
            Assert.IsTrue(client.LastReplyFromModel);
            Assert.AreEqual(raw, client.AcceptReply(raw, "application/json", null));
            Assert.AreEqual(ChatTransportStatus.Received, client.Status);
            Assert.IsFalse(client.LastReplyFromModel);
            Assert.IsNull(client.AcceptReply(raw, "application/json", new[] {"template"}));
            Assert.AreEqual(ChatTransportStatus.Template, client.Status);
            foreach (var values in new[] { Array.Empty<string>(), new[] {"model", "model"}, new[] {"MODEL"}, new[] {"other"} })
            {
                Assert.IsNull(client.AcceptReply(raw, "application/json", values));
                Assert.IsFalse(client.LastReplyFromModel);
            }
            Assert.IsNull(client.AcceptReply(raw, "text/html", new[] {"model"}));
            Assert.IsNull(client.AcceptReply("{}", "application/json", new[] {"model"}));
            Assert.IsFalse(client.LastReplyFromModel);
        }

        [Test]
        public void Tales_RejectsUnsupportedClaimsAndAllProposals()
        {
            using var s = Session();
            var fact = s.Preview().Fact;
            string valid = fact+"我很安心。";
            foreach (string raw in new[]
            {
                Reply(valid, action:"report"), Reply(valid, args:"[\"weather\"]"), Reply(valid, affinity:1),
                Reply(valid, affinity:-1), Reply(fact+"快收帆。"), Reply(fact+"我心里有五两银子。"),
                Reply(fact+"我心里有点好奇，奖赏到账。"), Reply(fact+"我心里有点好奇。<b>奖励</b>"),
                Reply(fact+"我很开心。明日会起雾。"), Reply(fact+"糖价12银币。"), Reply(fact+"我很安心。\u200b"),
                Reply(fact+"我很安心。\\n"), Reply("海湾村有雨。我很安心。"), Reply(fact), "malformed", "{}",
                Reply(valid).Replace("\"affinity_change\":0","\"affinity_change\":0,\"x\":1")
            })
            {
                channel = new Channel();
                channel.Answer.SetResult(raw);
                var result = pump.Finish(s.TellAsync(s.Preview()));
                Assert.AreEqual(TaleStatus.Rejected, result.Status);
                Assert.AreEqual(fact, result.Fact);
                Assert.IsEmpty(result.Speech);
            }
            using var english = Session(english:true);
            var other = english.Preview();
            channel = new Channel();
            channel.Answer.SetResult(Reply(other.Fact+" I feel glad. Buy sugar now!"));
            Assert.AreEqual(TaleStatus.Rejected, pump.Finish(english.TellAsync(english.Preview())).Status);
        }

        [TestCase(ChatTransportStatus.Received, TaleStatus.Rejected)]
        [TestCase(ChatTransportStatus.Unauthorized, TaleStatus.Offline)]
        [TestCase(ChatTransportStatus.Expired, TaleStatus.Offline)]
        [TestCase(ChatTransportStatus.Template, TaleStatus.Offline)]
        [TestCase(ChatTransportStatus.Quota, TaleStatus.Offline)]
        [TestCase(ChatTransportStatus.Timeout, TaleStatus.Timeout)]
        [TestCase(ChatTransportStatus.Throttled, TaleStatus.Offline)]
        public void Tales_NonModelNeverSpeaks(ChatTransportStatus transport, TaleStatus expected)
        {
            using var session = Session();
            var preview = session.Preview();
            channel.LastReplyFromModel = false;
            channel.Status = transport;
            channel.Answer.SetResult(Reply(preview.Fact+"我很安心。"));
            var result = pump.Finish(session.TellAsync(preview));
            Assert.AreEqual(expected, result.Status);
            Assert.AreEqual(preview.Fact, result.Fact);
            Assert.IsFalse(result.HasSpeech);
        }

        [TestCase("focus")]
        [TestCase("hidden")]
        [TestCase("owner")]
        [TestCase("port")]
        [TestCase("roster")]
        [TestCase("world")]
        [TestCase("day")]
        [TestCase("close")]
        public void Tales_DropStaleResponseWithoutThreadHopping(string action)
        {
            using var s = Session();
            using var token = new CancellationTokenSource();
            var p = s.Preview();
            var task = s.TellAsync(p,token.Token);
            Assert.IsFalse(task.IsCompleted);
            switch (action)
            {
                case "focus": visible = false; s.Cancel(); visible = true; break;
                case "hidden": visible = false; break;
                case "port": authorized = false; break;
                case "roster": GameState.CurrentShip.CrewIds.Clear(); break;
                case "world": GameState.Reset(); break;
                case "day":
                    clock.Advance(40000);
                    boat.Step(clock.Current,new SeaSampler(),IslandChart.CanOccupy);
                    break;
                case "owner": Task.Run(() => token.Cancel()).GetAwaiter().GetResult(); break;
                case "close": s.Dispose(); break;
            }
            bool stopped = action == "owner" || action == "close" || action == "focus";
            if (!stopped) channel.Answer.SetResult(Reply(p.Fact+"我很放心。"));
            var result = pump.Finish(task);
            Assert.AreEqual(stopped ? TaleStatus.Cancelled : TaleStatus.Changed, result.Status);
            Assert.IsEmpty(result.Fact);
            Assert.IsEmpty(result.Speech);
            Assert.IsFalse(s.Busy);
            if (stopped)
            {
                Assert.IsTrue(channel.Token.IsCancellationRequested);
                channel.Answer.SetResult(Reply(p.Fact+"我很放心。"));
            }
        }

        [Test]
        public void Tales_CancelledOrStaleApprovalNeverSends()
        {
            using var session = Session();
            var info = session.Preview();
            session.Cancel();
            Assert.AreEqual(TaleStatus.Changed, pump.Finish(session.TellAsync(info)).Status);
            var approval = session.Preview();
            authorized = false;
            Assert.AreEqual(TaleStatus.Changed, pump.Finish(session.TellAsync(approval)).Status);
            authorized = true;
            Assert.AreEqual(TaleStatus.Cancelled,
                pump.Finish(session.TellAsync(session.Preview(), new CancellationToken(true))).Status);
            var next = session.Preview();
            readHook = session.Cancel;
            Assert.AreEqual(TaleStatus.Cancelled, pump.Finish(session.TellAsync(next)).Status);
            Assert.Zero(channel.Calls);
        }

        [Test]
        public void Tales_LateResponseAndTransportFaultReleaseGate()
        {
            using var session = Session(timeout:25);
            var preview = session.Preview();
            var result = pump.Finish(session.TellAsync(preview));
            Assert.AreEqual(TaleStatus.Timeout,result.Status);
            Assert.IsFalse(result.HasSpeech);
            Assert.AreEqual(preview.Fact,result.Fact);
            Assert.IsTrue(channel.Token.IsCancellationRequested);
            Assert.IsFalse(session.Busy);
            channel.Answer.SetException(new IOException("synthetic fault after timeout"));
            channel = new Channel();
            channel.Answer.SetException(new IOException("not for the UI"));
            var failure = pump.Finish(session.TellAsync(session.Preview()));
            Assert.AreEqual(TaleStatus.Offline,failure.Status);
            Assert.AreEqual(preview.Fact,failure.Fact);
            Assert.IsFalse(session.Busy);
        }

        [Test]
        public void Tales_OptInAloneCannotCreateAnIdentity()
        {
            Assert.IsTrue(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WIR_ALLOW_LOCAL_TALES")));
            Environment.SetEnvironmentVariable("WIR_ALLOW_LOCAL_TALES","1",EnvironmentVariableTarget.Process);
            try
            {
                using var local = new PortTaleSession(host,member,() => true,false);
                var preview = local.Preview();
                Assert.AreEqual(TaleStatus.Offline, preview.Status);
                Assert.IsFalse(preview.CanRequest);
                Assert.IsNotEmpty(preview.Fact);
                Assert.IsFalse(pump.Finish(local.TellAsync(preview)).HasSpeech);
            }
            finally { Environment.SetEnvironmentVariable("WIR_ALLOW_LOCAL_TALES",null,EnvironmentVariableTarget.Process); }
        }

        [Test]
        public void Tales_ExpiredBetweenPreviewAndConfirmNeverSends()
        {
            using var s = Session();
            var p = s.Preview();
            channel.Available = false;
            channel.Status = ChatTransportStatus.Expired;
            var result = pump.Finish(s.TellAsync(p));
            Assert.AreEqual(TaleStatus.Offline, result.Status);
            Assert.AreEqual(p.Fact, result.Fact);
            Assert.Zero(channel.Calls);
            Assert.AreEqual(1,channel.Ends);
        }

        [Test]
        public void Tales_ExpiredInFlightDiscardsEvenAModelMarkedReply()
        {
            using var s = Session();
            var p = s.Preview();
            var pending = s.TellAsync(p);
            channel.Available = false;
            channel.Answer.SetResult(Reply(p.Fact+"我很担心。"));
            var result = pump.Finish(pending);
            Assert.AreEqual(TaleStatus.Offline,result.Status);
            Assert.AreEqual(p.Fact,result.Fact);
            Assert.IsFalse(result.HasSpeech);
        }

        [Test]
        public void Tales_GameThreadOnlyAndNoFramePolling()
        {
            using var session = Session();
            var preview = session.Preview();
            int prior = reads;
            for (int i=0;i<600;++i) Assert.IsFalse(session.Busy);
            Assert.AreEqual(prior, reads);
            var task = Task.Run(() => session.Preview());
            Assert.Throws<InvalidOperationException>(() => task.GetAwaiter().GetResult());
            Assert.AreEqual(prior, reads);
            Assert.IsTrue(preview.CanRequest);
        }

        [Test]
        public void Review_NewBusyPreviewRevokesPriorConsent()
        {
            using var first = Session();
            var original = first.Preview();
            Assert.IsTrue(original.CanRequest);
            var idle = channel;
            channel = new Channel();
            using var second = Session();
            var current = second.Preview();
            var flight = second.TellAsync(current);
            Assert.IsTrue(second.Busy);
            Assert.AreEqual(TaleStatus.Busy, first.Preview(TaleShare.ShareTrade).Status);
            channel.Answer.SetResult(Reply(current.Fact+"我很安心。"));
            Assert.AreEqual(TaleStatus.Received,pump.Finish(flight).Status);
            idle.Answer.SetResult(Reply(original.Fact+"我很安心。"));
            Assert.AreEqual(TaleStatus.Changed,pump.Finish(first.TellAsync(original)).Status);
            Assert.Zero(idle.Calls);
            Assert.AreEqual(1,idle.Ends);
        }

        [Test]
        public void Review_ApprovalRequiresOwnSameSession()
        {
            using var one = Session();
            var first = one.Preview();
            var firstChannel=channel;
            channel = new Channel();
            using var two = Session();
            var second=two.Preview();
            Assert.AreEqual(first.Fact,second.Fact);
            Assert.AreEqual(TaleStatus.Changed,pump.Finish(two.TellAsync(first)).Status);
            Assert.Zero(channel.Calls);
            Assert.Zero(firstChannel.Calls);
            channel.Answer.SetResult(Reply(second.Fact+"我很安心。"));
            Assert.IsTrue(pump.Finish(two.TellAsync(second)).HasSpeech);
            Assert.AreEqual(1,channel.Calls);
            Assert.Zero(firstChannel.Calls);
        }

        [Test]
        public void Review_OutdatedApprovalLosesAuthorityEvenWhenFactSoundsValid()
        {
            using var s=Session();
            var first=s.Preview();
            clock.Advance(40000);
            boat.Step(clock.Current,new SeaSampler(),IslandChart.CanOccupy);
            channel.Answer.SetResult(Reply(first.Fact+"我很安心。"));
            var result=pump.Finish(s.TellAsync(first));
            Assert.AreEqual(TaleStatus.Changed,result.Status);
            Assert.IsEmpty(result.Speech);
            Assert.IsEmpty(result.Fact);
            Assert.Zero(channel.Calls);
        }

        [Test]
        public void Review_OnlyAuthorisedWordingGetsDisplayed()
        {
            using var s=Session();
            foreach (string suffix in new[]{"我很安心。","我很安心。开帆！","我很安心。交易成功。","我得到了一袋糖。","我很安心。  ","我很安心。<b>","我很安心。0","我很安心。\u2066","我很安心。\u3000"})
            {
                var expected=suffix=="我很安心。";
                channel=new Channel();
                var preview=s.Preview();
                channel.Answer.SetResult(Reply(preview.Fact+suffix));
                var result=pump.Finish(s.TellAsync(preview));
                Assert.AreEqual(expected,result.HasSpeech);
                Assert.AreEqual(preview.Fact,result.Fact);
                Assert.AreEqual(expected?preview.Fact+suffix:"",result.Speech);
            }
        }
    }
}
