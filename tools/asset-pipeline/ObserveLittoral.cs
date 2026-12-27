using System;
using System.IO;
using System.Globalization;
using Whalebone.Systems.Ecology;
using Whalebone.Systems.Navigation;

public static class ObserveLittoral
{
    public static void Main()
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        var sea=new SeaSampler();
        var a=new AnimalPose[FaunaField.Capacity];
        using var writer=File.CreateText("report/poses.csv");
        writer.WriteLine("species,track,tick,action,medium,length,x,y,z,heading,pitch,surface,phase");
        void Sample(long tick,double x,double z,AnimalKind k,bool alarm=false)
        {
            var now=new WeatherClock(68,tick,WeatherModel.Coastal).Current;
            var scan=new FaunaView(now,sea,x,z,danger:alarm?new AnimalCue(now,x,z):default);
            int n=FaunaField.Sample(in scan,a);
            for(int i=0;i<n;i++)
            {
                var p=a[i];
                if(p.Kind!=k)continue;
                writer.WriteLine($"{k},{p.Track},{tick},{p.Action},{p.Medium},{p.Length:R},{p.X:R},{p.Y:R},{p.Z:R},{p.Heading:R},{p.Pitch:R},{p.SurfaceOffset:R},{p.StrokePhase:R}");
            }
        }
        for(int tick=0;tick<60000;tick+=233)
        {
            Sample(tick,266,442,AnimalKind.GreenTurtle);
            Sample(tick,593,287.55,AnimalKind.Manta);
            Sample(tick,230,410,AnimalKind.Macaw);
            Sample(tick,264,444,AnimalKind.Iguana);
            Sample(tick,662,285,AnimalKind.HermitCrab);
        }
        for(int tick=600;tick<1500;tick++)
        {
            Sample(tick,266,442,AnimalKind.GreenTurtle);
            Sample(tick,593,287.55,AnimalKind.Manta);
            Sample(tick,230,410,AnimalKind.Macaw);
            Sample(tick,264,444,AnimalKind.Iguana);
            Sample(tick,662,285,AnimalKind.HermitCrab);
        }
        for(int tick=43200;tick<43500;tick++)
        {
            Sample(tick,266,442,AnimalKind.GreenTurtle);
            Sample(tick,255,446,AnimalKind.Macaw);
            Sample(tick,252,442,AnimalKind.Iguana);
            Sample(tick,663,289,AnimalKind.HermitCrab,true);
        }
        for(int t=4500;t<5300;t+=25)
        {
            Sample(t,255,442,AnimalKind.Iguana);
            Sample(t,275,442,AnimalKind.GreenTurtle,true);
            Sample(t,593,287.55,AnimalKind.Manta,true);
            Sample(t,255,446,AnimalKind.Macaw,true);
        }
    }
}
