using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

internal sealed partial class RefitBookChecks
{
    private void Lifecycle()
    {
        Setup("session");
        var supplies=SaveSystem.OpenSupplyHost(boat,Frame,()=>false);
        var at=supplies.NextDueTick;
        if(at<101 || at>120000)throw new Exception("unexpected first supply time "+at);
        while(clock.Tick<at-100) Step();
        var order=counter.ReviewRefit(TrialRefit.BilgePump,true);
        Check(order.Current && order.Available,"ready to fit near routine on-board consumption");
        var revision=GameState.Revision;
        while(clock.Tick<at) Step();
        var consumption=supplies.Advance();
        Check(clock.Tick<order.Expires && revision!=GameState.Revision,
            "clock="+clock.Tick+" issued="+order.Issued+" expiry="+order.Expires+" supply="+consumption.Status+" changed save during confirmation");
        Check(order.Available && order.Expires-clock.Tick==650 && !counter.RequiresReload,
            "quote remains available with 650 ticks by the initial UI rule");
        Check(!order.Current && !counter.RequiresReload &&
            !PayEnabled(order,clock.Tick), "updated work order invalidated immediately, disabled at 650 ticks remaining");
        var result=counter.AcceptRefit(order);
        Check(result==DeliveryResult.ReviewAgain && Player.Money==12000 && Rows()==0,
            "service rejected now-stale offer with "+result+" and no charge");
        var fresh=counter.ReviewRefit(TrialRefit.BilgePump,true);
        Check(fresh.Current && PayEnabled(fresh,clock.Tick) && fresh.Available&&fresh.Money==order.Money&&fresh.Charge==order.Charge,
            "fresh quote on that step has same terms");
        counter.CancelRefit();
        Check(counter.AcceptRefit(fresh)==DeliveryResult.ReviewAgain,"cancel stops resubmit");
        var first=counter.ReviewRefit(TrialRefit.BilgePump,true);
        var buy=counter.ReviewSloop();
        Check(buy.CanPay && counter.AcceptRefit(first)==DeliveryResult.ReviewAgain,"switch to delivery revokes work");
        var second=counter.ReviewRefit(TrialRefit.BilgePump,true);
        Check(counter.AcceptSloop(buy)==DeliveryResult.ReviewAgain,"switch to work revokes delivery");
        counter.ReviewRefit(TrialRefit.BilgePump,false);
        Check(counter.AcceptRefit(second)==DeliveryResult.ReviewAgain,"list preview revokes prior work");
        bool here=true;
        var remote=SaveSystem.OpenTradeHost(boat,Frame,()=>here ? Goods.Town : null);
        var onsite=remote.ReviewRefit(TrialRefit.BilgePump,true);
        here=false;
        Check(remote.AcceptRefit(onsite)==DeliveryResult.ReviewAgain && Rows()==0 && Player.Money==12000,
            "leaving town rejects pending offer");
        here=true;
        Check(remote.AcceptRefit(onsite)==DeliveryResult.ReviewAgain && Rows()==0,"return does not revive rejected offer");
        var identity=remote.ReviewRefit(TrialRefit.BilgePump,true);
        Check(counter.AcceptRefit(identity)==DeliveryResult.ReviewAgain,"another counter cannot accept a foreign offer");
        Check(remote.AcceptRefit(identity)==DeliveryResult.Applied && Rows()==1 && Player.Money==11964,
            "one accepted purchase changes wallet once");
        for (int i=0;i<10;i++) if (remote.AcceptRefit(identity)!=DeliveryResult.Unavailable)
            throw new Exception("resubmission applied");
        Check(Rows()==1 && Player.Money==11964,"ten old-host callbacks unchanged");
    }

    private void PeerSnapshot()
    {
        Setup("staleness");
        var original=SaveSystem.DbPath;
        var peer=Path.GetFullPath("peer.db");
        File.Copy(original,peer);
        var approval=counter.ReviewRefit(TrialRefit.BilgePump,true);
        SaveSystem.SaveVoyage(Frame());
        Check(SaveSystem.ChangedOnDisk()==false,"current save has matching revision");
        SaveSystem.DbPath=peer;
        var current=counter.ReviewRefit(TrialRefit.BilgePump,true);
        Check(current==null && counter.RequiresReload,"same registration and external revision detected");
        Check(counter.Read(null)==null && counter.ReviewRefit(TrialRefit.BilgePump,false)==null,
            "same counter reopen remains unavailable");
        SaveSystem.DbPath=original;
        Check(counter.Read(null)==null && counter.ReviewRefit(TrialRefit.BilgePump,false)==null && counter.RequiresReload,
            "old counter remains unavailable even after original snapshot restored");
        Reload();
        Check(counter.ReviewRefit(TrialRefit.BilgePump,false)?.Available==true,
            "freshly bound counter reopens successfully");
    }

    private void Day()
    {
        Setup("clock");
        while(clock.Tick<39999)Step();
        var option=counter.ReviewRefit(TrialRefit.BilgePump,true);
        Check(option.Available && option.Expires==40000 && option.Expires-clock.Tick==1,
            "refit expiry capped to one tick at 39999");
        for(int n=0;n<125;n++)Step();
        Check(counter.AcceptRefit(option)==DeliveryResult.Expired && Player.Money==12000 && Rows()==0,
            "delayed input crossing day rejects refit before UI redraw");
        var swap=counter.ReviewSloop();
        Check(swap.CanPay && swap.Expires==40874,"post-boundary exchange valid for 750 ticks");
        for(int n=0;n<761;n++)Step();
        Check(counter.AcceptSloop(swap)==DeliveryResult.Expired && Player.Money==12000 && Rows()==0,
            "delayed input beyond quote limit rejects delivery");
        var active=counter.ReviewRefit(TrialRefit.BilgePump,true);
        counter.CancelRefit();
        Check(counter.AcceptRefit(active)==DeliveryResult.ReviewAgain && Rows()==0,"close and reopen clear pending offer");
        Fit(TrialRefit.BilgePump,36);
        Check(counter.ReviewRefit(TrialRefit.BilgePump,false).Status==YardStatus.RefitUnavailable,
            "occupied slot has no second approval");
        var removal=counter.ReviewRefit(TrialRefit.None,true);
        Check(removal.Available && removal.Charge==0,"current fitting eligible for free removal");
        var exchange=counter.ReviewSloop();
        Check(exchange.CanPay && counter.AcceptRefit(removal)==DeliveryResult.ReviewAgain,
            "switch from removal to trade-in revokes free work");
        Check(counter.AcceptSloop(exchange)==DeliveryResult.Applied && Ship.Installed==TrialRefit.None &&
            Player.Money==9189,"old pump not transferred, price exact");
        Reload();
        var sail=counter.ReviewRefit(TrialRefit.Sailcloth,true);
        var rack=counter.ReviewRefit(TrialRefit.CargoRacks,true);
        Check(sail.Available && rack.Available && counter.AcceptRefit(sail)==DeliveryResult.ReviewAgain,
            "switching sloop trial cannot pay for previous option");
        Check(counter.AcceptRefit(rack)==DeliveryResult.Applied && Ship.Installed==TrialRefit.CargoRacks &&
            Player.Money==8829,"correct sloop item committed");
        Reload();
        Check(counter.ReviewRefit(TrialRefit.Sailcloth,false).Status==YardStatus.RefitUnavailable,
            "occupied slot prevents replacement before removal");
    }

    private void ExchangeClock()
    {
        Setup("exchange_timer");
        var supplies=SaveSystem.OpenSupplyHost(boat,Frame,()=>false);
        var at=supplies.NextDueTick;
        while(clock.Tick<at-100) Step();
        var purchase=counter.ReviewSloop();
        Check(purchase.Current && purchase.CanPay,"trade-in initially available");
        var revision=GameState.Revision;
        while(clock.Tick<at) Step();
        var consumption=supplies.Advance();
        Check(purchase.Expires-clock.Tick==650 && revision!=GameState.Revision && purchase.CanPay,
            "trade-in terms stale after "+consumption.Status+" at "+clock.Tick+", 650 ticks left");
        Check(!purchase.Current && !counter.RequiresReload && !PayEnabled(purchase,clock.Tick),
            "updated delivery invalidated immediately, disabled at 650 ticks remaining");
        Check(counter.AcceptSloop(purchase)==DeliveryResult.ReviewAgain && Player.Money==12000 &&
            Ship.ShipTypeId=="small_fishing","delivery also blocked without charge");
    }

    // Projection of countdown inputs only. Focus, click timing and actual UI updates are Unity checks.
    static bool PayEnabled(RefitOffer offer,long now)=>offer.Current && offer.Available && now<offer.Expires;
    static bool PayEnabled(DeliveryOffer offer,long now)=>offer.Current && offer.CanPay && now<offer.Expires;

    private void Concurrent(bool shipOrder)
    {
        string name=shipOrder ? "peer_delivery" : "peer_work";
        Setup(name);
        string baseFile=SaveSystem.DbPath;
        string other=Path.GetFullPath(name+"_previous.db");
        File.Copy(baseFile,other);
        SaveSystem.SaveVoyage(Frame());
        RefitOffer job=shipOrder?null:counter.ReviewRefit(TrialRefit.BilgePump,true);
        DeliveryOffer ship=shipOrder?counter.ReviewSloop():null;
        Check(shipOrder?PayEnabled(ship,clock.Tick):PayEnabled(job,clock.Tick),"current before external change "+name);
        SaveSystem.DbPath=other;
        byte[] before=File.ReadAllBytes(other);
        var result=shipOrder?counter.AcceptSloop(ship):counter.AcceptRefit(job);
        Check(result==DeliveryResult.ReviewAgain && counter.RequiresReload,"external change requires reload "+name);
        Check(Player.Money==12000 && Ship.Installed==TrialRefit.None && Ship.ShipTypeId=="small_fishing" &&
            before.SequenceEqual(File.ReadAllBytes(other)),"closed old world did not overwrite peer "+name);
        SaveSystem.DbPath=baseFile;
    }

}
