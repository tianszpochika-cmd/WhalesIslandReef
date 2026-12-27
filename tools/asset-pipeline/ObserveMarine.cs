using System;
using System.Globalization;
using System.IO;
using Whalebone.Systems.Ecology;
using Whalebone.Systems.Navigation;

/// <summary>对独立副本中现成的 FaunaField 做只读采样。不会重建动物路线。</summary>
public static class ObserveMarine
{
    public static void Main()
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        var sea=new SeaSampler();
        var results=new AnimalPose[FaunaField.Capacity];
        using var file=File.CreateText("report/poses.csv");
        file.WriteLine("kind,track,tick,action,length,x,y,z,heading,pitch,surface_offset,stroke_phase");
        int Sample(AnimalKind kind, WeatherFrame frame,double x,double z,FishingBoat boat=null)
        {
            var view=new FaunaView(frame,sea,x,z,boat);
            int count=FaunaField.Sample(in view,results);
            int seen=0;
            for(int i=0;i<count;i++)
            {
                var a=results[i];
                if(a.Kind!=kind || !a.Y.HasValue)continue;
                file.WriteLine($"{a.Kind},{a.Track},{frame.Tick},{a.Action},{a.Length:R},{a.X:R},{a.Y.Value:R},{a.Z:R},{a.Heading:R},{a.Pitch:R},{a.SurfaceOffset:R},{a.StrokePhase:R}");
                seen++;
            }
            return seen;
        }
        int whales=0,dolphins=0,sharks=0;
        for(int tick=0;tick<36000;tick+=100)
        {
            var clock=new WeatherClock(68,tick,WeatherModel.Coastal);
            if(Sample(AnimalKind.Humpback,clock.Current,550,220)==0)continue;
            for(int i=1;i<=4800;i++)
            {
                clock.Advance();
                whales+=Sample(AnimalKind.Humpback,clock.Current,550,220);
            }
            break;
        }
        var time=new WeatherClock(68,3000,WeatherModel.Coastal);
        var boat=new FishingBoat(220,190,time.Current.WindBearing);
        boat.Command(HelmSource.Player,VesselCommand.WeighAnchor);
        boat.Command(HelmSource.Player,VesselCommand.Sail,1);
        for(int i=0;i<3000;i++)
        {
            var frame=time.Current;
            boat.Step(frame,sea);
            dolphins+=Sample(AnimalKind.Bottlenose,frame,boat.X,boat.Z,boat);
            sharks+=Sample(AnimalKind.ReefShark,frame,313,393.55);
            time.Advance();
        }
        Console.WriteLine($"Marine observations: {whales} whales, {dolphins} dolphins, {sharks} sharks");
        if(whales==0 || dolphins==0 || sharks==0)throw new InvalidOperationException("Missing observations");
    }
}
