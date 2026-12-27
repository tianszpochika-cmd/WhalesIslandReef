using System;
using System.IO;
using System.Linq;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

// Independent runtime worker. Launch only under interop.py on copied laboratory fixtures.
internal static class Interop
{
    static void Require(bool ok,string test)
    {
        if (!ok) throw new InvalidDataException(test);
    }

    static void Read(string name,bool paid)
    {
        SaveSystem.DbPath=Path.GetFullPath(name);
        var page=SaveSystem.Preview();
        Require(page.Status==SaveStatus.Ready && SaveSystem.LoadCurrent(page),"Cannot load "+name);
        var site=GameState.Voyage;
        var boat=FishingBoat.Restore(site.Boat);
        var report=SaveSystem.OpenPassageLog(boat,()=>site).Read();
        Require(GameState.CurrentPlayer.Money==(paid?RouteTarget.After:RouteTarget.Before) &&
                boat.ShipTypeId==(paid?"sloop":"small_fishing") && site.Tick==RouteTarget.Tick &&
                report?.Closed.Count==RouteTarget.Voyages && report.Closed.All(c=>c.Payment!=null && c.YardSpend==0) &&
                report.Current.YardSpend==(paid?2778:0),"Ledger mismatch "+name);
    }

    static void Resave(string name,bool paid)
    {
        Read(name,paid);
        SaveSystem.Save();
        Read(name,paid);
    }

    static void Exchange()
    {
        Read("purchase.db",false);
        var site=GameState.Voyage;
        var host=SaveSystem.OpenTradeHost(FishingBoat.Restore(site.Boat),()=>site,()=>Goods.Town);
        var offer=host.ReviewSloop();
        Require(offer?.CanPay==true && offer.Price.Due==2778 &&
                host.AcceptSloop(offer)==DeliveryResult.Applied,"Cross-runtime delivery failed");
        Read("purchase.db",true);
    }

    static void Reject(string file)
    {
        var original=File.ReadAllBytes(file);
        SaveSystem.DbPath=Path.GetFullPath(file);
        var page=SaveSystem.Preview();
        Require(page.Status==SaveStatus.Corrupt && !SaveSystem.LoadCurrent(page) &&
                original.SequenceEqual(File.ReadAllBytes(file)), "Invalid evidence accepted or changed "+file);
    }

    public static int Main(string[] args)
    {
        if (!File.Exists(".review") || args.Length!=1) return 2;
        SaveSystem.LegacyDbPath=null;
        try
        {
            switch (args[0])
            {
                case "write":
                    Resave("before.db",false);
                    Resave("after.db",true);
                    Exchange();
                    Console.WriteLine("PASS two cross-runtime saves, delivery and all cold reads");
                    break;
                case "read":
                    Read("before.db",false);
                    Read("after.db",true);
                    Read("purchase.db",true);
                    Console.WriteLine("PASS all three files returned to originating runtime");
                    break;
                case "reject":
                    var files=Directory.GetFiles(".","bad-*.db");
                    Require(files.Length>=9,"Missing controls");
                    foreach (var file in files) Reject(file);
                    Console.WriteLine("PASS rejected "+files.Length+" copied negative controls unchanged");
                    break;
                default: return 2;
            }
            return 0;
        }
        catch(Exception e) { Console.Error.WriteLine(e.Message); return 1; }
    }
}
