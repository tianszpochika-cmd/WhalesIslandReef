using System.Text.Json;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Economy;

// Independent arithmetic replay. Only C# navigation and the immutable checkpoints are read.
// No scene, wall-clock measurement, Unity API, saves or input generation.
internal static class HelmReplay
{
    static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidDataException(reason);
    }

    static FishingBoat Boat(JsonElement raw)
    {
        var fields = new Dictionary<string, object>();
        foreach (var p in raw.EnumerateObject())
        {
            fields[p.Name] = p.Value.ValueKind switch
            {
                JsonValueKind.True or JsonValueKind.False => p.Value.GetBoolean(),
                JsonValueKind.Number when p.Value.TryGetInt64(out var n) => n,
                JsonValueKind.Number => p.Value.GetDouble(),
                _ => throw new InvalidDataException("Unexpected vessel field type")
            };
        }
        return FishingBoat.Restore(VesselSnapshot.FromFields(fields));
    }

    static void Command(FishingBoat ship, VesselCommand cmd, double value = 0)
    {
        var result = ship.Command(HelmSource.Player,cmd,value);
        Require(result is VesselCommandResult.Applied or VesselCommandResult.AlreadySet, "Command refused");
    }

    static double Distance(FishingBoat boat, double x, double z)
        => Math.Sqrt(Math.Pow(boat.X - x, 2) + Math.Pow(boat.Z - z, 2));
    static double HeadingError(FishingBoat boat, double angle) => Math.Abs((boat.Heading - angle + 540) % 360 - 180);

    static object Run(JsonElement raw, string[][] inputs, Dictionary<long,string[]> route, bool resume)
    {
        var origin = raw.GetProperty(resume ? "ocean" : "prior");
        var ocean = Boat(raw.GetProperty("ocean"));
        var target = Boat(raw.GetProperty("final"));
        FishingBoat boat;
        if (origin.ValueKind == JsonValueKind.Null)
        {
            var site = IslandChart.Town;
            boat = new FishingBoat((float)site.BerthX, (float)site.BerthZ, 90);
            Require(boat.SetCargoMass(180), "Initial cargo");
        }
        else boat = Boat(origin);
        boat.AssignHelm(HelmSource.Player);
        var sea = new SeaSampler();
        var clock = new WeatherClock(68, Math.Max(0, boat.LastTick), WeatherModel.Coastal);
        void Advance()
        {
            var step = boat.Step(clock.Next, sea, IslandChart.CanOccupy);
            Require(step is VesselStepResult.Anchored or VesselStepResult.Advanced, $"Step {clock.Next.Tick} {step}");
            clock.Advance();
        }

        long first = long.Parse(inputs[0][1]), end = long.Parse(inputs[^1][1]);
        Require(first < ocean.LastTick && ocean.LastTick < end && target.LastTick >= end, "Snapshot outside route");
        if (!resume)
        {
            Require(boat.IsAnchored && clock.Tick < first, "Expected earlier anchored checkpoint");
            while (clock.Tick < first - 1) Advance();
        }
        double distance = 0, heading = 0, speed = 0;
        int samples = 0, steps = 0;
        void Compare()
        {
            var next = clock.Next;
            if (!route.TryGetValue(next.Tick, out var sample)) return;
            samples++;
            distance = Math.Max(distance, Distance(boat, double.Parse(sample[2]), double.Parse(sample[3])));
            heading = Math.Max(heading, HeadingError(boat, double.Parse(sample[4])));
            speed = Math.Max(speed, Math.Abs(boat.Speed - double.Parse(sample[5])));
            Require(boat.CargoMass == double.Parse(sample[7]) && Math.Abs(boat.Draft - double.Parse(sample[8])) < .00001,
                    "Mass or draft drift");
            Require(next.Kind.ToString() == sample[9] && Math.Abs(next.WindSpeed-double.Parse(sample[10])) < 1e-6,
                    "Weather drift");
        }

        foreach (var input in inputs)
        {
            long tick = long.Parse(input[1]);
            if (resume && tick <= ocean.LastTick) continue;
            Require(tick == clock.Tick + 1, "Missing command");
            Compare();
            if (bool.Parse(input[3])) Command(boat,VesselCommand.WeighAnchor);
            Command(boat,VesselCommand.Sail,double.Parse(input[5]));
            Command(boat,VesselCommand.Rudder,double.Parse(input[6]));
            if (bool.Parse(input[7]))
                Require(boat.Row(HelmSource.Player,double.Parse(input[8]),double.Parse(input[9])) ==
                        VesselCommandResult.Applied, "Row refused");
            if (bool.Parse(input[4])) Command(boat,VesselCommand.DropAnchor);
            Advance();
            steps++;
            if (tick == ocean.LastTick)
                Require(Distance(boat,ocean.X,ocean.Z) < .01 && HeadingError(boat,ocean.Heading) < .05,
                        "Ocean checkpoint drift");
        }
        Compare();
        var siteId = IslandChart.MooredAt(boat)?.Id;
        var finalMetres = Distance(boat, target.X, target.Z);
        Require(samples > 1 && siteId != null && siteId == IslandChart.MooredAt(target)?.Id &&
                distance < .01 && heading < .05 && speed < .01 && finalMetres < .01,
                $"Route drift m={distance:R} deg={heading:R} speed={speed:R} final={finalMetres:R}");
        return new { steps, samples, siteId, maxMetres = distance, maxDegrees = heading,
                     maxMetresPerSecond = speed, finalMetres };
    }

    static object Prices(JsonElement root)
    {
        // Price bands depend on continuous wind, visibility and rainfall at both quote and commit.
        var terms = root.GetProperty("terms").GetString();
        Require(terms is "trade-v1" or "trade-weather-v1", "Unknown price version");
        var expected = new[] {10000, 11200, 11200, 10400};
        var seen = new List<int>();
        foreach (var trade in root.GetProperty("prices").EnumerateArray())
        {
            var issued = new MarketWeather(68, trade[0].GetInt64(), WeatherModel.Coastal);
            var posted = new MarketWeather(68, trade[1].GetInt64(), WeatherModel.Coastal);
            if (terms == MarketWeather.Source)
                Require(issued.SameBand(posted) && posted.BasisPoints == expected[seen.Count],
                        "Observed price weather differs from the fixed route");
            seen.Add(posted.BasisPoints);
        }
        return new { terms, observedBasisPoints = seen };
    }

    public static int Main(string[] args)
    {
        try { Verify(args); return 0; }
        catch (Exception e) when (e is InvalidDataException or FormatException or ArgumentException or JsonException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    static void Verify(string[] args)
    {
        using var source = JsonDocument.Parse(File.ReadAllText(args[0]));
        var inputs = File.ReadLines(args[1]).Skip(1).Select(x => x.Split(',')).ToArray();
        var route = File.ReadLines(args[2]).Skip(1).Select(x => x.Split(',')).ToDictionary(x => long.Parse(x[0]));
        var whole = Run(source.RootElement, inputs, route, false);
        var fromSave = Run(source.RootElement, inputs, route, true);
        var weather = Prices(source.RootElement);
        Console.WriteLine(JsonSerializer.Serialize(new {whole, fromSave, weather}));
    }
}
