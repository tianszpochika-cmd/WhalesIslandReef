using System;

namespace Whalebone.Systems.Navigation
{
    /// <summary>把跳板和市场授权绑定到同一实船泊位。位置以米计，航向以度计。</summary>
    public static class PortAccess
    {
        /// <summary>船根到泊位的距离和船艏误差均采用严格上界。</summary>
        public static bool Moored(bool anchored, double offsetX, double offsetZ, double heading)
            // 将世界坐标换算为泊位偏移时存在舍入。严格边界内缩一纳米，避免 650.65 − 650 被当作未达上限。
            => anchored && offsetX * offsetX + offsetZ * offsetZ < (.65 - 1e-9) * (.65 - 1e-9) &&
               Math.Abs(heading - IslandChart.BerthHeading) < 12;

        /// <summary>柜台正面为局部负 Z。调用方还须检查场景实例、视线和实际连接的跳板。</summary>
        public static bool AtCounter(bool connected, bool ashore, bool unobstructed,
            double lateral, double height, double forward)
            => connected && ashore && unobstructed && Math.Abs(lateral) <= 1.42 &&
               Math.Abs(height) <= .38 && forward >= -2.4 && forward <= -.88;
    }
}
