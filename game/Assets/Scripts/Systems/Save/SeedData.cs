using System.Collections.Generic;

namespace Whalebone.Systems.Save
{
    /// <summary>
    /// 船型种子（M0 首批 2 条）。
    /// </summary>
    public static class ShipTypeSeed
    {
        private static List<ShipTypeDef> _all;

        public static IReadOnlyList<ShipTypeDef> All => _all ?? (_all = Build());

        private static List<ShipTypeDef> Build()
        {
            return new List<ShipTypeDef>
            {
                new ShipTypeDef("small_fishing", "小渔船", 4.0f, 6.0f,
                    cargoMax: 40, crewMax: 4, cannonMax: 0, hullMax: 60,
                    draft: 0.8f, price: 300),   // 史实：沿海小渔船 30-50 镑 ≈ 300 银币；吃水 <1m 可进浅湾

                new ShipTypeDef("sloop", "单桅纵帆船", 7.0f, 5.0f,
                    cargoMax: 120, crewMax: 12, cannonMax: 8, hullMax: 150,
                    draft: 1.6f, price: 3000),  // 史实：1675 加勒比贸易/私掠主力（200-400 镑 ≈ 3000 银币）
            };
        }

        /// <summary>按 id 查找（找不到返回 null）。</summary>
        public static ShipTypeDef Find(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var t in All)
                if (t.Id == id) return t;
            return null;
        }
    }
}
