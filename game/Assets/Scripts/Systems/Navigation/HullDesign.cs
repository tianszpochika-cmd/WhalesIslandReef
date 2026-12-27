using System;
using System.Collections.Generic;

namespace Whalebone.Systems.Navigation
{
    /// <summary>五船型离线试航参数。各数值均为游戏试值，不登记成正式存档船型。</summary>
    public sealed class HullDesign
    {
        /// <summary>仅供试航和报价识别，不扩展存档白名单。</summary>
        public string Id { get; }
        /// <summary>船型的中文工作名称。</summary>
        public string Name { get; }
        /// <summary>设计航速和转向评级。实际航速由风力和水阻产生。</summary>
        public double SpeedRating { get; }
        /// <summary>无量纲转向评级，按原渔船 6 进行缩放。</summary>
        public double TurnRating { get; }
        /// <summary>整件货物的可用槽数，仍需独立校验千克上限。</summary>
        public int CargoSlots { get; }
        /// <summary>在册船员上限，船长另计。</summary>
        public int CrewLimit { get; }
        /// <summary>预留炮位数量，不发放火炮。</summary>
        public int CannonLimit { get; }
        /// <summary>无改装时耐久上限。</summary>
        public int MaxHull { get; }
        /// <summary>参考标价，单位为游戏银币；实际差额另由经济试算。</summary>
        public int ListPrice { get; }
        /// <summary>旧种子表的名义吃水与物理空载吃水分别保留，单位均为米。</summary>
        public double NominalDraft { get; }
        /// <summary>用于静态排水计算的空载吃水，米。</summary>
        public double EmptyDraft { get; }
        /// <summary>船体长度，米，不含外伸斜桅。</summary>
        public double Length { get; }
        /// <summary>最大船体宽，米。</summary>
        public double Beam { get; }
        /// <summary>船坞预检采用的全长，米，含伸出件。</summary>
        public double OverallLength { get; }
        /// <summary>空载时主甲板距水面的高度，米。</summary>
        public double Freeboard { get; }
        /// <summary>静态水线面积近似值，平方米。</summary>
        public double WaterplaneArea { get; }
        /// <summary>满帆有效受风面积，平方米。</summary>
        public double SailArea { get; }
        /// <summary>空载船舶等效质量，千克。</summary>
        public int LightMassKg { get; }
        /// <summary>额外有效载荷上限，千克。</summary>
        public double CargoLimitKg { get; }
        internal double WaterMassPerMetre => WaterplaneArea * 1025;
        internal double LinearDrag { get; }
        internal double QuadraticDrag { get; }
        internal double StabilityArm { get; }
        internal double SailLever { get; }

        private HullDesign(string id, string name, double speed, double turn, int slots, int crew, int guns,
            int hull, int price, double nominal, double draft, double length, double beam, double overall,
            double freeboard, double waterplane, double sails, int mass, double payload,
            double linear, double quadratic, double stability, double lever)
        {
            Id = id;
            Name = name;
            SpeedRating = speed;
            TurnRating = turn;
            CargoSlots = slots;
            CrewLimit = crew;
            CannonLimit = guns;
            MaxHull = hull;
            ListPrice = price;
            NominalDraft = nominal;
            EmptyDraft = draft;
            Length = length;
            Beam = beam;
            OverallLength = overall;
            Freeboard = freeboard;
            WaterplaneArea = waterplane;
            SailArea = sails;
            LightMassKg = mass;
            CargoLimitKg = payload;
            LinearDrag = linear;
            QuadraticDrag = quadratic;
            StabilityArm = stability;
            SailLever = lever;
        }

        // 前两项静态字段逐项对照原有 ShipTypeSeed。试航清单与可建档清单严格分离。
        /// <summary>五项只读试航参数，顺序对齐需求草案。</summary>
        public static IReadOnlyList<HullDesign> All { get; } = Array.AsReadOnly(new[]
        {
            new HullDesign("small_fishing", "小渔船", 4, 6, 40, 4, 0, 60, 300,
                .8, .265, 4.60, 2.14, 4.60, .51, 4.9, 8, 650, FishingBoat.CargoLimit,
                22, 18, .42, 1.5),
            // 首版主壳水下体积约 38.192 m³，按 1025 kg/m³ 估算轻载排水质量，未计外置龙骨和舵。
            new HullDesign("sloop", "单桅纵帆船", 7, 5, 120, 12, 8, 150, 3000,
                1.6, 1.6, 14, 4.2, 18, 1.20, 40.04, 100, 39146, 9000,
                48, 60, .85, 4.3),
            new HullDesign("schooner", "双桅纵帆船", 8, 4, 200, 18, 12, 220, 5200,
                2.0, 2.0, 19, 5.5, 24, 1.45, 73, 215, 53000, 18000,
                75, 88, 1.05, 5.5),
            new HullDesign("square_runner", "横帆快船", 9, 3.5, 240, 26, 16, 280, 8000,
                2.4, 2.4, 23, 6.2, 29, 1.7, 103, 365, 85000, 27000,
                92, 105, 1.2, 6.8),
            new HullDesign("small_galleon", "小型盖伦", 6, 2.5, 360, 40, 24, 430, 13000,
                3.1, 3.1, 28, 8.4, 35, 2.05, 166, 430, 190000, 48000,
                178, 310, 1.65, 7.5)
        });

        /// <summary>未知 ID 不回退到其他船型。只有清单中的不可变实例可参与试算。</summary>
        public static HullDesign Find(string id)
        {
            foreach (var design in All) if (design.Id == id) return design;
            return null;
        }
    }
}
