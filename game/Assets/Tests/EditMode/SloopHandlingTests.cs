using System;
using NUnit.Framework;
using Whalebone.Systems.Navigation;

namespace Navigation.Tests
{
    /// <summary>按现有键盘映射的离散人力指令。只在独立船体上测试，不能给玩家或船员额外推力。</summary>
    public sealed class SloopHandlingTests
    {
        [TestCase(0, -1)]
        [TestCase(0, 1)]
        [TestCase(9000, -1)]
        [TestCase(9000, 1)]
        public void Handling_SternSweepCanTurnAfterClearingPier(int cargo, int direction)
        {
            var boat = FishingBoat.AtBerth(IslandChart.Town,"sloop",cargo);
            var water = new SeaSampler(false);
            boat.AssignHelm(HelmSource.Player);
            int tick = 0;
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(HelmSource.Player,VesselCommand.WeighAnchor));
            while (boat.X < 35 && tick < 20000) Move(1, 0);
            Assert.GreaterOrEqual(boat.X,35);
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(HelmSource.Player,VesselCommand.DropAnchor));
            Assert.AreEqual(VesselCommandResult.Applied, boat.Command(HelmSource.Player,VesselCommand.WeighAnchor));
            double start = boat.X;
            int turnTicks = 0;
            while (Math.Abs(boat.Heading-90) < 89 && turnTicks < 5000)
            {
                Move(0,direction);
                ++turnTicks;
                if (turnTicks == 1500) boat = FishingBoat.Restore(boat.ExportSnapshot());
            }
            Assert.Greater(turnTicks,3500);
            Assert.Less(turnTicks,5000);
            Assert.GreaterOrEqual((boat.Heading-90)*direction,89);
            Assert.AreEqual(start, boat.X,1e-9);
            Assert.Less(Math.Abs(boat.YawRate),2);
            Assert.AreEqual(VesselCommandResult.Applied,boat.Command(HelmSource.Player,VesselCommand.DropAnchor));
            Assert.AreEqual(0,boat.YawRate);

            void Move(int drive, int turn)
            {
                if(boat.Row(HelmSource.Player,drive,turn)!=VesselCommandResult.Applied)
                    Assert.Fail("人力动作被拒绝");
                var wind = new WeatherFrame(0, ++tick, WeatherKind.Clear, 90, 8, 0, 12000, 0);
                if(boat.Step(wind,water)!=VesselStepResult.Advanced)
                    Assert.Fail("离岸或船艉转向失败");
            }
        }

        [Test]
        public void Handling_ShiftTurnRespectsAuthorityStoresAndSharedEffort()
        {
            double Change(double drive, double turn, double effort)
            {
                var vessel = FishingBoat.AtBerth(IslandChart.Village,"sloop");
                Assert.AreEqual(VesselCommandResult.Unauthorized,vessel.Row(HelmSource.Player,drive,turn,effort));
                vessel.AssignHelm(HelmSource.Player);
                Assert.AreEqual(VesselCommandResult.Anchored,vessel.Row(HelmSource.Player,drive,turn,effort));
                vessel.Command(HelmSource.Player,VesselCommand.WeighAnchor);
                vessel.Command(HelmSource.Player,VesselCommand.Sail,.20);
                Assert.AreEqual(VesselCommandResult.LowerSailFirst,vessel.Row(HelmSource.Player,drive,turn,effort));
                vessel.Command(HelmSource.Player,VesselCommand.Sail,0);
                Assert.AreEqual(VesselCommandResult.Applied,vessel.Row(HelmSource.Player,drive,turn,effort));
                vessel.Step(new WeatherFrame(0,0,WeatherKind.Clear,90,8,0,12000,0),new SeaSampler(false));
                return vessel.YawRate;
            }
            double full = Change(0,1,1);
            Assert.Greater(full,0);
            Assert.AreEqual(full*.5,Change(1,1,1),1e-10);
            Assert.AreEqual(full*.55,Change(0,1,.55),1e-10);
            Assert.AreEqual(0,Change(0,1,0));
            Assert.AreEqual(-full,Change(0,-1,1),1e-10);
        }
    }
}
