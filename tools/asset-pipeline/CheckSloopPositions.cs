using System;
using System.IO;
using System.Globalization;
using System.Reflection;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;

/// <summary>用独立导航/存档程序集对甲板路径进行 JSON 读回，不打开玩家档。</summary>
public static class CheckSloopPositions
{
    static readonly Type Snapshot=typeof(VoyageSnapshot);
    static readonly Type Codec=Snapshot.Assembly.GetType("Whalebone.Systems.Save.SaveJson",true);
    static readonly MethodInfo ToFields=Snapshot.GetMethod("ToFields",BindingFlags.Instance|BindingFlags.NonPublic);
    static readonly MethodInfo FromFields=Snapshot.GetMethod("FromFields",BindingFlags.Static|BindingFlags.NonPublic);
    static readonly MethodInfo Stringify=Codec.GetMethod("Stringify",new[]{typeof(object)});
    static readonly MethodInfo Parse=Codec.GetMethod("Parse",new[]{typeof(string)});
    static VoyageSnapshot Roundtrip(VoyageSnapshot original)
    {
        object data=ToFields.Invoke(original,null);
        string json=(string)Stringify.Invoke(null,new[]{data});
        var parsed=Parse.Invoke(null,new object[]{json});
        var again=(VoyageSnapshot)FromFields.Invoke(null,new[]{parsed});
        if(again.Boat.ShipTypeId!="sloop" || again.Mode!=original.Mode ||
            again.BerthId!=original.BerthId || again.ShoreId!=original.ShoreId ||
            Math.Abs(again.X-original.X)>1e-6 || Math.Abs(again.Y-original.Y)>1e-6 ||
            Math.Abs(again.Z-original.Z)>1e-6 || Math.Abs(again.Yaw-original.Yaw)>1e-6)
            throw new InvalidDataException("Location mismatch");
        return again;
    }

    public static void Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        using var log=File.CreateText(Path.Combine(args[0],"sloop-snapshots.csv"));
        log.WriteLine("island,shore,deck,helm,fore_aft_extent,rejected_invalid");
        foreach(var site in new[]{IslandChart.Town,IslandChart.Village,IslandChart.Islet})
        {
            var boat=FishingBoat.AtBerth(site,"sloop");
            int shore=0,deck=0,extent=0,bad=0;
            var v=boat.ExportSnapshot();
            foreach(var line in File.ReadLines(Path.Combine(args[0],"walk.csv")))
            {
                if(line.StartsWith("crew,"))continue;
                var fields=line.Split(',');
                if(fields[7]!="True")throw new InvalidDataException("Walk failed");
                double x=double.Parse(fields[3]),y=double.Parse(fields[4]),z=double.Parse(fields[5]);
                if(fields[6]=="shore")
                {
                    x+=boat.X;y+=boat.Height;z+=boat.Z;
                    shore++;
                }
                else deck++;
                var read=Roundtrip(new VoyageSnapshot(68,0,v,fields[6],x,y,z,37));
                if(read.BerthId!=site.Id || (read.Mode=="shore" && read.ShoreId!=site.Id))
                    throw new InvalidDataException("Wrong harbour");
            }
            foreach(double x in new[]{-6.62,-5.92,5.31,6.38})
            {
                Roundtrip(new VoyageSnapshot(68,0,v,"deck",x,1.20,.39,90));
                extent++;
            }
            foreach(double x in new[]{-7.1,7.1})
            {
                try{Roundtrip(new VoyageSnapshot(68,0,v,"deck",x,1.20,0,90));}
                catch(ArgumentOutOfRangeException){bad++;}
            }
            if(bad!=2)throw new InvalidDataException("Bounds regression");
            boat.AssignHelm(HelmSource.Player);
            var held=Roundtrip(new VoyageSnapshot(68,0,boat.ExportSnapshot(),"helm",-4.8,1.2,0,90));
            if(held.BerthId!=site.Id)throw new InvalidDataException("Helm");
            log.WriteLine($"{site.Id},{shore},{deck},1,{extent},{bad}");
            Console.WriteLine($"{site.Id} shore={shore} deck={deck} helm=1 extent={extent} rejected={bad}");
        }
    }
}
