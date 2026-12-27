using System;
using System.Collections.Generic;
using Whalebone.Systems.Navigation;

namespace Whalebone.Gameplay.UI
{
    /// <summary>局部海图的等比例投影。正北朝上，正东向右。图框不受船位变化影响。</summary>
    internal readonly struct ChartProjection
    {
        internal const int Width = 1090, Height = 766, GridMetres = 100;
        internal const int ChartBottom = -286;
        internal readonly double Scale;
        private readonly double midX, midZ;

        internal ChartProjection(IReadOnlyList<IslandSite> islands)
        {
            double left = double.MaxValue, right = double.MinValue, bottom = left, top = right;
            foreach (var site in islands)
            {
                left = Math.Min(left, site.CenterX - site.RadiusX);
                right = Math.Max(right, site.CenterX + site.RadiusX);
                bottom = Math.Min(bottom, site.CenterZ - site.RadiusZ);
                top = Math.Max(top, Math.Max(site.BerthZ, site.CenterZ + site.RadiusZ));
            }
            if (!(left < right && bottom < top)) throw new ArgumentException("海图缺少有效岛屿");
            // 留出地名、标尺和边框。绘制单位为画布参考像素，不改变岛屿长宽比。
            Scale = Math.Min((Width - 278) / (right - left), (Height - 230) / (top - bottom));
            midX = (left + right) * .5;
            midZ = (bottom + top) * .5;
        }

        internal float East(double x) => (float)((x - midX) * Scale);
        internal float North(double z) => (float)((z - midZ) * Scale + 43);
        internal float Metres(double metres) => (float)(metres * Scale);

        // 超出图幅时只在图边做指示，仍按真实坐标计算距离和方位。
        internal bool Place(double x, double z, out float u, out float v)
        {
            u = East(x);
            v = North(z);
            double ratio = Math.Max(Math.Abs(u) / (Width * .5 - 52), Math.Abs(v) / (v < 0 ? -ChartBottom - 30 : Height * .5 - 52));
            if (ratio <= 1) return true;
            u = (float)(u / ratio);
            v = (float)(v / ratio);
            return false;
        }

        internal static double Distance(double x, double z, IslandSite port, string type = "small_fishing")
        {
            double dx = port.MoorX(type) - x, dz = port.MoorZ(type) - z;
            return Math.Sqrt(dx * dx + dz * dz);
        }

        internal static int Degrees(double angle) => ((int)Math.Round(angle) % 360 + 360) % 360;

        internal static int? Bearing(double x, double z, IslandSite port, string type = "small_fishing")
        {
            if (Distance(x, z, port,type) < .05) return null;
            return Degrees(Math.Atan2(port.MoorX(type) - x, port.MoorZ(type) - z) * 180 / Math.PI);
        }
    }
}
