using System;

namespace Whalebone.Systems.Navigation
{
    /// <summary>同一模型只以种子和整数时钟寻址天气。读档直接定位，无需重演历史。</summary>
    public sealed class WeatherClock
    {
        /// <summary>一物理秒的步数。渲染帧率不影响此值。</summary>
        public const int TicksPerSecond = 50;
        private const int SegmentTicks = 60 * TicksPerSecond;
        private const int TransitionSeconds = 18;
        private const int TransitionTicks = TransitionSeconds * TicksPerSecond;

        /// <summary>世界种子，重建时和 Tick 一起传入。</summary>
        public int Seed { get; }
        /// <summary>累计物理步数。</summary>
        public long Tick { get; private set; }

        /// <summary>模型由世界创建或读取入口确定，运行中不隐式切换。</summary>
        public WeatherModel Model { get; }

        /// <summary>保持旧调用与既有单港、三岛航线的时序。</summary>
        public WeatherClock(int seed, long tick = 0) : this(seed, tick, WeatherModel.Legacy) { }

        /// <summary>依据存档保存的模型、种子和步数创建或恢复。拒绝未知模型。</summary>
        public WeatherClock(int seed, long tick, WeatherModel model)
        {
            if (model != WeatherModel.Legacy && model != WeatherModel.Coastal)
                throw new ArgumentOutOfRangeException(nameof(model));
            Model = model;
            if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
            Seed = seed;
            Tick = tick;
        }

        /// <summary>每个物理步调用一次，或快速推进指定步数。暂停时不补偿经过的墙钟时间。</summary>
        public void Advance(int steps = 1, bool paused = false)
        {
            if (steps < 0) throw new ArgumentOutOfRangeException(nameof(steps));
            if (!paused) Tick = checked(Tick + steps);
        }

        /// <summary>只读当前天气。同一时刻多次查询不会消费随机数。</summary>
        public WeatherFrame Current => Sample(Tick);

        /// <summary>只读下一物理步，方便先验算运动，确认成功后再提交时钟。</summary>
        public WeatherFrame Next => Sample(checked(Tick + 1));

        private WeatherFrame Sample(long tick)
        {
            long index = tick / SegmentTicks;
            var a = Target(index);
            var b = Target(index + 1);
            double t = Math.Max(0, tick % SegmentTicks - (SegmentTicks - TransitionTicks))
                       / (double)TransitionTicks;
            double w = t * t * (3 - 2 * t);
            double derivative = 6 * t * (1 - t) / TransitionSeconds;
            // 仅改变沿岸版的云雾与能见度。原雨量、风速及其导数保持相同表达式和顺序。
            double visibility = a.visibility + w * (b.visibility - a.visibility);
            double cloud = 0, fog = 0;
            if (Model == WeatherModel.Coastal)
            {
                cloud = Mix(Cover(a.kind), Cover(b.kind), w);
                fog = Mix(a.kind == WeatherKind.Fog ? 1 : 0, b.kind == WeatherKind.Fog ? 1 : 0, w);
                // 雾中按对数能见距离过渡，避免最后一秒才突然遮蔽航道。平台区值与目标完全相同。
                if (fog > 0 && w > 0 && a.visibility != b.visibility)
                    visibility = Math.Exp(Mix(Math.Log(a.visibility), Math.Log(b.visibility), w));
            }
            // 偏角始终在主方向的 ±38° 内，最后再归一化，跨北向不会绕行一周。
            return new WeatherFrame(Seed, tick, w < .5 ? a.kind : b.kind,
                a.offset + w * (b.offset - a.offset),
                a.speed + w * (b.speed - a.speed), derivative * (b.speed - a.speed),
                visibility, a.rain + w * (b.rain - a.rain), Model, cloud, fog);
        }

        private static double Mix(double a, double b, double w) => a + w * (b - a);

        private static double Cover(WeatherKind kind) => kind switch
        {
            WeatherKind.Cloudy => .72,
            WeatherKind.Fog => .64,
            WeatherKind.Rain => 1,
            WeatherKind.Gale => .55,
            _ => 0
        };

        private (WeatherKind kind, int offset, double speed, double visibility, double rain) Target(long index)
        {
            // 由时段寻址，避免跨运行时随机数实现差异，保留大步跳时和即时恢复能力。
            uint n;
            unchecked
            {
                n = (uint)Seed ^ (uint)index * 2654435769u ^ (uint)(index >> 32);
                n = (n ^ (n >> 16)) * 2246822519u;
                n = (n ^ (n >> 13)) * 3266489917u;
                n ^= n >> 16;
            }
            int offset = (int)((n >> 8) % 77) - 38;
            // 只细分原来的晴段。保留首段可见性和既有风帆、补给、灭火触发窗口。
            if (Model == WeatherModel.Coastal && index > 0 && n % 3 == 0)
            {
                switch ((n / 3) % 8)
                {
                    case 6: return (WeatherKind.Fog, offset, 4, 135, 0);
                    case 2:
                    case 3:
                    case 7: return (WeatherKind.Cloudy, offset, 4, 7300, 0);
                }
            }
            switch (n % 3)
            {
                case 0: return (WeatherKind.Clear, offset, 4, 12000, 0);
                case 1: return (WeatherKind.Rain, offset, 8, 1800, 1);
                default: return (WeatherKind.Gale, offset, 14, 4200, .25);
            }
        }
    }
}
