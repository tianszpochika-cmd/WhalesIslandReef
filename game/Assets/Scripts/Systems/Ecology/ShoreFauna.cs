using System;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Ecology
{
    internal partial struct FaunaScan
    {
        private void IsletLife()
        {
            var site = IslandChart.Islet;
            if (!Near(site.CenterX, site.CenterZ, 88)) return;
            Turtle(site);
            Iguana(site);
            Macaws();
        }

        private void Turtle(IslandSite site)
        {
            // 仅礁心岛东滩。黎明与日落按日照渐变经过潮线，筑巢只是一种夜间提示。
            double day = Clamp01(frame.Daylight * 8);
            double a = Phase(15, 2800);
            double x = site.CenterX + site.RadiusX - 2.7 + day * (7 + 1.3 * Math.Cos(a));
            double z = site.CenterZ + (.5 + day) * Math.Sin(a);
            double heading = frame.Hour > 12 ? 270 : 90;
            bool alarm = Avoid(ref x, ref z, ref heading, 8);
            bool beach = IslandChart.ShoreAt(x, z) == site;
            if (beach)
            {
                bool nest = day == 0 && frame.WindSpeed < 10 && frame.Rain <= .5;
                var action = alarm ? AnimalAction.Flee : nest ? AnimalAction.Nest : AnimalAction.Shelter;
                Ground(AnimalKind.GreenTurtle, action, site, x, z, heading);
            }
            else
            {
                if (day == 1 && !alarm) heading = Facing(-1.3 * Math.Sin(a), 1.5 * Math.Cos(a));
                Water(AnimalKind.GreenTurtle, 0, alarm ? AnimalAction.Flee : AnimalAction.Forage,
                    x, z, heading, -.09, .5);
            }
        }

        private void Iguana(IslandSite site)
        {
            // 与已有林地共享位置锚点，不访问采集次数、果实余量或恢复时间。
            double phase = Phase(17, 1900);
            double x = ReefPatch.X - 4 + .85 * Math.Cos(phase);
            double z = ReefPatch.Z - 4 + .7 * Math.Sin(phase);
            double heading = Facing(-.85 * Math.Sin(phase), .7 * Math.Cos(phase));
            double distance = Math.Sqrt(Squared(x - source.X, z - source.Z));
            var action = frame.Daylight < .1 || frame.Rain > .5 ? AnimalAction.Shelter :
                frame.Daylight > .65 ? AnimalAction.Bask : AnimalAction.Forage;
            if (distance < 4)
            {
                action = AnimalAction.Alert;
                heading = Facing(source.X - x, source.Z - z);
            }
            if (distance < 2)
            {
                action = AnimalAction.Flee;
                heading += 180;
                x += (2 - distance) * Math.Sin(heading * Rad);
                z += (2 - distance) * Math.Cos(heading * Rad);
            }
            if (Avoid(ref x, ref z, ref heading, 6)) action = AnimalAction.Flee;
            Ground(AnimalKind.Iguana, action, site, x, z, heading);
        }

        private void Macaws()
        {
            // 晴朗白天从外海折返林地。指向真实果林位置，不触发 ParrotGrove 事件或采集。
            double flight = Clamp01(frame.Daylight * 5) * Clamp01(1 - 2 * frame.Rain) *
                            Clamp01((12 - frame.WindSpeed) / 4);
            for (int i = 0; i < 2; i++)
            {
                double a = Phase(18, 1600) - .06 * i;
                double span = flight * .5 * (1 - Math.Cos(a));
                double x = ReefPatch.X - 43 * span + (i == 0 ? -1 : 1);
                double z = ReefPatch.Z - 62 * span + i * .6;
                if (!Near(x, z, 4)) continue;
                double heading = Facing(43, 62);
                var action = flight == 0 ? AnimalAction.Perch :
                    Math.Sin(a) < 0 ? AnimalAction.Landward : AnimalAction.Return;
                if (action == AnimalAction.Return) heading += 180;
                if (Avoid(ref x, ref z, ref heading, 14)) action = AnimalAction.Flee;
                double y = ReefPatch.Y + 3 + 4 * span + .32 * Math.Sin(Phase(20 + i, 160)) * flight;
                if (Near(x, z)) output[count++] = new AnimalPose(AnimalKind.Macaw, i, action,
                    AnimalMedium.Air, x, y, z, heading);
            }
        }

        private void Crab()
        {
            var site = IslandChart.Village;
            if (!Near(site.CenterX, site.CenterZ, 30)) return;
            // 海湾村东南潮线上下移动。大潮或脚步接近时缩入壳中。
            double a = Phase(22, 1100);
            double x = site.CenterX + site.RadiusX * .48 + Math.Cos(a);
            double z = site.CenterZ - site.RadiusZ * .80 + .35 * Math.Sin(a) + 9 * frame.Tide;
            double heading = Facing(-Math.Sin(a), .35 * Math.Cos(a));
            bool hidden = Squared(source.X - x, source.Z - z) < 2.25 || frame.Tide > .018 ||
                source.Danger.Active(frame, 400) && Squared(source.Danger.X - x, source.Danger.Z - z) < 16;
            Ground(AnimalKind.HermitCrab, hidden ? AnimalAction.Shelter : AnimalAction.Forage, site, x, z, heading);
        }
    }
}
