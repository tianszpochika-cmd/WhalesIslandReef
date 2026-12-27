using System;
using System.IO;
internal static class Review
{
    public static int Main(string[] args)
    {
        if(!File.Exists(".review")) return 2;
        try
        {
            if(args[0]=="earn")new Earn().Run(int.Parse(args[1]));
            else if(args[0]=="boundary")new Boundaries().Run();
            else return 2;
            return 0;
        }
        catch(Exception e) { Console.WriteLine(e); return 1; }
    }
}

// The runner selects the reference before loading a save. Never derive pass values from the wallet.
internal static class RouteTarget
{
    private static readonly bool WeatherOnly=File.Exists(".weather-only");
    internal static int Voyages=>WeatherOnly?11:10;
    internal static int Through=>WeatherOnly?208:188;
    internal static int Sequence=>WeatherOnly?220:199;
    internal static int Age=>WeatherOnly?23:21;
    internal static int Before=>WeatherOnly?2862:2795;
    internal static int After=>WeatherOnly?84:17;
    internal static int Tick=>WeatherOnly?1367652:1243860;
    internal static int NextDay=>WeatherOnly?1420000:1300000;
}
