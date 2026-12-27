namespace Whalebone.Systems.Navigation
{
    /// <summary>世界坐标处的只读水体数据。高度为世界 Y，水深为海床到当前水面的距离。</summary>
    public readonly struct SeaSample
    {
        /// <summary>海面高度，米。</summary>
        public double Height { get; }
        /// <summary>归一化水面法线的东向分量。</summary>
        public double NormalX { get; }
        /// <summary>归一化水面法线的竖直分量。</summary>
        public double NormalY { get; }
        /// <summary>归一化水面法线的北向分量。</summary>
        public double NormalZ { get; }
        /// <summary>局部流速的东向分量，米每秒。</summary>
        public double CurrentEast { get; }
        /// <summary>局部流速的北向分量，米每秒。</summary>
        public double CurrentNorth { get; }
        /// <summary>定点处的波面垂向变化率，米每秒。包含沿岸模型潮位导数，外部显式偏移视为常量。</summary>
        public double VerticalSpeed { get; }
        /// <summary>瞬时水深，米。未提供海床时为 null，不能推定为深水。</summary>
        public double? Depth { get; }
        /// <summary>采样失败，调用方应保守处理。</summary>
        public bool IsFallback { get; }

        internal SeaSample(double height, double dx, double dz, double verticalSpeed, double east,
            double north, double? depth, bool fallback)
        {
            double inverse = 1 / System.Math.Sqrt(1 + dx * dx + dz * dz);
            Height = height;
            NormalX = -dx * inverse;
            NormalY = inverse;
            NormalZ = -dz * inverse;
            CurrentEast = east;
            CurrentNorth = north;
            VerticalSpeed = verticalSpeed;
            Depth = depth;
            IsFallback = fallback;
        }
    }
}
