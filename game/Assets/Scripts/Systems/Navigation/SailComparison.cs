using System;

namespace Whalebone.Systems.Navigation
{
    /// <summary>船坞平水对照。两船使用独立试航船体、相同风场和连续的本地时钟，不推进玩家世界。</summary>
    public sealed class SailComparison
    {
        private const int Duration = 300 * WeatherClock.TicksPerSecond;
        private const int BatchLimit = 512;
        private readonly VesselTrial currentTrial;
        private readonly VesselTrial offeredTrial;
        private readonly SeaSampler water = new SeaSampler(waves: false);
        private readonly double windToward;

        /// <summary>已完成的双船对照步数。每秒 50 步，最多 15000 步。</summary>
        public int ElapsedTicks { get; private set; }
        /// <summary>满 300 秒后锁定结果，继续调用 Advance 不重新开航。</summary>
        public bool Complete => ElapsedTicks == Duration;
        /// <summary>原船在最后一个完成步的对地速度，米每秒。</summary>
        public double CurrentSpeed => currentTrial.Speed;
        /// <summary>候选船在最后一个完成步的对地速度，米每秒。</summary>
        public double OfferedSpeed => offeredTrial.Speed;
        /// <summary>原船逐步累加的水平路程，含横漂，米。</summary>
        public double CurrentMetres { get; private set; }
        /// <summary>候选船逐步累加的水平路程，含横漂，米。</summary>
        public double OfferedMetres { get; private set; }

        /// <summary>船艏都朝东。8 米每秒恒风，横风吹往北，顺风吹往东。试航固定各自的船况和装载。</summary>
        public SailComparison(HullSurvey current, HullSurvey offered, bool beamReach)
        {
            if (current == null) throw new ArgumentNullException(nameof(current));
            if (offered == null) throw new ArgumentNullException(nameof(offered));
            windToward = beamReach ? 0 : 90;
            currentTrial = Launch(current);
            offeredTrial = Launch(offered);
        }

        private static VesselTrial Launch(HullSurvey survey)
        {
            var trial = new VesselTrial(survey, 0, 0, 90);
            if (trial.Command(VesselCommand.WeighAnchor) != VesselCommandResult.Applied ||
                trial.Command(VesselCommand.Sail, 1) != VesselCommandResult.Applied)
                throw new InvalidOperationException("试航起锚或满帆指令未生效");
            return trial;
        }

        /// <summary>每次至多 512 个对照步。零步暂停，负步拒绝，超出上限或剩余时长时截断。</summary>
        public void Advance(int maxSteps)
        {
            if (maxSteps < 0) throw new ArgumentOutOfRangeException(nameof(maxSteps));
            int count = Math.Min(maxSteps, Math.Min(BatchLimit, Duration - ElapsedTicks));
            for (int i = 0; i < count; i++)
            {
                // 固定试验风帧，不使用现场时刻、岸流、潮位或游戏存档的气象模型。
                var frame = new WeatherFrame(0, ElapsedTicks, WeatherKind.Clear, windToward, 8, 0, 12000, 0);
                CurrentMetres += Move(currentTrial, frame);
                OfferedMetres += Move(offeredTrial, frame);
                ElapsedTicks++;
            }
        }

        private double Move(VesselTrial trial, WeatherFrame frame)
        {
            double x = trial.X, z = trial.Z;
            if (trial.Step(frame, water) != VesselStepResult.Advanced)
                throw new InvalidOperationException("船坞试航步序或平水环境异常");
            double dx = trial.X - x, dz = trial.Z - z;
            return Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
