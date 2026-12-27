using System;
using NUnit.Framework;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Navigation.Tests
{
    /// <summary>只读物理量与真实船体指令，不写存档或角色。所有碰撞均从合法泊位出发。</summary>
    public sealed class FloodLoadTests
    {
        private const string Small = "small_fishing", Sloop = "sloop";
        private readonly SeaSampler flat = new SeaSampler(false);

        private static WeatherFrame Wind(int tick, int bearing = 90, double speed = 8) =>
            new WeatherFrame(0, tick, WeatherKind.Clear, bearing, speed, 0, 12000, 0);

        private static FishingBoat Start(string type, int cargo = 180)
        {
            var b = FishingBoat.AtBerth(IslandChart.Town, type, cargo);
            b.AssignHelm(HelmSource.Player);
            Assert.AreEqual(VesselCommandResult.Applied, b.Command(HelmSource.Player,VesselCommand.WeighAnchor));
            Assert.AreEqual(VesselCommandResult.Applied, b.Command(HelmSource.Player,VesselCommand.Sail,1));
            return b;
        }

        private void Run(FishingBoat b, int through)
        {
            for (int i = (int)b.LastTick + 1; i <= through; i++)
                if (b.Step(Wind(i), flat, (x,z,h) => IslandChart.CanOccupy(b.ShipTypeId,x,z,h)) != VesselStepResult.Advanced)
                    Assert.Fail("试验应保持顺风直航 " + i);
        }

        [TestCase(Small)]
        [TestCase(Sloop)]
        public void Flood_UsesSurveyRangeWithoutChangingCargoOrSnapshot(string type)
        {
            var b = Start(type);
            var d = HullDesign.Find(type);
            var survey = new HullSurvey(d,d.MaxHull,180);
            var plain = b.ExportSnapshot().ToFields();
            b.SetFloodLoad(survey.FloodLimitKg,1);
            Assert.AreEqual(survey.FloodLimitKg / d.WaterMassPerMetre + survey.Draft, b.Draft, 1e-12);
            Assert.AreEqual(180,b.CargoMass);
            var flooded = b.Draft;
            Assert.Throws<ArgumentOutOfRangeException>(() => b.SetFloodLoad(survey.FloodLimitKg + 1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => b.SetFloodLoad(-1, -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => b.SetFloodLoad(0, 2));
            Assert.IsFalse(b.SetCargoMass(181));
            Assert.AreEqual(flooded, b.Draft);
            Assert.AreEqual(180,b.CargoMass);
            CollectionAssert.AreEquivalent(plain,b.ExportSnapshot().ToFields());
            b.SetFloodLoad(0,-1);
            Assert.AreEqual(survey.Draft,b.Draft,1e-12);
            Assert.IsTrue(b.SetCargoMass(181));
            var trial = new FishingBoat(0,5,90,survey);
            Assert.Throws<InvalidOperationException>(() => trial.SetFloodLoad(1,0));
        }

        [TestCase(Small)]
        [TestCase(Sloop)]
        public void Flood_WetVesselAcceleratesAndTurnsMoreSlowlyAndReplaysWithExternalState(string type)
        {
            var dry = Start(type);
            var wet = Start(type);
            var d = HullDesign.Find(type);
            int water = new HullSurvey(d,d.MaxHull,180).FloodLimitKg / 2;
            wet.SetFloodLoad(water,1);
            Run(dry,2999);
            Run(wet,2999);
            Assert.Less(wet.Speed,dry.Speed);
            Assert.Greater(wet.Draft,dry.Draft);
            Assert.Less(wet.Height,dry.Height);
            Assert.AreEqual(0,wet.Roll,1e-9);
            var snap = wet.ExportSnapshot();
            var restored = FishingBoat.Restore(VesselSnapshot.FromFields(SaveJson.ParseDict(SaveJson.Stringify(snap.ToFields()))));
            Assert.AreEqual(dry.Draft,restored.Draft);
            restored.SetFloodLoad(water,1);
            Assert.AreEqual(wet.Draft,restored.Draft);
            var opposite = FishingBoat.Restore(snap);
            opposite.SetFloodLoad(water,-1);
            foreach(var boat in new[]{wet,dry,restored,opposite}) boat.Command(HelmSource.Player,VesselCommand.Rudder,.45);
            for(int i=3000;i<3030;i++)
            {
                var frame=Wind(i);
                foreach(var boat in new[]{wet,dry,restored,opposite})
                    Assert.AreEqual(VesselStepResult.Advanced,boat.Step(frame,flat));
                Assert.AreEqual(wet.Heading,restored.Heading,1e-10);
                Assert.AreEqual(wet.X,restored.X,1e-9);
                Assert.AreEqual(wet.Roll,restored.Roll,1e-9);
            }
            Assert.Less(wet.YawRate,dry.YawRate);
            Assert.Less(wet.YawRate,opposite.YawRate);
            Assert.AreEqual(type,restored.ShipTypeId);
            Assert.AreEqual(type==Small?21:22,restored.ExportSnapshot().ToFields().Count);
        }

        [TestCase(Small)]
        [TestCase(Sloop)]
        public void Flood_AdditionalDraftCanGroundAnAnchoredVesselButCannotCreateImpact(string type)
        {
            var boat = FishingBoat.AtBerth(IslandChart.Town,type,180);
            double depth = boat.Draft+.01;
            boat.SetFloodLoad(500, -1);
            Assert.AreEqual(VesselStepResult.Grounded,boat.Step(Wind(0),flat,depthAt:(x,z)=>depth));
            Assert.AreEqual(0,boat.ImpactMillimetresPerSecond);
            Assert.AreEqual(0,boat.ImpactSide);
            boat.SetFloodLoad(0,0);
            Assert.AreEqual(VesselStepResult.Anchored,boat.Step(Wind(1),flat,depthAt:(x,z)=>depth));
            Assert.IsFalse(boat.IsGrounded);
        }

        [TestCase(Small)]
        [TestCase(Sloop)]
        public void Flood_CurrentsUseRelativeWaterSpeedAndRollStaysInsideSaveBounds(string type)
        {
            var dry=Start(type);
            var wet=Start(type);
            var d=HullDesign.Find(type);
            int max=new HullSurvey(d,d.MaxHull,180).FloodLimitKg;
            wet.SetFloodLoad(max-1,-1);
            double peak=0;
            for(int i=0;i<6000;i++)
            {
                var frame=i<100?Wind(i,0,0):Wind(i,0,14);
                foreach(var b in new[]{dry,wet})
                {
                    b.Step(frame,flat,currentEast:.5,currentNorth:.25);
                    Assert.LessOrEqual(Math.Abs(b.Roll),30);
                }
                if(i==99)
                {
                    Assert.Greater(wet.Speed,0);
                    Assert.AreNotEqual(dry.Speed,wet.Speed);
                }
                if(i%250==0) Assert.DoesNotThrow(()=>FishingBoat.Restore(wet.ExportSnapshot()));
                peak=Math.Max(peak,Math.Abs(wet.Roll));
            }
            Assert.Greater(peak,0);
            Assert.IsTrue(wet.Draft>dry.Draft);
        }

        [TestCase(-1)]
        [TestCase(0)]
        [TestCase(1)]
        public void Impact_SeabedUsesOnlyMeasuredDepthAndMovingBoat(int side)
        {
            var b=Start(Small);
            Run(b,1000);
            double speed=b.Speed,z0=b.Z;
            double? Depth(double x,double z) => side*(z0-z)>.1 || side==0 ? b.Draft : 8;
            Assert.AreEqual(VesselStepResult.Grounded,b.Step(Wind(1001),flat,depthAt:Depth));
            Assert.AreEqual((int)Math.Round(speed*1000,MidpointRounding.AwayFromZero),b.ImpactMillimetresPerSecond);
            Assert.AreEqual(side,b.ImpactSide);
            Assert.AreEqual(0,b.Speed);
            Assert.AreEqual(VesselStepResult.Grounded,b.Step(Wind(1002),flat,depthAt:Depth));
            Assert.AreEqual(0,b.ImpactMillimetresPerSecond);
            Assert.AreEqual(0,b.ImpactSide);
            Assert.AreEqual(VesselStepResult.Advanced,b.Step(Wind(1003),flat));
            Assert.IsFalse(b.DepthKnown);
            Assert.AreEqual(0,b.ImpactMillimetresPerSecond);
        }

        [Test]
        public void Impact_StaticObstacleUsesGroundSpeedAndCannotRepeatUnderContinuedThrust()
        {
            var b=Start(Sloop);
            for(int i=0;i<=2500;i++)
                b.Step(Wind(i),flat,currentEast:1.5);
            double speed=b.Speed;
            Assert.Greater(speed,1.5);
            Assert.AreEqual(VesselStepResult.Blocked,b.Step(Wind(2501),flat,(x,z,h)=>false,currentEast:1.5));
            Assert.AreEqual((int)Math.Round(speed*1000,MidpointRounding.AwayFromZero),b.ImpactMillimetresPerSecond);
            Assert.AreEqual(0,b.ImpactSide);
            var restored=FishingBoat.Restore(b.ExportSnapshot());
            Assert.AreEqual(0,restored.ImpactMillimetresPerSecond);
            for(int i=2502;i<2550;i++)
            {
                Assert.AreEqual(VesselStepResult.Blocked,b.Step(Wind(i),flat,(x,z,h)=>false,currentEast:1.5));
                Assert.AreEqual(0,b.ImpactMillimetresPerSecond);
            }
        }

        [Test]
        public void Impact_ActualTownPierFromLoadedBoatAtGale()
        {
            var sea=new SeaSampler();
            var clock=new WeatherClock(68,0,WeatherModel.Coastal);
            var boat=FishingBoat.AtBerth(IslandChart.Town,Small,180);
            for(int i=0;i<33000;i++)
            {
                clock.Advance();
                if(boat.Step(clock.Current,sea,IslandChart.CanOccupy)!=VesselStepResult.Anchored)
                    Assert.Fail("静候期间意外移动");
            }
            boat.AssignHelm(HelmSource.Player);
            boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
            for(int i=0;i<295;i++)
            {
                boat.Command(HelmSource.Player,VesselCommand.Sail,Math.Min(1f,(float)boat.Sail+.02f*.65f));
                clock.Advance();
                var status=boat.Step(clock.Current,sea,IslandChart.CanOccupy);
                if(i!=294 && (status!=VesselStepResult.Advanced || boat.ImpactMillimetresPerSecond!=0))
                    Assert.Fail("非目标步出现接触");
                if(i==294)Assert.AreEqual(VesselStepResult.Blocked,status);
            }
            Assert.AreEqual(33295,clock.Tick);
            Assert.AreEqual(3810,boat.ImpactMillimetresPerSecond);
            Assert.AreEqual(1,boat.ImpactSide);
            Assert.AreEqual(12.20212,boat.X,.001);
            Assert.AreEqual(2.53305,boat.Z,.001);
            Assert.AreEqual(0,boat.Speed);
            Assert.AreEqual(VesselStepResult.OutOfSequence,boat.Step(clock.Current,sea,IslandChart.CanOccupy));
            Assert.AreEqual(0,boat.ImpactMillimetresPerSecond);
            Assert.AreEqual(0,boat.ImpactSide);
            Assert.AreEqual(VesselStepResult.InvalidEnvironment,boat.Step(clock.Next,null));
            Assert.AreEqual(0,boat.ImpactMillimetresPerSecond);
        }
    }
}
