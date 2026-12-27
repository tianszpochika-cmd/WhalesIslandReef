using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Save.Tests
{
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class HiringTests
    {
        private string _dir, _file;
        private FishingBoat boat;
        private SaveSystem.SavedHiringDesk desk;
        private SaveSystem.SavedPassageLog log;
        private SaveSystem.SavedSupplyHost stores;
        private static IslandSite Town => IslandChart.Town;

        [SetUp]
        public void Begin()
        {
            _dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "wir-hire-" + Guid.NewGuid().ToString("N")));
            _file = Path.Combine(_dir, "save.db");
            SaveSystem.DbPath = _file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(_file, Path.GetFullPath(SaveSystem.ResolveDbPath()));
            Assert.IsFalse(File.Exists(_file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams { CaptainName = "签约试验" });
            Bind();
        }

        private void Bind()
        {
            boat = new FishingBoat(Town.BerthX, Town.BerthZ, 90);
            boat.AssignHelm(HelmSource.None);
            stores = SaveSystem.OpenSupplyHost(boat, Frame, () => false);
            desk = SaveSystem.OpenHiringDesk(boat, Frame);
            log = SaveSystem.OpenPassageLog(boat, Frame);
        }

        private VoyageSnapshot Frame() => new VoyageSnapshot(68, 0, boat.ExportSnapshot(), "shore",
            Town.LandingX, Town.LandingY, Town.LandingZ, 0);

        [TearDown]
        public void End()
        {
            GameState.Reset();
            SaveSystem.DbPath = null;
            SaveSystem.LegacyDbPath = null;
            string backups = Path.Combine(_dir, "Backups");
            if (Directory.Exists(backups))
            {
                foreach (string file in Directory.GetFiles(backups)) File.Delete(file);
                Directory.Delete(backups);
            }
            if (Directory.Exists(_dir))
            {
                foreach (string file in Directory.GetFiles(_dir)) File.Delete(file);
                Directory.Delete(_dir);
            }
        }

        [Test]
        public void Hiring_PreviewCannotModifyContractOrRepeat()
        {
            var veteran = GameState.CrewAgents.Single();
            var proposal = desk.Offer(0);
            proposal.TryVolunteer("helmsman", true);
            var first = log.Read();
            Assert.AreEqual(HiringStatus.Signed, desk.Sign(0, first));
            Assert.AreEqual(HiringStatus.ReviewAgain, desk.Sign(1, first));
            var next = log.Read();
            Assert.AreEqual(PassagePhase.Preparing, next.Phase);
            Assert.AreEqual(Town.Id, next.Current.HomePort);
            Assert.AreEqual(2, next.Current.CrewIds.Count);
            Assert.AreEqual(HiringStatus.AlreadyAboard, desk.Sign(0, next));
            Assert.AreEqual(HiringStatus.ReviewAgain, desk.Sign(8, next));
            Assert.AreSame(veteran, GameState.CrewAgents.First());
            Assert.AreEqual("deckhand", GameState.CrewAgents.Last().Role);
            Assert.AreNotSame(proposal, GameState.CrewAgents.Last());
            Assert.AreEqual(3, stores.Read().People);
            Assert.AreEqual(500, GameState.CurrentPlayer.Money);
            var changed = desk;
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Bind();
            Assert.AreEqual(HiringStatus.ReviewAgain, changed.Sign(2, next));
            Assert.AreEqual(2, GameState.CrewAgents.Count);
            Assert.AreEqual(3, stores.Read().People);
            CollectionAssert.AreEqual(proposal.TraitIds, GameState.CrewAgents.Single(x=>x.Id==proposal.Id).TraitIds);
            Assert.AreEqual(HiringStatus.AlreadyAboard, desk.Check(0, log.Read()));
        }

        [Test]
        public void Hiring_NewIdsStayOpaqueAndExistingCrewKeepTheirIdentity()
        {
            var expected=Enumerable.Range(0,desk.Count).Select(i=>desk.Offer(i).Id).ToArray();
            Assert.AreEqual(3,expected.Distinct().Count());
            foreach (string key in expected) StringAssert.IsMatch("^crew_[a-f0-9]{32}$",key);
            string old="crew_"+GameState.CurrentPlayer.Id+"_0";
            var first=CrewRecruitment.Candidate(old,"Mateo","deckhand","spa",167511);
            GameState.CurrentShip.CrewIds.Add(old);
            GameState.PublishCrew(new[] {first});
            SaveSystem.SaveVoyage(Frame());
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Bind();
            Assert.AreEqual(old,desk.Offer(0).Id);
            Assert.AreEqual(HiringStatus.AlreadyAboard,desk.Sign(0,log.Read()));
            Assert.AreEqual(expected[1],desk.Offer(1).Id);
            Assert.AreEqual(HiringStatus.Signed,desk.Sign(1,log.Read()));
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Bind();
            Assert.AreEqual(HiringStatus.AlreadyAboard,desk.Sign(1,log.Read()));
            Assert.AreEqual(1,GameState.CrewAgents.Count(x=>x.Id==old));
        }

        [Test]
        public void Hiring_FullRosterPersistsWithProvisions()
        {
            Assert.AreEqual(PassageStatus.Registered, log.Observe());
            for (int index=0; index<desk.Count; index++)
                Assert.AreEqual(HiringStatus.Signed, desk.Sign(index, log.Read()));
            Assert.AreEqual(4, GameState.CrewAgents.Count);
            Assert.AreEqual(4, GameState.CurrentShip.CrewCapacity);
            Assert.AreEqual(4, GameState.CurrentShip.CrewIds.Distinct().Count());
            Assert.AreEqual(5, stores.Read().People);
            Assert.AreEqual(4, log.Read().Current.CrewIds.Count);
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Bind();
            Assert.AreEqual(5, stores.Read().People);
            Assert.AreEqual(4, GameState.CrewAgents.Count);
            CollectionAssert.AreEquivalent(GameState.CrewAgents.Select(x=>x.Id),GameState.CurrentShip.CrewIds);
        }

        [Test]
        public void Hiring_DutyOrWriteFailureLeavesOriginalCrew()
        {
            var approval = log.Read();
            boat.AssignHelm(HelmSource.Player);
            Assert.AreEqual(HiringStatus.Away, desk.Sign(0, approval));
            boat.AssignHelm(HelmSource.None);
            using (var db = new SqliteDb(_file))
                db.Execute("CREATE TRIGGER no_join BEFORE INSERT ON crew_agents BEGIN SELECT RAISE(ABORT,'closed'); END");
            Assert.AreEqual(HiringStatus.SaveFailed, desk.Sign(0, approval));
            Assert.AreEqual(approval.SaveRevision, SaveSystem.Preview().Revision);
            Assert.AreEqual(1, GameState.CurrentShip.CrewIds.Count);
            Assert.AreEqual(1, GameState.CrewAgents.Count);
            Assert.AreEqual(2, stores.Read().People);
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Assert.AreEqual(1, GameState.CrewAgents.Count);
        }
    }
}
