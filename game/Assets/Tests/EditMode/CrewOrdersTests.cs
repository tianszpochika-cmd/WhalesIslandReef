using System;
using NUnit.Framework;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Navigation;

namespace Navigation.Tests
{
    public sealed class CrewOrdersTests
    {
        private readonly string[] empty = Array.Empty<string>();
        private FishingBoat boat;
        private CrewMember sailor;
        private CrewOrders orders;
        private bool authorized;

        [SetUp]
        public void Begin()
        {
            boat = new FishingBoat(0, 3.45, 90);
            sailor = CrewMember.Create("crew_a", "Old sailor");
            authorized = true;
            orders = new CrewOrders(boat, sailor, () => authorized);
        }

        [Test]
        public void CrewOrders_DeckIsIndependentOfHelm()
        {
            Assert.AreEqual(OrderOutcome.Applied, orders.Issue(1, "trim_sail", new[] { "main", "50" }));
            Assert.AreEqual(.5, boat.Sail);
            Assert.AreEqual(HelmSource.Player, boat.Helm);
            Assert.AreEqual(OrderOutcome.Applied, orders.Issue(2, "weigh_anchor", empty));
            Assert.IsFalse(boat.IsAnchored);
            Assert.AreEqual(OrderOutcome.ShipReport, orders.Issue(3, "report", new[] { "ship" }));
            Assert.AreEqual(OrderOutcome.WeatherReport, orders.Issue(4, "report", new[] { "weather" }));
            Assert.AreEqual(OrderOutcome.Applied, orders.Issue(5, "drop_anchor", empty));
            Assert.AreEqual(OrderOutcome.AlreadySet, orders.Issue(6, "drop_anchor", empty));
            Assert.IsTrue(boat.IsAnchored);
        }

        [Test]
        public void CrewOrders_OnlyDelegatedHelmMaySteer()
        {
            Assert.AreEqual(OrderOutcome.NoHelmsman, orders.Issue(1, "steer", new[] { "1" }));
            Assert.AreEqual(OrderOutcome.Applied, orders.HandOver(2, true));
            Assert.AreEqual(OrderOutcome.Anchored, orders.Issue(3, "steer", new[] { "1" }));
            Assert.AreEqual(OrderOutcome.Applied, orders.Issue(4, "weigh_anchor", empty));
            Assert.AreEqual(OrderOutcome.Applied, orders.Issue(5, "steer", new[] { "-0.75" }));
            Assert.AreEqual(-.75, boat.Rudder);
            Assert.AreEqual(VesselCommandResult.Unauthorized, boat.Command(HelmSource.Player, VesselCommand.Rudder, 1));
            Assert.AreEqual(OrderOutcome.Applied, orders.HandOver(6, false));
            Assert.AreEqual(0, boat.Rudder);
            Assert.AreEqual(HelmSource.Player, boat.Helm);
        }

        [Test]
        public void CrewOrders_CommandsGuardArgumentsAndReplay()
        {
            Assert.AreEqual(OrderOutcome.None, orders.Issue(1, "none", empty));
            Assert.AreEqual(OrderOutcome.UnknownAction, orders.Issue(2, "pay_gold", empty));
            Assert.AreEqual(OrderOutcome.InvalidArgument, orders.Issue(3, "weigh_anchor", new[] { "1" }));
            Assert.AreEqual(OrderOutcome.Duplicate, orders.Issue(3, "weigh_anchor", empty));
            Assert.AreEqual(OrderOutcome.Duplicate, orders.Issue(2, "trim_sail", new[] { "main", "50" }));
            Assert.AreEqual(OrderOutcome.InvalidArgument, orders.Issue(4, "trim_sail", new[] { "main", "101" }));
            Assert.AreEqual(OrderOutcome.InvalidArgument, orders.Issue(5, "trim_sail", new[] { "fore", "50" }));
            Assert.AreEqual(OrderOutcome.InvalidArgument, orders.Issue(6, "report", empty));
            Assert.AreEqual(OrderOutcome.InvalidArgument, CrewOrders.RejectInput("trim_sail",
                new[] { "main", new string('0', 80) + "100" }));
            Assert.AreEqual(OrderOutcome.Applied, orders.HandOver(7, true));
            Assert.AreEqual(OrderOutcome.InvalidArgument, orders.Issue(8, "steer", new[] { "NaN" }));
            Assert.AreEqual(OrderOutcome.InvalidArgument, orders.Issue(9, "steer", new[] { "-1.001" }));
            Assert.AreEqual(0, boat.Rudder);
            Assert.AreEqual(0, boat.Sail);
            Assert.IsTrue(boat.IsAnchored);
        }

        [Test]
        public void CrewOrders_RejectUnauthorizedOrExhausted()
        {
            authorized = false;
            Assert.AreEqual(OrderOutcome.Unauthorized, orders.HandOver(1, true));
            Assert.AreEqual(OrderOutcome.Unauthorized, orders.Issue(2, "weigh_anchor", empty));
            authorized = true;
            sailor.Stats.TickDaily(moraleDelta: 0, fatigueDelta: 85);
            Assert.AreEqual(OrderOutcome.TooTired, orders.Issue(3, "weigh_anchor", empty));
            Assert.IsTrue(boat.IsAnchored);
        }

        [Test]
        public void CrewOrders_RestoreDoesNotGrantAuthority()
        {
            boat.AssignHelm(HelmSource.None);
            var restored = FishingBoat.Restore(boat.ExportSnapshot());
            var active = new CrewOrders(restored, sailor, () => authorized);
            Assert.AreEqual(OrderOutcome.Unauthorized, active.HandOver(1, true));
            Assert.AreEqual(OrderOutcome.NoHelmsman, active.Issue(2, "steer", new[] { "1" }));
            Assert.AreEqual(HelmSource.None, restored.Helm);
        }
    }
}
