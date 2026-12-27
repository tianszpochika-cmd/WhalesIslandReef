using System;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Ecology
{
    /// <summary>按世界种子、物理步和现场观测直接定位活动个体。无进程级群落、计时器或领取记录。</summary>
    public static class FaunaField
    {
        /// <summary>三鲸、两豚、两鸟和五个单体。调用方可为每个观察者复用一个缓冲区。</summary>
        public const int Capacity = 12;

        /// <summary>仅结果前缀有效。禁用或离场时返回零，由调用方隐藏上一批实例。</summary>
        public static int Sample(in FaunaView view, AnimalPose[] result, bool enabled = true)
        {
            if (!enabled) return 0;
            if (view.Sea == null) throw new ArgumentException("尚未构造动物观察输入", nameof(view));
            if (result == null || result.Length < Capacity)
                throw new ArgumentException("需要完整动物观察缓冲区", nameof(result));
            // 先用三岛航区外包围框排除离场情况，避免生成动物、调用海床或计算波浪。
            if (view.X < IslandChart.Town.CenterX - 160 || view.X > IslandChart.Village.CenterX + 200 ||
                view.Z < IslandChart.Town.CenterZ - 160 || view.Z > IslandChart.Islet.CenterZ + 180) return 0;
            var scan = new FaunaScan(view, result);
            return scan.Observe();
        }
    }

    internal partial struct FaunaScan
    {
        private const double Turn = 2 * Math.PI;
        private const double Rad = Math.PI / 180;
        private readonly FaunaView source;
        private readonly WeatherFrame frame;
        private readonly AnimalPose[] output;
        private readonly double radius;
        private int count;

        internal FaunaScan(in FaunaView view, AnimalPose[] result)
        {
            source = view;
            frame = view.Weather;
            radius = Math.Min(100, frame.Visibility * .5);
            output = result;
            count = 0;
        }

        internal int Observe()
        {
            Whales();
            Dolphins();
            Shark();
            Manta();
            IsletLife();
            Crab();
            return count;
        }

        private static double Squared(double x, double z) => x * x + z * z;
        private static double Facing(double x, double z) => Math.Atan2(x, z) / Rad;
        private static double Clamp01(double n) => Math.Max(0, Math.Min(1, n));

        // 在整数域先取模。长航、跳时或重开时无需逐帧补算，不消耗共享随机数。
        private double Cycle(int channel, int period, long tick)
        {
            uint offset;
            unchecked { offset = (uint)frame.Seed * 2654435761u + (uint)channel * 2246822519u; }
            return (tick % period + offset % period) % period / (double)period;
        }

        private double Phase(int channel, int period) => Turn * Cycle(channel, period, frame.Tick);
        private bool Near(double x, double z, double reach = 0)
            => Squared(source.X - x, source.Z - z) <= (radius + reach) * (radius + reach);

        // 危险只改变本次姿态。线索过期后直接恢复同一时钟下的正常路线。
        private bool Avoid(ref double x, ref double z, ref double heading, double range)
        {
            var cue = source.Danger;
            if (!cue.Active(frame, 400)) return false;
            double dx = x - cue.X, dz = z - cue.Z;
            double distance = Math.Sqrt(Squared(dx, dz));
            if (distance >= range) return false;
            double age = frame.Tick - cue.Tick;
            double weight = Clamp01(age / 60) * Clamp01((400 - age) / 120);
            heading = distance > .001 ? Facing(dx, dz) : 90;
            double escape = Math.Min(5, range * .3) * (1 - distance / range) * weight;
            x += Math.Sin(heading * Rad) * escape;
            z += Math.Cos(heading * Rad) * escape;
            return true;
        }

        private void Water(AnimalKind kind, int member, AnimalAction action, double x, double z,
            double heading, double lift, double clearance, double pitch = 0)
        {
            if (!Near(x, z) || IslandChart.ShoreAt(x, z) != null) return;
            var sea = source.Sea.Sample(x, z, frame, meanDepth: source.DepthAt?.Invoke(x, z));
            if (sea.IsFallback || sea.Depth.HasValue && sea.Depth.Value < clearance) return;
            // 大浪时降低跃出水面的机会。没有海床数据只允许水面表现，不能推断深水通航。
            if ((action == AnimalAction.Leap || action == AnimalAction.Escort) &&
                (frame.WindSpeed >= 12 || Math.Abs(sea.VerticalSpeed) >= .19))
            {
                action = AnimalAction.Dive;
                lift = -.65;
                pitch = -8;
            }
            if (source.HasVessel && kind != AnimalKind.Bottlenose &&
                !ClearVessel(kind, member, x, z, sea, ref action, ref lift, ref pitch)) return;
            int period = kind switch
            {
                AnimalKind.Humpback => 140,
                AnimalKind.Bottlenose => 35,
                AnimalKind.ReefShark => 46,
                _ => 90
            };
            double stroke = Cycle(40 + (int)kind * 3 + member, period, frame.Tick);
            output[count++] = new AnimalPose(kind, member, action, AnimalMedium.Water,
                x, sea.Height + lift, z, heading, sea.Depth.HasValue, lift, stroke, pitch);
        }

        // 只改变垂向姿态，航线、相位、船体与摄像机均不改。半径包住所有摆尾及俯仰姿态，
        // 接近船体前沿一段额外距离平滑下潜，在整个重叠区保持躯干水平。
        private bool ClearVessel(AnimalKind kind, int member, double x, double z, SeaSample sea,
            ref AnimalAction action, ref double lift, ref double pitch)
        {
            // 水平包络半径、纵向半长、背部上界、腹部下界、安全下潜深度、过渡带。单位米。
            // 鲸和鲨取自模型摆尾包络，九米鲸等比缩放。蝠鲼和海龟暂用保守试验包络。
            double scale = kind == AnimalKind.Humpback && member == 2 ? 9.0 / 11 : 1;
            (double radius, double half, double top, double bottom, double target, double transition) shape =
                kind switch
                {
                    AnimalKind.Humpback => (6.60, 5.51, 1.59, 1.65, 3.10, 18),
                    AnimalKind.ReefShark => (1.42, 1.21, .48, .30, 1.60, 10),
                    AnimalKind.Manta => (2.90, 1.45, .60, .60, 1.85, 12),
                    AnimalKind.GreenTurtle => (.80, .52, .32, .32, 1.35, 6),
                    _ => throw new ArgumentOutOfRangeException(nameof(kind))
                };
            // 读取本帧实船的含护舷包络，锚泊与航行使用同一规则。
            double contact = source.VesselRadius + shape.radius * scale;
            double reach = contact + shape.transition;
            double squared = Squared(x - source.BoatX, z - source.BoatZ);
            if (squared >= reach * reach) return true;
            double t = Clamp01((reach - Math.Sqrt(squared)) / shape.transition);
            double weight = t * t * (3 - 2 * t);
            double highest = source.KeelFloor - .60 - shape.top * scale - sea.Height;
            double target = Math.Min(-shape.target * scale, highest);
            pitch *= 1 - weight;
            lift += (target - lift) * weight;

            // 仅在有实测海床时校验下界。水层不足时不显示穿透海床或船底的个体。
            // 未知深度不产生海床值，保留 DepthKnown=false，垂向偏移只用于表现。
            if (sea.Depth.HasValue)
            {
                double below = shape.bottom + shape.half * Math.Abs(Math.Sin(pitch * Rad));
                double lowest = -sea.Depth.Value + below * scale + .12;
                if (squared <= contact * contact && lowest > highest) return false;
                lift = Math.Max(lift, lowest);
            }
            action = AnimalAction.Dive;
            return true;
        }

        private void Ground(AnimalKind kind, AnimalAction action, IslandSite site, double x, double z, double heading)
        {
            if (Near(x, z) && IslandChart.ShoreAt(x, z) == site)
                output[count++] = new AnimalPose(kind, 0, action, AnimalMedium.Ground, x, null, z, heading);
        }
    }
}
