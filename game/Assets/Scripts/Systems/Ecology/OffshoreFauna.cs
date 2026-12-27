using System;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Ecology
{
    internal partial struct FaunaScan
    {
        private void Whales()
        {
            // 以贸易镇和海湾村的中部外海为往返走廊。三头鲸有稳定的前后间距，路线不追随视点。
            double cx = (IslandChart.Town.CenterX + IslandChart.Village.CenterX) * .5;
            double cz = IslandChart.Islet.CenterZ * .5;
            const double a = 225, b = 55;
            if (Math.Abs(source.X - cx) > radius + a || Math.Abs(source.Z - cz) > radius + b) return;
            double phase = Phase(1, 36000);
            for (int i = 0; i < 3; i++)
            {
                double angle = phase - i * .25;
                double x = cx + a * Math.Cos(angle), z = cz + b * Math.Sin(angle);
                if (!Near(x, z)) continue;
                double arc = Phase(2 + i, 680);
                double breath = Math.Sin(arc);
                Water(AnimalKind.Humpback, i, breath > .8 ? AnimalAction.Surface : AnimalAction.Migrate,
                    x, z, Facing(-a * Math.Sin(angle), b * Math.Cos(angle)), -1.18 + 1.25 * breath, 5, 9 * Math.Cos(arc));
            }
        }

        private void Dolphins()
        {
            if (!source.Underway || !Near(source.BoatX, source.BoatZ, source.Sloop ? 14 : 12)) return;
            var coast = IslandChart.Nearest(source.BoatX, source.BoatZ);
            double edge = Math.Max(coast.RadiusX, coast.RadiusZ) + 14;
            if (Squared(source.BoatX - coast.CenterX, source.BoatZ - coast.CenterZ) <= edge * edge) return;
            double s = Math.Sin(source.Heading * Rad), c = Math.Cos(source.Heading * Rad);
            for (int i = 0; i < 2; i++)
            {
                double phase = Phase(8 + i, 230);
                double along = (source.Sloop ? 9.5 : 2.6) + Math.Min(2, source.Speed * .4) + Math.Cos(phase);
                double side = (i == 0 ? -1 : 1) * ((source.Sloop ? 4.9 : 3.4) + .55 * Math.Sin(phase));
                double x = source.BoatX + along * s + side * c;
                double z = source.BoatZ + along * c - side * s;
                double heading = source.Heading;
                bool alarm = Avoid(ref x, ref z, ref heading, 14);
                // 单桅船的危险回避位移也要保留船舷净空。海豚摆尾包络球半径不超过 1.40 米。
                double dx = x - source.BoatX, dz = z - source.BoatZ;
                double squared = Squared(dx, dz);
                if (source.Sloop)
                {
                    double minimum = source.VesselRadius + 1.55;
                    if (squared < minimum * minimum)
                    {
                        if (squared <= 1e-12) continue;
                        double factor = minimum / Math.Sqrt(squared);
                        x = source.BoatX + dx * factor;
                        z = source.BoatZ + dz * factor;
                    }
                }
                else if (squared < 2.7 * 2.7) continue;
                Water(AnimalKind.Bottlenose, i, alarm ? AnimalAction.Flee : AnimalAction.Escort,
                    x, z, heading, alarm ? -.6 : -.18 + .59 * Math.Sin(phase), 1.25,
                    alarm ? -8 : 17 * Math.Cos(phase));
            }
        }

        private void Shark()
        {
            double cx = IslandChart.Islet.CenterX + 58, cz = IslandChart.Islet.CenterZ - 48;
            const int lifetime = 1500;
            if (!Near(cx, cz, 52)) return;
            double phase = Phase(11, 1500);
            double x = cx + 10 * Math.Cos(phase), z = cz + 8 * Math.Sin(phase);
            double heading = Facing(-10 * Math.Sin(phase), 8 * Math.Cos(phase));
            var action = AnimalAction.Patrol;
            var blood = source.Blood;
            if (blood.Active(frame, lifetime) && Squared(blood.X - cx, blood.Z - cz) <= 42 * 42 &&
                IslandChart.ShoreAt(blood.X, blood.Z) == null)
            {
                // 用首次观测时的巡游位置计算接近路线，避免重新进入时重新开始。最后十秒离开线索。
                double initial = Turn * Cycle(11, 1500, blood.Tick);
                double startX = cx + 10 * Math.Cos(initial), startZ = cz + 8 * Math.Sin(initial);
                double dx = blood.X - startX, dz = blood.Z - startZ;
                double age = frame.Tick - blood.Tick;
                double distance = Math.Sqrt(Squared(dx, dz));
                double progress = Clamp01(age * 3 / (WeatherClock.TicksPerSecond * Math.Max(distance, 1)));
                double blend = Clamp01((lifetime - age) / 500);
                double trackX = startX + progress * (dx + .85 * Math.Cos(phase));
                double trackZ = startZ + progress * (dz + .85 * Math.Sin(phase));
                x += (trackX - x) * blend;
                z += (trackZ - z) * blend;
                if (blend < 1) action = AnimalAction.Return;
                else if (progress >= 1)
                {
                    action = AnimalAction.Investigate;
                    heading = Facing(-Math.Sin(phase), Math.Cos(phase));
                }
                else
                {
                    action = AnimalAction.Approach;
                    heading = Facing(dx, dz);
                }
            }
            if (Avoid(ref x, ref z, ref heading, 20)) action = AnimalAction.Flee;
            Water(AnimalKind.ReefShark, 0, action, x, z, heading, -.22 + .04 * Math.Sin(phase), 1.2);
        }

        private void Manta()
        {
            double cx = IslandChart.Village.CenterX - 57, cz = IslandChart.Village.CenterZ - 28;
            if (!Near(cx, cz, 18)) return;
            double a = Phase(12, 1800), x = cx + 12 * Math.Cos(a), z = cz + 8 * Math.Sin(a);
            double heading = Facing(-12 * Math.Sin(a), 8 * Math.Cos(a));
            double jump = Cycle(13, 650, frame.Tick) * 650 / WeatherClock.TicksPerSecond;
            bool leap = jump < .85 && frame.WindSpeed < 10 && frame.Daylight > .1;
            var action = leap ? AnimalAction.Leap : AnimalAction.Forage;
            if (Avoid(ref x, ref z, ref heading, 18)) action = AnimalAction.Flee;
            double lift = action == AnimalAction.Leap ? -.3 + 4.905 * jump * (.85 - jump) : -.3;
            Water(AnimalKind.Manta, 0, action, x, z, heading, lift, 1,
                action == AnimalAction.Leap ? 26 * (.85 - 2 * jump) : 0);
        }
    }
}
