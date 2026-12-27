using System;
using System.IO;
using NUnit.Framework;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Factions;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

namespace Save.Tests
{
#if !UNITY_5_3_OR_NEWER
    [NonParallelizable]
#endif
    public sealed class PortWarrantTests
    {
        private string directory,file,port;
        private FishingBoat boat;
        private WeatherClock clock;
        private SaveSystem.SavedTradeHost host;
        private SaveSystem.SavedPassageLog ledger;
        private Market market;
        private readonly SeaSampler water=new SeaSampler();
        private static IslandSite Town=>IslandChart.Town;
        private static PlayerState Captain=>GameState.CurrentPlayer;
        private static ShipState Ship=>GameState.CurrentShip;
        private static MaritimePower Local=>MaritimePower.Anchor;

        [SetUp]
        public void SetUp()
        {
            directory=Path.GetFullPath(Path.Combine(Path.GetTempPath(),"wir-warrant-"+Guid.NewGuid().ToString("N")));
            file=Path.Combine(directory,"save.db");
            SaveSystem.DbPath = file;
            SaveSystem.LegacyDbPath = null;
            Assert.AreEqual(file, SaveSystem.ResolveDbPath());
            Assert.IsFalse(File.Exists(file));
            GameState.Reset();
            SaveSystem.NewGame(new NewGameParams{CaptainName="行商"});
        }

        [TearDown]
        public void TearDown()
        {
            GameState.Reset();
            SaveSystem.DbPath=SaveSystem.LegacyDbPath=null;
            if (Directory.Exists(directory)) Directory.Delete(directory,true);
        }

        private void Sql(string text)
        {
            using var db=new SqliteDb(file);
            db.Execute(text);
        }

        private VoyageSnapshot Pose()=>new VoyageSnapshot(68,clock.Tick,boat.ExportSnapshot(),"shore",
            Town.LandingX,Town.LandingY,Town.LandingZ,10);

        private void Open(long tick=9995)
        {
            port=Goods.Town;
            var resume=GameState.Voyage;
            clock=new WeatherClock(68,resume?.Tick??tick,Ship.Climate);
            boat=resume==null?FishingBoat.AtBerth(Town,Ship.ShipTypeId):FishingBoat.Restore(resume.Boat);
            if (resume==null) Assert.AreEqual(VesselStepResult.Anchored,boat.Step(clock.Current,water));
            host=SaveSystem.OpenTradeHost(boat,Pose,()=>port);
            ledger=SaveSystem.OpenPassageLog(boat,Pose);
            market=new Market(host);
            if (resume==null) Assert.AreEqual(PassageStatus.Registered,ledger.Observe());
        }

        private void Reload()
        {
            GameState.Reset();
            var preview=SaveSystem.Preview();
            Assert.AreEqual(SaveStatus.Ready,preview.Status);
            Assert.IsTrue(SaveSystem.LoadCurrent(preview));
            Open();
        }

        private void To(long tick)
        {
            while (clock.Tick<tick)
            {
                boat.Step(clock.Next,water);
                clock.Advance();
            }
        }

        private TradeQuote Deal(string id,string item,int count,TradeSide side=TradeSide.Buy)
        {
            var price=market.Quote(side,item,count);
            Assert.AreEqual(TradeStatus.Ready,price.Status,item);
            Assert.AreEqual(TradeStatus.Applied,market.Execute(id,price.Quote).Status,id);
            Assert.AreEqual(TradeStatus.Replay,market.Execute(id,price.Quote).Status);
            return price.Quote;
        }

        [Test]
        public void Flags_MiddayChangeInvalidatesPriorExport()
        {
            Open();
            var old=market.Quote(TradeSide.Buy,"tobacco",1).Quote;
            Assert.NotNull(old);
            To(10000);
            Assert.AreEqual(TradeStatus.Stale,market.Execute("expired",old).Status);
            Assert.AreEqual(TradeStatus.Embargo,market.Quote(TradeSide.Buy,"tobacco",1).Status);
            Assert.AreEqual(TradeStatus.Embargo,market.Quote(TradeSide.Sell,"tobacco",1).Status);
            Assert.AreEqual(TradeStatus.Ready,market.Quote(TradeSide.Buy,"sugar",1).Status);
            Assert.IsNull(host.ReviewContraband());
            Assert.AreEqual(500,Captain.Money);
        }

        [Test]
        public void Flags_StoredWarrantAndTaxRecomputeFromSupply()
        {
            Open();
            Deal("load","timber",4);
            To(10000);
            var film=host.Read(null);
            var tariff=market.Quote(TradeSide.Buy,"sugar",5).Quote;
            Assert.IsNull(tariff.Warrant);
            var supply=Deal("supply","timber",2,TradeSide.Sell);
            Assert.IsTrue(supply.Warrant.War);
            Assert.AreEqual(4,SaveSystem.Standing(Local));
            Assert.AreEqual(-1,SaveSystem.Standing(MaritimePower.Gull));
            Deal("more","timber",2,TradeSide.Sell);
            Assert.AreEqual(4,SaveSystem.Standing(Local));
            var revised=Deal("benefit","sugar",5);
            Assert.AreEqual(100,revised.Warrant.RebateBps);
            Assert.AreEqual((revised.Gross*400+9999)/10000,revised.Tax);
            Assert.AreEqual(500,film.Port.TariffBps);
            int money=Captain.Money;
            Reload();
            Assert.AreEqual(4,SaveSystem.Standing(Local));
            Assert.AreEqual(4,Captain.Reputation["ensign_v1_1"]);
            Assert.AreEqual(money,Captain.Money);
            Assert.AreEqual(TradeStatus.Replay,market.Execute("supply",supply).Status);
            Assert.AreEqual(4,SaveSystem.Standing(Local));
            Assert.AreEqual(90,boat.CargoMass);
        }

        private CustomsOffer Loaded()
        {
            Open();
            Deal("leaf","tobacco",2);
            To(10000);
            var offer=host.ReviewContraband();
            Assert.NotNull(offer);
            return offer;
        }

        [Test]
        public void Flags_SeizureReleasesByTimeAndRecordsFineSeparately()
        {
            var offer=Loaded();
            var cash=Captain.Money;
            Assert.IsTrue(offer.Quote.Seized);
            Assert.AreEqual(6,offer.Quote.Fine);
            Assert.AreEqual(TradeStatus.Applied,host.ConfirmContraband(offer));
            Assert.AreEqual(TradeStatus.Invalid,host.ConfirmContraband(offer));
            Assert.AreEqual(1,Ship.Cargo["tobacco"]);
            Assert.AreEqual(9,boat.CargoMass);
            Assert.AreEqual(cash-6,Captain.Money);
            Assert.AreEqual(-6,SaveSystem.Standing(Local));
            Assert.AreEqual(TradeStatus.Detained,market.Quote(TradeSide.Buy,"sugar",1).Status);
            Assert.AreEqual(TradeStatus.Ready,market.Quote(TradeSide.Repair,"hull",1).Status);
            var current=ledger.Read().Current;
            Assert.AreEqual(6,current.Fines);
            Assert.AreEqual(1,current.SeizedUnits);
            Assert.AreEqual(0,current.Sales);
            Reload();
            To(11499);
            Assert.IsTrue(host.Read(null).Warrant.Detained);
            To(11500);
            Assert.IsFalse(host.Read(null).Warrant.Detained);
            Assert.AreEqual(TradeStatus.Ready,market.Quote(TradeSide.Buy,"sugar",1).Status);
            To(15000);
            Assert.IsTrue(host.Read(null).Warrant.Wanted);
            Assert.IsTrue(host.Read(null).Warrant.Inspection);
            To(28000);
            Assert.IsFalse(host.Read(null).Warrant.Wanted);
            Assert.IsFalse(host.Read(null).Warrant.Inspection);
            SaveSystem.SaveVoyage(Pose());
            Reload();
            Assert.AreEqual(1,ledger.Read().Current.SeizedUnits);
            Assert.AreEqual(cash-6,Captain.Money);
        }

        [Test]
        public void Flags_WatchBoundaryDoesNotSilentlyChangeConsent()
        {
            Loaded();
            To(14999);
            var order=host.ReviewContraband();
            int cash=Captain.Money;
            To(15000);
            Assert.AreEqual(TradeStatus.Stale,host.ConfirmContraband(order));
            Assert.AreEqual(cash,Captain.Money);
            Assert.AreEqual(18,boat.CargoMass);
            var next=host.ReviewContraband();
            Assert.IsFalse(next.Quote.Seized);
            Assert.Greater(next.Quote.Delta,0);
            Assert.AreEqual(TradeStatus.Applied,host.ConfirmContraband(next));
            Reload();
            Assert.AreEqual(-2,SaveSystem.Standing(Local));
            Assert.AreEqual(cash+next.Quote.Delta,Captain.Money);
            Assert.AreEqual(0,ledger.Read().Current.Fines);
        }

        [Test]
        public void Flags_CancelExpiredRemoteAndReplayCannotPost()
        {
            var order=Loaded();
            host.CancelContraband();
            Assert.AreEqual(TradeStatus.Invalid,host.ConfirmContraband(order));
            order=host.ReviewContraband();
            To(order.Quote.Expires);
            Assert.AreEqual(TradeStatus.Expired,host.ConfirmContraband(order));
            order=host.ReviewContraband();
            port=null;
            Assert.AreEqual(TradeStatus.Stale,host.ConfirmContraband(order));
            Assert.IsNull(host.ReviewContraband());
            Assert.AreEqual(0,SaveSystem.Standing(Local));
            Assert.AreEqual(18,boat.CargoMass);
        }

        [Test]
        public void Flags_FailedPostDoesNotAffectCargoOrStanding()
        {
            var order=Loaded();
            Sql("CREATE TRIGGER reject_before BEFORE INSERT ON asset_postings WHEN NEW.kind='trade-covert-v1' BEGIN SELECT RAISE(ABORT,'test'); END");
            var backup=File.ReadAllBytes(file);
            Assert.AreEqual(TradeStatus.SaveFailed,host.ConfirmContraband(order));
            CollectionAssert.AreEqual(backup,File.ReadAllBytes(file));
            Assert.AreEqual(2,Ship.Cargo["tobacco"]);
            Assert.AreEqual(0,SaveSystem.Standing(Local));
            Sql("DROP TRIGGER reject_before");
            Assert.AreEqual(TradeStatus.Applied,host.ConfirmContraband(order));
            Assert.AreEqual(-6,SaveSystem.Standing(Local));
        }

        [Test]
        public void Flags_LegacyNamesSurviveAndExternalEditsAreRejected()
        {
            Sql("UPDATE players SET reputation_json='{\"england\":-14,\"local_old\":9}'");
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            var order=Loaded();
            Assert.AreEqual(TradeStatus.Applied,host.ConfirmContraband(order));
            Reload();
            Assert.AreEqual(-14,Captain.Reputation["england"]);
            Assert.AreEqual(9,Captain.Reputation["local_old"]);
            Captain.Reputation["ensign_v1_1"]=55;
            Assert.Throws<InvalidOperationException>(()=>SaveSystem.SaveVoyage(Pose()));
            Reload();
            Assert.AreEqual(-6,SaveSystem.Standing(Local));
        }

        [Test]
        public void Flags_RejectsCorruptReputation()
        {
            var order=Loaded();
            Assert.AreEqual(TradeStatus.Applied,host.ConfirmContraband(order));
            Sql("UPDATE players SET reputation_json=json_set(reputation_json,'$.ensign_v1_1',60)");
            Assert.AreEqual(SaveStatus.Corrupt,SaveSystem.Preview().Status);
        }

        [Test]
        public void Flags_RejectsMissingPolicyEvidence()
        {
            var order=Loaded();
            Assert.AreEqual(TradeStatus.Applied,host.ConfirmContraband(order));
            Sql("UPDATE asset_postings SET kind='trade-weather-v1' WHERE kind='trade-covert-v1'");
            Assert.AreEqual(SaveStatus.Corrupt,SaveSystem.Preview().Status);
        }

        [Test]
        public void Flags_FourAuthoritiesObserveOneClock()
        {
            Open();
            var home=SaveSystem.Signals(Goods.Town,10000);
            var away=SaveSystem.Signals(Goods.Village,10000);
            Assert.AreEqual(MaritimePower.Anchor,home.Authority);
            Assert.AreEqual(away.Authority,home.Other);
            Assert.AreEqual(15000,home.ChangeAt);
            Assert.IsTrue(home.Banned("tobacco"));
            Assert.IsTrue(away.Banned("dye"));
            Assert.IsFalse(SaveSystem.Signals(Goods.Town,40000).War);
            Assert.AreEqual(MaritimePower.Sun,SaveSystem.Signals(Goods.Town,130000).Authority);
            Assert.AreEqual(MaritimePower.Star,SaveSystem.Signals(Goods.Village,130000).Authority);
            Assert.IsNull(SaveSystem.Signals(IslandChart.Islet.Id,10000));
        }

        [Test]
        public void Flags_IgnoreLegacyCollisionUntilFirstGovernedOrder()
        {
            Sql("UPDATE players SET reputation_json='{\"ensign_v1_1\":22}'");
            GameState.Reset();
            Assert.IsTrue(SaveSystem.Load());
            Open(10011);
            Assert.AreEqual(22,Captain.Reputation["ensign_v1_1"]);
            var quote=market.Quote(TradeSide.Buy,"timber",1).Quote;
            Assert.AreEqual(TradeStatus.Stale,market.Execute("overlap",quote).Status);
            Assert.AreEqual(500,Captain.Money);
            Reload();
            Assert.AreEqual(22,Captain.Reputation["ensign_v1_1"]);
            Assert.AreEqual(0,SaveSystem.Standing(Local));
        }

        [Test]
        public void Flags_OffshoreCannotReceiveStanding()
        {
            Open(10010);
            var deck=SaveSystem.OpenTradeHost(boat,()=>new VoyageSnapshot(68,clock.Tick,
                boat.ExportSnapshot(),"deck",0,.518,0,0),()=>Goods.Town);
            var offered=new Market(deck).Quote(TradeSide.Buy,"timber",1);
            Assert.AreEqual(TradeStatus.Unavailable,offered.Status);
            Assert.IsNull(deck.ReviewContraband());
            Assert.AreEqual(500,Captain.Money);
        }

        [Test]
        public void Flags_NormalTradeStillReplaysAfterFirstWarrant()
        {
            Open(10011);
            Deal("mast","timber",1);
            var q=Deal("sweets","sugar",1);
            Assert.IsNull(q.Warrant);
            Reload();
            Assert.AreEqual(TradeStatus.Replay,market.Execute("sweets",q).Status);
            Assert.AreEqual(54,boat.CargoMass);
        }

        [Test]
        public void Flags_NoOldPriceBypassAfterFirstWarrant()
        {
            Open(10011);
            var prior=host.Read(null);
            var replay=new AssetReplay(500,prior.Hold);
            var book=MarketBook.Empty();
            var q=Deal("mast","timber",1);
            replay.ReplayTrade(book,Captain.Id,"mast",Goods.Town,q.Side,q.ItemId,1,q.Revision,
                q.Issued,q.Issued,q.Gross,q.Tax,q.Delta,68,Ship.Climate,true);
            var context=new TradeContext(Captain.Id,Captain.Id,book.Revision,clock.Tick,book.Day,true,
                Captain.Money,host.Read(null).Hold,book.Town).ObserveWeather(68,Ship.Climate);
            var old=Market.PriceAt(context,TradeSide.Buy,"tobacco",1).Quote;
            Assert.NotNull(old);
            Assert.Throws<InvalidOperationException>(()=>replay.ReplayTrade(book,Captain.Id,"evade",
                Goods.Town,old.Side,old.ItemId,1,old.Revision,clock.Tick,clock.Tick,old.Gross,old.Tax,
                old.Delta,68,Ship.Climate));
            Assert.AreEqual(1,book.Count);
        }
    }
}
