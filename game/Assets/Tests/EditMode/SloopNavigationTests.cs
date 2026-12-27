using System;
using System.Collections.Generic;
using NUnit.Framework;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Navigation.Tests
{
    /// <summary>运动船体和只读装载预检。测试不创建、替换或授权真实存档船只。</summary>
    public sealed class SloopNavigationTests
    {
        private const string Small = "small_fishing", Sloop = "sloop";
        private static WeatherFrame Wind(int tick, double speed = 8)
            => new WeatherFrame(0, tick, WeatherKind.Clear, 90, speed, 0, 12000, 0);

        private static VesselSnapshot RoundTrip(FishingBoat vessel)
        {
            var fields = vessel.ExportSnapshot().ToFields();
            return VesselSnapshot.FromFields(SaveJson.ParseDict(SaveJson.Stringify(fields)));
        }

        [Test]
        public void LiveBoat_AllBerthsMatchGateAndNoHelmIsAssigned()
        {
            foreach (var site in IslandChart.All)
            {
                var boat = FishingBoat.AtBerth(site, Sloop, 180);
                Assert.AreEqual(Sloop, boat.ShipTypeId);
                Assert.IsTrue(boat.IsAnchored);
                Assert.IsFalse(boat.IsGrounded);
                Assert.AreEqual(HelmSource.None, boat.Helm);
                Assert.AreEqual(-1, boat.LastTick);
                Assert.AreEqual(90, boat.Heading);
                Assert.AreEqual(site.BerthX + .29, boat.X);
                Assert.AreEqual(site.FootX, boat.X - 1.15, 1e-9);
                Assert.AreEqual(4.12, boat.Z - site.PierNorth, 1e-9);
                Assert.AreEqual(site.BerthZ + .315, boat.Z - 1.755, 1e-9);
                Assert.AreEqual(1.6 + 180 / (1025 * 40.04), boat.Draft, 1e-12);
                Assert.AreEqual(VesselCommandResult.Unauthorized, boat.Command(HelmSource.Player, VesselCommand.WeighAnchor));
                Assert.AreSame(site, IslandChart.MooredAt(boat));
                var snapshot = RoundTrip(boat);
                Assert.AreEqual(Sloop, snapshot.ShipTypeId);
                Assert.AreEqual(22, snapshot.ToFields().Count);
                Assert.AreEqual(2L, snapshot.ToFields()["version"]);
                Assert.AreEqual(Sloop, snapshot.ToFields()["shipTypeId"]);
                Assert.AreSame(site, IslandChart.MooredAt(snapshot));
                Assert.AreSame(site, IslandChart.MooredAt(FishingBoat.Restore(snapshot)));
                Assert.IsTrue(IslandChart.CanOccupy(Sloop, boat.X, boat.Z, boat.Heading));
                var original = FishingBoat.AtBerth(site, Small);
                Assert.AreEqual(site.BerthX, original.X);
                Assert.AreEqual(site.BerthZ, original.Z);
                Assert.AreSame(site, IslandChart.MooredAt(original));
                Assert.AreEqual(HelmSource.None, original.Helm);
                var old = RoundTrip(original);
                Assert.AreEqual(21, old.ToFields().Count);
                Assert.AreEqual(1L, old.ToFields()["version"]);
                Assert.IsFalse(old.ToFields().ContainsKey("shipTypeId"));
                Assert.AreEqual(Small, old.ShipTypeId);
                Assert.AreSame(site, IslandChart.MooredAt(old));
            }
        }

        [Test]
        public void LiveBoat_SnapshotVersionAndIdentityMustAgree()
        {
            var boat = FishingBoat.AtBerth(IslandChart.Town, Sloop, 9000);
            Check("version", 1L);
            Check("version", 3L);
            Check("version", "2");
            Check("shipTypeId", Small);
            Check("shipTypeId", "schooner");
            Check("shipTypeId", null);
            Check("shipTypeId", 2L);
            Check("cargo", 9000.1);
            Check("cargo", double.NaN);
            Check("extra", 1L);
            Check("east", 1d);
            Check("rudder", .5);
            var fields = boat.ExportSnapshot().ToFields();
            fields.Remove("shipTypeId");
            Assert.Throws<FormatException>(() => VesselSnapshot.FromFields(fields));
            fields = FishingBoat.AtBerth(IslandChart.Town, Small).ExportSnapshot().ToFields();
            fields["shipTypeId"] = Small;
            Assert.Throws<FormatException>(() => VesselSnapshot.FromFields(fields));
            Assert.AreEqual(9000, RoundTrip(boat).CargoMass);

            void Check(string key, object value)
            {
                var data = boat.ExportSnapshot().ToFields();
                data[key] = value;
                Assert.Throws<FormatException>(() => VesselSnapshot.FromFields(data));
            }
        }

        [Test]
        public void LiveBoat_MassAndTrialOnlyTypesAreRejected()
        {
            var site = IslandChart.Village;
            foreach (var id in new[] { null, "", "schooner", "square_runner", "small_galleon", "SLOOP" })
            {
                Assert.Throws<ArgumentException>(() => FishingBoat.AtBerth(site, id));
                Assert.IsFalse(IslandChart.CanOccupy(id, 5000, 5000, 90));
            }
            Assert.Throws<ArgumentNullException>(() => FishingBoat.AtBerth(null, Sloop));
            Assert.Throws<ArgumentOutOfRangeException>(() => FishingBoat.AtBerth(site, Sloop, 9000.01));
            Assert.Throws<ArgumentOutOfRangeException>(() => FishingBoat.AtBerth(site, Small, 1255.626));
            Assert.Throws<ArgumentOutOfRangeException>(() => FishingBoat.AtBerth(site, Sloop, double.NaN));
            var boat = FishingBoat.AtBerth(site, Sloop);
            Assert.IsTrue(boat.SetCargoMass(9000));
            Assert.IsFalse(boat.SetCargoMass(-1));
            Assert.IsFalse(boat.SetCargoMass(double.PositiveInfinity));
            Assert.AreEqual(9000, boat.CargoMass);
            var isolated = new FishingBoat(site.MoorX(Sloop), site.MoorZ(Sloop), 90,
                new HullSurvey(HullDesign.Find(Sloop), 150));
            Assert.IsNull(IslandChart.MooredAt(isolated));
            Assert.Throws<InvalidOperationException>(() => isolated.ExportSnapshot());
        }

        [Test]
        public void LiveBoat_DynamicPierClearanceIncludesSternAndStrictLimits()
        {
            foreach (var site in IslandChart.All)
            {
                double x = site.BerthX, edge = site.PierNorth;
                Assert.IsTrue(IslandChart.CanOccupy(x, site.BerthZ, 90));
                Assert.IsFalse(IslandChart.CanOccupy(Sloop, x, site.BerthZ, 90));
                Assert.IsFalse(IslandChart.CanOccupy(Sloop, x, edge + 2.15, 90));
                Assert.IsTrue(IslandChart.CanOccupy(Sloop, x, edge + 2.151, 90));
                Assert.IsFalse(IslandChart.CanOccupy(Sloop, x, edge + 7.54, 0));
                Assert.IsTrue(IslandChart.CanOccupy(Sloop, x, edge + 7.54, 180));
                Assert.IsFalse(IslandChart.CanOccupy(Sloop, site.CenterX, site.CenterZ, 45));
                var boat = FishingBoat.AtBerth(site, Sloop);
                var fields = boat.ExportSnapshot().ToFields();
                fields["x"] = boat.X + .649;
                Assert.AreSame(site, IslandChart.MooredAt(VesselSnapshot.FromFields(fields)));
                fields["x"] = boat.X + .65;
                Assert.IsNull(IslandChart.MooredAt(VesselSnapshot.FromFields(fields)));
                fields["x"] = boat.X;
                fields["heading"] = 102d;
                Assert.IsNull(IslandChart.MooredAt(VesselSnapshot.FromFields(fields)));
                fields["heading"] = 90d;
                fields["grounded"] = true;
                Assert.IsNull(IslandChart.MooredAt(VesselSnapshot.FromFields(fields)));
                fields["grounded"] = false;
                fields["anchored"] = false;
                Assert.IsNull(IslandChart.MooredAt(VesselSnapshot.FromFields(fields)));
                fields["z"] = edge + 2.151;
                fields["north"] = -.6;
                var close = FishingBoat.Restore(VesselSnapshot.FromFields(fields));
                double prior = close.Z;
                Assert.AreEqual(VesselStepResult.Blocked, close.Step(Wind(0, 0), new SeaSampler(false), (a,b,h) => true));
                Assert.AreEqual(prior, close.Z);
                Assert.AreEqual(0, close.Speed);
            }
            Assert.IsFalse(IslandChart.CanOccupy(Sloop, 0, double.NaN, 90));
            var village = IslandChart.Village;
            Assert.AreSame(village, IslandChart.ExpansionConflict(Sloop, village.BerthX, village.BerthZ, 90));
            Assert.IsNull(IslandChart.ExpansionConflict(village.BerthX, village.BerthZ, 90));
        }

        [TestCase(0)]
        [TestCase(180)]
        [TestCase(9000)]
        public void LiveBoat_SloopUsesIdenticalForcesAndRestoresMidLeg(int cargo)
        {
            var live = FishingBoat.AtBerth(IslandChart.Town, Sloop, cargo);
            var model = new VesselTrial(new HullSurvey(HullDesign.Find(Sloop), 150, cargo), live.X, live.Z, 90);
            var sea = new SeaSampler(false);
            live.AssignHelm(HelmSource.Player);
            Send(VesselCommand.WeighAnchor, 0);
            Send(VesselCommand.Sail, 1);
            for (int i = 0; i < 15200; i++)
            {
                if (i == 15000) Send(VesselCommand.Rudder, -.5);
                var frame = Wind(i);
                if (model.Step(frame, sea) != VesselStepResult.Advanced ||
                    live.Step(frame, sea) != VesselStepResult.Advanced ||
                    model.X != live.X || model.Z != live.Z || model.Heading != live.Heading ||
                    model.Pitch != live.Pitch || model.Heel != live.Roll ||
                    model.YawRate != live.YawRate || model.Speed != live.Speed ||
                    model.Height != live.Height || model.Draft != live.Draft)
                    Assert.Fail("单桅船与同输入试航轨迹不符 " + i);
                if (i == 7499 || i == 15050) live = FishingBoat.Restore(RoundTrip(live));
            }
            Assert.AreEqual(Sloop, live.ShipTypeId);
            Assert.AreEqual(cargo, live.CargoMass);
            Assert.Less(live.Heading, 90);
            Assert.AreEqual(VesselStepResult.OutOfSequence, live.Step(Wind(15199), sea));

            void Send(VesselCommand cmd, double value)
            {
                Assert.AreEqual(VesselCommandResult.Applied, live.Command(HelmSource.Player, cmd, value));
                Assert.AreEqual(VesselCommandResult.Applied, model.Command(cmd, value));
            }
        }

        [Test]
        public void LiveBoat_FullLoadChangesDraftAndRowingInertia()
        {
            var full = FishingBoat.AtBerth(IslandChart.Islet, Sloop, 9000);
            var sea = new SeaSampler(false);
            Assert.AreEqual(VesselStepResult.Grounded, full.Step(Wind(0), sea, depthAt:(x,z) => full.Draft));
            Assert.IsNull(IslandChart.MooredAt(full));
            Assert.AreEqual(VesselStepResult.Anchored, full.Step(Wind(1), sea, depthAt:(x,z) => full.Draft + .01));
            Assert.AreSame(IslandChart.Islet, IslandChart.MooredAt(full));
            var small = FishingBoat.AtBerth(IslandChart.Islet, Small);
            var light = FishingBoat.AtBerth(IslandChart.Islet, Sloop);
            foreach (var boat in new[] { small, light, full })
            {
                boat.AssignHelm(HelmSource.Player);
                boat.Command(HelmSource.Player, VesselCommand.WeighAnchor);
                Assert.AreEqual(VesselCommandResult.Applied, boat.Row(HelmSource.Player, .5, .5));
                Assert.AreEqual(VesselStepResult.Advanced, boat.Step(Wind(2,0), sea));
            }
            Assert.Greater(small.Speed, light.Speed);
            Assert.Greater(light.Speed, full.Speed);
            Assert.Greater(small.YawRate, light.YawRate);
            Assert.Greater(light.YawRate, full.YawRate);
        }

        [Test]
        public void LiveBoat_ShipTypeControlsBothFreightChecksAndTradeCandidate()
        {
            var cargo = new Dictionary<string,int> { ["sugar"] = 100 };
            var live = FishingBoat.AtBerth(IslandChart.Town, Sloop, 1800);
            var snapshot = live.ExportSnapshot();
            VesselLoading.CheckMass(cargo, 120, snapshot);
            VesselLoading.CheckMass(cargo, 120, null, Sloop);
            Assert.Throws<InvalidOperationException>(() => VesselLoading.CheckMass(cargo,40,snapshot,Small));
            Assert.Throws<InvalidOperationException>(() => VesselLoading.CheckMass(cargo,120,null));
            Assert.Throws<InvalidOperationException>(() => VesselLoading.CheckMass(cargo,120,snapshot,Small));
            Assert.Throws<InvalidOperationException>(() => VesselLoading.CheckMass(cargo,120,
                FishingBoat.AtBerth(IslandChart.Town, Sloop, 1782).ExportSnapshot()));
            Assert.Throws<InvalidOperationException>(() => VesselLoading.CheckMass(
                new Dictionary<string,int> { ["sugar"] = 121 },120,null,Sloop));
            Assert.Throws<InvalidOperationException>(() => VesselLoading.Describe("h",120,60,60,cargo,Sloop));
            var hold = VesselLoading.Describe("h",120,150,150,cargo,Sloop);
            Assert.AreEqual(9000, hold.MaxKilograms);
            var context = new TradeContext("court","owner",1,0,0,true,500,hold,MarketRulesV1.StartingPort(true));
            var quote = Market.PriceAt(context, TradeSide.Sell, "sugar", 1).Quote;
            Assert.AreEqual(TradeStatus.Ready, Market.Prepare(context, "trial", quote, out var post).Status);
            var loading = new VesselLoading(live,post,cargo,150,150);
            Assert.AreEqual(1782, loading.Snapshot.CargoMass);
            Assert.AreEqual(Sloop, loading.Snapshot.ShipTypeId);
            Assert.AreEqual(1800, live.CargoMass);
            Assert.AreEqual(100, cargo["sugar"]);
        }
    }
}
