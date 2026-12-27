using System;

namespace Whalebone.Systems.Navigation
{
    /// <summary>船长只在 Rowing 期间操纵小艇。Ashore 时小艇系在原地。</summary>
    public enum SkiffMode { Stowed, Rowing, Ashore }
    public enum SkiffSide { Port = 1, Starboard = -1 }
    public enum SkiffSurface { MotherDeck, Shore }
    public enum SkiffResult
    {
        Ready, Launched, Advanced, Landed, Boarded, Recovered, Tied, Blocked, Limit,
        Invalid, NotCaptain, WrongMode, AnchorFirst, ReleaseHelm, OutOfArea, TooFar, TooFast, Align,
        Unsafe, NoRoute, OutOfSequence, MotherChanged
    }

    /// <summary>母船甲板使用船根局部坐标，岸上使用世界坐标。脚底支撑由场景确认。</summary>
    public readonly struct SkiffFoot
    {
        public string CaptainId { get; }
        public SkiffSurface Surface { get; }
        public double X { get; }
        public double Y { get; }
        public double Z { get; }
        public double Yaw { get; }

        public SkiffFoot(string captainId, SkiffSurface surface, double x, double y, double z, double yaw = 0)
        {
            CaptainId = captainId;
            Surface = surface;
            X = x;
            Y = y;
            Z = z;
            Yaw = yaw;
        }

        internal bool Valid => (Surface == SkiffSurface.MotherDeck || Surface == SkiffSurface.Shore) &&
            Math.Abs(X) <= 1e6 && Math.Abs(Y) <= 16 && Math.Abs(Z) <= 1e6 && Yaw >= 0 && Yaw < 360;
    }

    /// <summary>小艇中心的世界坐标，正北为 0°、正东为 90°。</summary>
    public readonly struct SkiffPoint
    {
        public double X { get; }
        public double Z { get; }
        public double Heading { get; }
        internal SkiffPoint(double x, double z, double heading) { X = x; Z = z; Heading = heading; }
        public double Distance(double x, double z) => Math.Sqrt((X - x) * (X - x) + (Z - z) * (Z - z));
    }

    /// <summary>水侧停艇参考及相邻的干侧落脚点。实际台面、踏步和障碍需现场再确认。</summary>
    public readonly struct SkiffGate
    {
        public SkiffPoint Water { get; }
        public SkiffFoot Foot { get; }
        internal SkiffGate(SkiffPoint water, SkiffFoot foot) { Water = water; Foot = foot; }
    }

    /// <summary>几何检查通过的建议路线，绝不据此直接改位。可反向划回原船。</summary>
    public sealed class SkiffRoute
    {
        public IslandSite Site { get; }
        public SkiffSide Side { get; }
        public bool EastPier { get; }
        public SkiffGate Mother { get; }
        public SkiffGate Pier { get; }
        public SkiffPoint ClearSide { get; }
        public SkiffPoint Outer { get; }
        public SkiffPoint Approach { get; }

        internal SkiffRoute(IslandSite site, SkiffSide side, bool east, SkiffGate mother, SkiffGate pier,
            SkiffPoint clear, SkiffPoint outer, SkiffPoint approach)
        {
            Site = site;
            Side = side;
            EastPier = east;
            Mother = mother;
            Pier = pier;
            ClearSide = clear;
            Outer = outer;
            Approach = approach;
        }
    }
}
