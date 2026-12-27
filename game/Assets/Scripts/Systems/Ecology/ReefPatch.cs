using System;

namespace Whalebone.Systems.Ecology
{
    /// <summary>礁心岛采集点的余量和恢复。采集系统只写来源，容器与消费由生存系统处理。</summary>
    internal sealed class ReefPatch
    {
        internal const int Spring = 24, Grove = 12, Brush = 12, Delay = 100;
        internal const double X = 255.899994, Y = .628132, Z = 446.399994;
        internal const double Radius = .8, Height = .25;
        internal int Water { get; private set; } = Spring;
        internal int Fruit { get; private set; } = Grove;
        internal int Wood { get; private set; } = Brush;
        internal long NextGather { get; private set; }
        internal long NextRefresh { get; private set; }

        internal ReefPatch(long tick)
        {
            // 当地首日 08:00 出发，午夜在第 40000 步。先截断日内余数，避免超长航程溢出。
            NextRefresh = RefreshAfter(tick);
        }

        internal static long RefreshAfter(long tick)
            => After(tick, 60000 - (tick % 60000 + 20000) % 60000);

        internal static bool InRange(double x, double y, double z)
            => (x - X) * (x - X) + (z - Z) * (z - Z) <= Radius * Radius + 1e-10 && Math.Abs(y - Y) <= Height;

        internal void Refresh(long tick)
        {
            if (tick < NextRefresh) return;
            long days = (tick - NextRefresh) / 60000 + 1;
            Water = (int)Math.Min(Spring, Water + days * 12);
            Fruit = (int)Math.Min(Grove, Fruit + days * 6);
            Wood = (int)Math.Min(Brush, Wood + days * 6);
            NextRefresh = After(NextRefresh, days * 60000);
        }

        internal int DrawWater(long tick, int space, bool tool)
        {
            int count = Take(tick, Water, space, WaterYield(tool));
            Water -= count;
            return count;
        }

        internal int PickFruit(long tick, int space, bool tool)
        {
            int count = Take(tick, Fruit, space, FruitYield(tool));
            Fruit -= count;
            return count;
        }

        internal int CollectWood(long tick, int space, bool tool)
        {
            int count = Take(tick, Wood, space, WoodYield(tool));
            Wood -= count;
            return count;
        }

        internal static int WaterYield(bool tool) => tool ? 8 : 4;
        internal static int FruitYield(bool tool) => tool ? 3 : 2;
        internal static int WoodYield(bool tool) => tool ? 3 : 2;

        private int Take(long tick, int stock, int space, int rate)
        {
            int count = Math.Min(stock, Math.Min(space, rate));
            if (count <= 0 || tick < NextGather) throw new InvalidOperationException("采集条件已变化");
            NextGather = After(tick, Delay);
            return count;
        }

        private static long After(long tick, long offset) => offset > long.MaxValue - tick ? long.MaxValue : tick + offset;
    }
}
