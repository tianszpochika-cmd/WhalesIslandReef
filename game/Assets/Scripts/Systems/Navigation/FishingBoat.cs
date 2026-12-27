using System;
using System.Collections.Generic;

namespace Whalebone.Systems.Navigation
{
    /// <summary>小渔船与单桅纵帆船共用的航行裁决。每次只消费一个连续物理步。</summary>
    public sealed class FishingBoat
    {
        private const double Dt = 1.0 / WeatherClock.TicksPerSecond;
        private const double ToRad = Math.PI / 180;
        private const double EmptyDraft = .265;
        private const double WaterMassPerMetre = 1025 * 4.9;
        internal const double CargoLimit = WaterMassPerMetre * .25;
        internal const string FishingType = "small_fishing";
        internal const string SloopType = "sloop";
        // 旧渔船路径保持原有常量和运算顺序。实船只保留不可变设计，装载由船舶事务提交。
        private readonly HullDesign live;
        private readonly HullSurvey trial;
        private TrialRefit installed;

        /// <summary>本船当前改装。实船改装不进物理快照，恢复后由宿主从已核验的船籍重绑。</summary>
        public TrialRefit Fitted => trial?.Refit ?? installed;

        internal void ApplyRefit(TrialRefit value)
        {
            if (IsTrial) throw new InvalidOperationException("试航改装由船况快照固定");
            RefitRules.Design(ShipTypeId, value);
            installed = value;
        }

        // 进水来自独立船况所有者。这里仅保留当前受力输入，装载和恢复后由宿主重新同步。
        private int floodKg;
        private int floodSide;
        private static readonly HullDesign SmallHull = HullDesign.Find(FishingType);
        private HullDesign ActiveHull => live ?? SmallHull;

        /// <summary>本次有效碰撞前的船中对地速率，毫米每秒。无新碰撞时为零，不进入船体快照。</summary>
        public int ImpactMillimetresPerSecond { get; private set; }
        /// <summary>本次接触的估计舷侧，−1 左舷、+1 右舷，居中或无可信偏侧为零。</summary>
        public int ImpactSide { get; private set; }
        private HullDesign Design => trial?.Design ?? live;
        internal bool IsTrial => trial != null;

        /// <summary>当前船型。独立试航船即使同型也没有存档与停靠授权。</summary>
        public string ShipTypeId => Design?.Id ?? FishingType;
        private double verticalSpeed;
        private double oarDrive;
        private double oarTurn;

        /// <summary>船中东向位置，米。</summary>
        public double X { get; private set; }
        /// <summary>船中北向位置，米。</summary>
        public double Z { get; private set; }
        /// <summary>空载设计水线原点的世界高度，米。</summary>
        public double Height { get; private set; } = SeaSampler.MeanLevel;
        /// <summary>航向角，北为 0°，东为 90°。</summary>
        public double Heading { get; private set; }
        /// <summary>纵倾角，正值抬艏。</summary>
        public double Pitch { get; private set; }
        /// <summary>横倾角，正值右舷下沉。</summary>
        public double Roll { get; private set; }
        /// <summary>对地速度的东向分量，米每秒。</summary>
        public double VelocityEast { get; private set; }
        /// <summary>对地速度的北向分量，米每秒。</summary>
        public double VelocityNorth { get; private set; }
        /// <summary>对地航速，米每秒。</summary>
        public double Speed => Math.Sqrt(VelocityEast * VelocityEast + VelocityNorth * VelocityNorth);
        /// <summary>偏航速度，度每秒。</summary>
        public double YawRate { get; private set; }
        /// <summary>当前舵量，左满舵 −1，右满舵 +1。</summary>
        public double Rudder { get; private set; }
        /// <summary>展开帆面积比例。</summary>
        public double Sail { get; private set; }
        /// <summary>帆面相对中线的夹角，度。</summary>
        public double TrimDegrees { get; private set; }
        /// <summary>是否按相对风自动调帆。</summary>
        public bool AutoTrim { get; private set; } = true;
        /// <summary>是否已抛锚。初始固定在泊位。</summary>
        public bool IsAnchored { get; private set; } = true;
        /// <summary>最近一次推进是否受到海床约束。</summary>
        public bool IsGrounded { get; private set; }
        /// <summary>当前船体的五个采样点是否都有水深。</summary>
        public bool DepthKnown { get; private set; }
        /// <summary>来自货运系统的已装货物总质量，千克。</summary>
        public double CargoMass { get; private set; }
        /// <summary>当前载重对应的静态吃水，米。</summary>
        public double Draft => trial?.Draft ?? (live == null ? EmptyDraft + (CargoMass + floodKg) / WaterMassPerMetre :
            live.EmptyDraft + (CargoMass + floodKg + lockerKg) / live.WaterMassPerMetre);
        /// <summary>当前舵权。</summary>
        public HelmSource Helm { get; private set; } = HelmSource.Player;
        /// <summary>最后消费的步序，未推进时为 −1。</summary>
        public long LastTick { get; private set; } = -1;

        /// <summary>在指定世界位置建立抛锚小船。</summary>
        public FishingBoat(double x, double z, double heading)
        {
            if (!(Math.Abs(x) <= 1e6)) throw new ArgumentOutOfRangeException(nameof(x));
            if (!(Math.Abs(z) <= 1e6)) throw new ArgumentOutOfRangeException(nameof(z));
            if (!(heading >= 0 && heading < 360)) throw new ArgumentOutOfRangeException(nameof(heading));
            X = x;
            Z = z;
            Heading = heading;
        }

        // 专用小舱中的整件弹药独立于贸易舱格，开火后减少船体质量。外层检查点负责还原。
        private int lockerKg;
        private long restrictedUntil;
        public int MagazineKg => lockerKg;
        internal void SetMagazine(int units,long until)
        {
            if (IsTrial || units<0 || units>8 || until<0 || units!=0 && ShipTypeId!=SloopType)
                throw new InvalidOperationException("实船专用舱记录错误");
            lockerKg=units*3;
            restrictedUntil=until;
        }

        // 只允许事件在首次发现的空水面生成来船。后续移动必须使用原操舵与逐步受力。
        internal static FishingBoat Meet(double x,double z,double heading,int kg,WeatherFrame at,SeaSampler sea)
        {
            if (!IslandChart.CanOccupy(SloopType,x,z,heading)) return null;
            var boat=new FishingBoat(x,z,heading,SloopType);
            if (!boat.SetCargoMass(kg)) return null;
            boat.SetMagazine(8,0);
            if (boat.Step(at,sea)!=VesselStepResult.Anchored) return null;
            return boat;
        }

        private FishingBoat(double x, double z, double heading, string shipTypeId) : this(x, z, heading)
        {
            if (shipTypeId == SloopType) live = HullDesign.Find(SloopType) ??
                throw new InvalidOperationException("缺少单桅船参数");
            else if (shipTypeId != FishingType) throw new ArgumentException("未开放的实船类型", nameof(shipTypeId));
        }

        /// <summary>只生成泊位上的独立运动船体，不发船、转移货物、改名册或授予真实资产。</summary>
        public static FishingBoat AtBerth(IslandSite site, string shipTypeId, double cargoKg = 0)
        {
            if (site == null) throw new ArgumentNullException(nameof(site));
            if (IslandChart.Find(site.Id) != site) throw new ArgumentException("未知泊位", nameof(site));
            var boat = new FishingBoat(site.MoorX(shipTypeId), site.MoorZ(shipTypeId),
                IslandChart.BerthHeading, shipTypeId);
            boat.AssignHelm(HelmSource.None);
            if (!boat.SetCargoMass(cargoKg)) throw new ArgumentOutOfRangeException(nameof(cargoKg));
            if (IslandChart.MooredAt(boat) != site) throw new InvalidOperationException("该泊位没有足够船体净空");
            return boat;
        }

        internal FishingBoat(double x, double z, double heading, HullSurvey survey) : this(x, z, heading)
        {
            trial = survey ?? throw new ArgumentNullException(nameof(survey));
            if (trial.Sunk) throw new InvalidOperationException("沉没的试验船不能出航");
            CargoMass = trial.CargoKg;
        }

        /// <summary>岗位系统移交舵权后，不能残留前任的转向输入。</summary>
        public void AssignHelm(HelmSource source)
        {
            if ((uint)source > (uint)HelmSource.Crew) throw new ArgumentOutOfRangeException(nameof(source));
            if (CommitPaused || UnderInspection && source!=HelmSource.Player) return;
            if (Helm != source) Rudder = oarDrive = oarTurn = 0;
            Helm = source;
        }

        internal bool CommitPaused { get; set; }
        internal bool UnderInspection { get; private set; }
        internal bool CustomsHold { get; private set; }
        internal void SetInspection(bool active,bool held)
        {
            UnderInspection=active;
            CustomsHold=held;
            if (held) oarDrive=oarTurn=0;
        }

        // 与 HullSurvey.FloodLimitKg 同口径。原小渔船允许非整数的物理试验载荷，故先扣实际质量再进位。
        private int RemainingBuoyancy(double cargo)
            => checked((int)Math.Ceiling(ActiveHull.Freeboard * ActiveHull.WaterMassPerMetre - cargo));

        /// <summary>读取已获准的实船积水量与偏侧。仅作用于后续物理步，不改货重、不加外观倾角。</summary>
        internal void SetFloodLoad(int floodKg, int side)
        {
            if (trial != null) throw new InvalidOperationException("试航使用其自身船况");
            if (side < -1 || side > 1) throw new ArgumentOutOfRangeException(nameof(side));
            if (floodKg < 0 || floodKg > RemainingBuoyancy(CargoMass))
                throw new ArgumentOutOfRangeException(nameof(floodKg));
            this.floodKg = floodKg;
            floodSide = floodKg == 0 ? 0 : side;
        }

        /// <summary>同步已结算货物的实测质量，超出排水模型有效域时保留原值。</summary>
        public bool SetCargoMass(double kg)
        {
            if (trial != null || !(kg >= 0 && kg <= (live?.CargoLimitKg ?? CargoLimit)) ||
                floodKg > 0 && floodKg > RemainingBuoyancy(kg)) return false;
            CargoMass = kg;
            return true;
        }

        /// <summary>所有操纵来源共用同一校验入口，无参数命令应保持 value 为 0。</summary>
        public VesselCommandResult Command(HelmSource source, VesselCommand command, double value = 0)
        {
            if (source == HelmSource.None || source != Helm) return VesselCommandResult.Unauthorized;
            return ApplyCommand(command, value);
        }

        // 事务提交前已由同一船型的候选通过 SetCargoMass，提交后只执行不可失败的赋值。
        internal void PublishCargoMass(int approvedKg) => CargoMass = approvedKg;

        // 经岗位裁决的甲板工作不占舵。此入口仅供船上命令调度，不能拿来操舵或划桨。
        internal VesselCommandResult OnDeck(VesselCommand command, double value = 0)
        {
            if (command != VesselCommand.Sail && command != VesselCommand.DropAnchor &&
                command != VesselCommand.WeighAnchor) return VesselCommandResult.Unauthorized;
            return ApplyCommand(command, value);
        }

        private VesselCommandResult ApplyCommand(VesselCommand command, double value)
        {
            if (CommitPaused || CustomsHold) return VesselCommandResult.Unauthorized;
            switch (command)
            {
                case VesselCommand.Rudder when Math.Abs(value) <= 1:
                    if (Rudder == value) return VesselCommandResult.AlreadySet;
                    Rudder = value;
                    break;
                case VesselCommand.Sail when value >= 0 && value <= 1:
                    if (Sail == value) return VesselCommandResult.AlreadySet;
                    Sail = value;
                    if (Sail > 0) oarDrive = oarTurn = 0;
                    break;
                case VesselCommand.Trim when value >= 0 && value <= 90:
                    if (!AutoTrim && TrimDegrees == value) return VesselCommandResult.AlreadySet;
                    AutoTrim = false;
                    TrimDegrees = value;
                    break;
                case VesselCommand.AutoTrim when value == 0:
                    if (AutoTrim) return VesselCommandResult.AlreadySet;
                    AutoTrim = true;
                    break;
                case VesselCommand.WeighAnchor when value == 0:
                    if (!IsAnchored) return VesselCommandResult.AlreadySet;
                    IsAnchored = false;
                    break;
                case VesselCommand.DropAnchor when value == 0:
                    if (IsAnchored) return VesselCommandResult.AlreadySet;
                    if (Speed > .75) return VesselCommandResult.TooFast;
                    IsAnchored = true;
                    oarDrive = oarTurn = 0;
                    Stop();
                    break;
                default: return VesselCommandResult.InvalidArgument;
            }
            return VesselCommandResult.Applied;
        }

        private void Stop() => VelocityEast = VelocityNorth = YawRate = 0;

        /// <summary>
        /// 申请下一个物理步的低速划桨。前后和转向均为 −1 至 +1，正值前进、右转。
        /// 人力必须在收帆后使用。两轴先共享预算，再按补给状态限制总出力，防止斜向组合绕过短缺。
        /// </summary>
        public VesselCommandResult Row(HelmSource source, double forward, double turn, double power = 1)
        {
            if (CommitPaused || CustomsHold) return VesselCommandResult.Unauthorized;
            if (source == HelmSource.None || source != Helm) return VesselCommandResult.Unauthorized;
            if (!(Math.Abs(forward) <= 1 && Math.Abs(turn) <= 1 && power >= 0 && power <= 1)) return VesselCommandResult.InvalidArgument;
            if (IsAnchored) return VesselCommandResult.Anchored;
            if (Sail != 0) return VesselCommandResult.LowerSailFirst;
            if (Speed > 1.2) return VesselCommandResult.TooFast;
            double effort = Math.Max(1, Math.Abs(forward) + Math.Abs(turn));
            oarDrive = forward / effort * power;
            oarTurn = turn / effort * power;
            return VesselCommandResult.Applied;
        }

        /// <summary>
        /// 推进 1/50 秒。canOccupy 接收候选船中 XZ 和航向，depthAt 返回相对静水面的水深。
        /// 同一 tick 重复调用、越步或环境不可用时保留全部状态。
        /// </summary>
        public VesselStepResult Step(WeatherFrame weather, SeaSampler sea,
            Func<double, double, double, bool> canOccupy = null, Func<double, double, double?> depthAt = null,
            double tide = 0, double currentEast = 0, double currentNorth = 0)
        {
            // 读数只对应当前调用，重复步、暂停恢复和坏环境不能带出前次冲击。
            ImpactMillimetresPerSecond = ImpactSide = 0;
            // 仅消费一次人力输入。环境无效或暂停恢复时，上一帧意图不能延迟施力。
            double drive = oarDrive, turn = oarTurn;
            oarDrive = oarTurn = 0;
            if (LastTick >= 0 && weather.Tick - LastTick != 1) return VesselStepResult.OutOfSequence;
            if (sea == null || !(Math.Abs(currentEast) <= 8 && Math.Abs(currentNorth) <= 8
                && Math.Abs(tide) <= 5 && weather.WindSpeed >= 0 && weather.WindSpeed <= 40))
                return VesselStepResult.InvalidEnvironment;

            // 船体水平受力按船根流速计算一次。潮位在各采样点由同一帧的统一基准提供。
            // 调用者显式传入的试验潮位与流速仍为额外输入，不能再次传入同一份沿岸场。
            if (weather.Model == WeatherModel.Coastal)
            {
                var coast = CoastalWater.At(X, Z, weather);
                if (coast.IsFallback) return VesselStepResult.InvalidEnvironment;
                tide += coast.Tide;
                currentEast += coast.CurrentEast;
                currentNorth += coast.CurrentNorth;
                if (Math.Abs(tide) > 5 || Math.Abs(currentEast) > 8 || Math.Abs(currentNorth) > 8)
                    return VesselStepResult.InvalidEnvironment;
            }
            var water = Probe(X, Z, Heading);
            if (water.invalid) return VesselStepResult.InvalidEnvironment;
            var status = IsAnchored ? VesselStepResult.Anchored : VesselStepResult.Advanced;
            var hull = Design;
            double dryMass = hull == null ? 650 + CargoMass : hull.LightMassKg + CargoMass + lockerKg + (trial?.FloodKg ?? 0);
            double mass = dryMass + floodKg;
            double fill = floodKg == 0 ? 0 : Math.Min(1, floodKg / (double)RemainingBuoyancy(CargoMass));
            double sin = Math.Sin(Heading * ToRad), cos = Math.Cos(Heading * ToRad);
            double windX = weather.WindEast - VelocityEast, windZ = weather.WindNorth - VelocityNorth;
            double along = windX * sin + windZ * cos, across = windX * cos - windZ * sin;
            double angle = Math.Atan2(Math.Abs(across), along);
            double trim = AutoTrim ? 90 - angle / (2 * ToRad) : TrimDegrees;
            double nf = Math.Sin(trim * ToRad), nr = Math.Cos(trim * ToRad) * Math.Sign(across);
            double normal = Math.Max(0, along * nf + across * nr);
            double sailFactor = hull == null ? .5 * 1.225 * 8 * 1.2 : .5 * 1.225 * (trial?.SailArea ?? HullSurvey.EffectiveSailArea(hull, installed)) * 1.2;
            if (weather.Tick<restrictedUntil) sailFactor*=.75;
            double pressure = sailFactor * Sail * normal * normal;
            double lateralForce = pressure * nr;

            // 阻力对相对水速求解。隐式阻尼避免侧流较强时速度符号逐步翻转。
            double vx = VelocityEast - currentEast, vz = VelocityNorth - currentNorth;
            double waterSpeed = vx * sin + vz * cos;
            // 桨叶相对水的推进效率随同向航速降低，制动时允许达到静推力。
            double oarForce = 140 * drive * (1 - Math.Min(1, Math.Max(0, waterSpeed * Math.Sign(drive) / 1.2)));
            double linearDrag = hull?.LinearDrag ?? 22, quadraticDrag = hull?.QuadraticDrag ?? 18;
            double sideScale = hull == null ? 1 : hull.WaterplaneArea / 4.9;
            if (floodKg > 0)
            {
                // 纵阻按湿周比、横阻按侧向浸水面积比近似。仍在水体参考系中阻尼，不减去对地流速。
                double extraDepth = floodKg / ActiveHull.WaterMassPerMetre;
                double dryDraft = ActiveHull.EmptyDraft + CargoMass / ActiveHull.WaterMassPerMetre;
                double wetted = 1 + 2 * extraDepth / (ActiveHull.Beam + 2 * dryDraft);
                linearDrag *= wetted;
                quadraticDrag *= wetted;
                sideScale *= 1 + extraDepth / dryDraft;
            }
            double forward = Damped(waterSpeed, pressure * nf + oarForce, linearDrag, quadraticDrag);
            double lateral = Damped(vx * cos - vz * sin, lateralForce, 250 * sideScale, 550 * sideScale);
            double turnScale = hull == null ? 1 : hull.TurnRating / 6;
            double response = hull == null ? .38 : .38 * Math.Sqrt(hull.Length / 4.6);
            if (floodKg > 0)
            {
                // 附加惯性减慢舵响应。朝积水侧转舵时按余干舷损失折减舵效，零舵不产生凭空偏航。
                double inertiaRatio = Math.Sqrt(mass / dryMass);
                response *= inertiaRatio;
                turnScale /= inertiaRatio;
                if (floodSide * Rudder * forward > 0) turnScale *= 1 - .15 * fill;
            }
            double yawTarget = Clamp(22 * turnScale * forward * Rudder, 34 * turnScale);
            double rate = YawRate + (yawTarget - YawRate) * (Dt / response);
            if (turn != 0)
            {
                double inertia = hull == null ? mass * (4.60 * 4.60 + 2.14 * 2.14) / 12 :
                    mass * (hull.Length * hull.Length + hull.Beam * hull.Beam) / 12;
                if (live == null)
                    rate = Clamp(YawRate + Dt * (240 * turn / inertia / ToRad - .82 * YawRate), 34 * turnScale);
                else
                {
                    // 单桅船用同一人力预算在船艉施加横向力。按船长均布原横阻，
                    // 积分得到线性和二次偏航阻尼，避免沿用渔船的固定力矩与每秒衰减。
                    double length = hull.Length;
                    double arm2 = length * length;
                    double angular = YawRate * ToRad;
                    double torque = 140 * turn * length * .5;
                    double damping = sideScale * (250 * arm2 / 12 + 550 * arm2 * length * Math.Abs(angular) / 32);
                    rate = (angular + Dt * torque / inertia) / (1 + Dt * damping / inertia) / ToRad;
                }
            }
            double heading = (Heading + rate * Dt + 360) % 360;
            double east = forward * sin + lateral * cos + currentEast;
            double north = forward * cos - lateral * sin + currentNorth;
            double x = X + east * Dt, z = Z + north * Dt;
            int touched = water.side;
            if (water.shallow)
                status = VesselStepResult.Grounded;
            else if (!IsAnchored)
            {
                // 单桅实船不能因旧场景仍传入小渔船回调而穿过码头。试航继续只使用外部试验环境。
                if (live != null && !IslandChart.CanOccupy(live.Id, x, z, heading) ||
                    canOccupy != null && !canOccupy(x, z, heading))
                    status = VesselStepResult.Blocked;
                else
                {
                    var next = Probe(x, z, heading);
                    if (next.invalid) return VesselStepResult.InvalidEnvironment;
                    if (next.shallow)
                    {
                        touched = next.side;
                        status = VesselStepResult.Grounded;
                    }
                    else water = next;
                }
            }

            if (status == VesselStepResult.Advanced)
            {
                X = x;
                Z = z;
                Heading = heading;
                VelocityEast = east;
                VelocityNorth = north;
                YawRate = rate;
            }
            else
            {
                if (!IsAnchored && (status == VesselStepResult.Blocked || status == VesselStepResult.Grounded))
                    ObserveImpact(touched, sin, cos);
                Stop();
            }
            TrimDegrees = trim;
            DepthKnown = water.known;
            IsGrounded = status == VesselStepResult.Grounded;
            LastTick = weather.Tick;

            // 水线面积线性化后的净浮力和临界阻尼。锚泊阻止漂移，仍允许随浪升沉。
            double stiffness = (hull?.WaterMassPerMetre ?? WaterMassPerMetre) * 9.81 / mass;
            double target = water.level - (Draft - (hull?.EmptyDraft ?? EmptyDraft));
            verticalSpeed += (stiffness * (target - Height) - 2 * Math.Sqrt(stiffness) * verticalSpeed) * Dt;
            Height += verticalSpeed * Dt;
            // 积水自由液面按占用比例削弱横向复原力，不在物理 Roll 上叠加偏舷角。
            double righting = dryMass * 9.81 * (hull?.StabilityArm ?? .42);
            if (floodKg > 0) righting *= 1 - .45 * fill;
            double heel = Math.Atan2(lateralForce * (hull?.SailLever ?? 1.5), righting) / ToRad;
            Roll += (Clamp(water.roll + heel, 30) - Roll) * (Dt / .34);
            Pitch += (Clamp(water.pitch, 30) - Pitch) * (Dt / .29);
            return status;

            double Damped(double velocity, double force, double linear, double quadratic)
                => (velocity + Dt * force / mass) / (1 + Dt * (linear + quadratic * Math.Abs(velocity)) / mass);

            (double level, double pitch, double roll, bool known, bool shallow, bool invalid, int side)
                Probe(double px, double pz, double bearing)
            {
                double s = Math.Sin(bearing * ToRad), c = Math.Cos(bearing * ToRad);
                bool known = true, shallow = false, invalid = false;
                int contacts = 0;
                At(0, 0);
                var design = Design;
                double side = design == null ? .45 : .45 * (design.Beam / 2.14);
                double front = design == null ? 1.35 : 1.35 * (design.Length / 4.6);
                double fl = At(-side, front), fr = At(side, front);
                double al = At(-side, -front), ar = At(side, -front);
                return ((fl + fr + al + ar) / 4, Math.Atan((fl + fr - al - ar) / (4 * front)) / ToRad,
                    Math.Atan((fl + al - fr - ar) / (4 * side)) / ToRad, known, shallow, invalid,
                    contacts == 1 ? -1 : contacts == 2 ? 1 : 0);

                double At(double right, double front)
                {
                    double wx = px + front * s + right * c, wz = pz + front * c - right * s;
                    SeaSample sample = sea.SampleResolved(wx, wz, weather, tide, currentEast, currentNorth,
                        depthAt?.Invoke(wx, wz));
                    invalid |= sample.IsFallback;
                    known &= sample.Depth.HasValue;
                    if (sample.Depth.HasValue && sample.Depth.Value <= Draft)
                    {
                        shallow = true;
                        contacts |= right < 0 ? 1 : right > 0 ? 2 : 0;
                    }
                    return sample.Height;
                }
            }
        }

        private void ObserveImpact(int contact, double sin, double cos)
        {
            // 栈桥、岸线和海床在世界中静止。只能使用刚才实际到达的位置对应的对地速度，
            // 不能把尚未获准的候选风力加速算成撞击。Stop 后持续顶墙不会反复报告。
            int speed = (int)Math.Round(Speed * 1000, MidpointRounding.AwayFromZero);
            if (speed <= 0) return;
            ImpactMillimetresPerSecond = speed;
            if (contact != 0) { ImpactSide = contact; return; }
            // 无接触法线时用向前航行的艏端或倒航的艉端横速估计。小于 1 cm/s 视为对称。
            double ahead = VelocityEast * sin + VelocityNorth * cos;
            double slip = VelocityEast * cos - VelocityNorth * sin;
            double sweep = YawRate * ToRad * ActiveHull.Length * .5 * Math.Sign(ahead);
            ImpactSide = Math.Abs(slip + sweep) < .01 ? 0 : Math.Sign(slip + sweep);
        }

        /// <summary>只保存运动积分与操控必需状态；航速、吃水等派生量在恢复后重算。</summary>
        public VesselSnapshot ExportSnapshot()
        {
            if (trial != null) throw new InvalidOperationException("试航船不能写入实船存档");
            var fields = new Dictionary<string, object>
            {
                ["version"] = 1L, ["lastTick"] = LastTick, ["helm"] = (long)Helm,
                ["x"] = X, ["z"] = Z, ["height"] = Height, ["heading"] = Heading,
                ["pitch"] = Pitch, ["roll"] = Roll, ["east"] = VelocityEast, ["north"] = VelocityNorth,
                ["vertical"] = verticalSpeed, ["yawRate"] = YawRate, ["rudder"] = Rudder,
                ["sail"] = Sail, ["trim"] = TrimDegrees, ["cargo"] = CargoMass,
                ["autoTrim"] = AutoTrim, ["anchored"] = IsAnchored, ["grounded"] = IsGrounded,
                ["depthKnown"] = DepthKnown
            };
            if (live != null)
            {
                fields["version"] = 2L;
                fields["shipTypeId"] = live.Id;
            }
            return VesselSnapshot.FromFields(fields);
        }

        /// <summary>以已验证快照恢复一艘新船，下一步必须使用 LastTick + 1。</summary>
        public static FishingBoat Restore(VesselSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            var d = snapshot.ToFields();
            return new FishingBoat(snapshot.X, snapshot.Z, snapshot.Heading, snapshot.ShipTypeId)
            {
                LastTick = snapshot.LastTick, Helm = (HelmSource)(long)d["helm"],
                Height = snapshot.Height, Pitch = snapshot.Pitch, Roll = snapshot.Roll,
                VelocityEast = (double)d["east"], VelocityNorth = (double)d["north"],
                verticalSpeed = (double)d["vertical"], YawRate = (double)d["yawRate"],
                Rudder = (double)d["rudder"], Sail = (double)d["sail"], TrimDegrees = (double)d["trim"],
                CargoMass = (double)d["cargo"], AutoTrim = (bool)d["autoTrim"],
                IsAnchored = (bool)d["anchored"], IsGrounded = (bool)d["grounded"],
                DepthKnown = (bool)d["depthKnown"]
            };
        }

        private static double Clamp(double value, double limit) => Math.Max(-limit, Math.Min(value, limit));
    }
}
