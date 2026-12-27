using System;

namespace Whalebone.Systems.Combat
{
    internal readonly struct LoadingSlot
    {
        public readonly Ammunition Round;
        public readonly int Progress, Required;
        public bool Ready => Required > 0 && Progress == Required;

        internal LoadingSlot(Ammunition round, int progress, int required)
        {
            Round = round;
            Progress = progress;
            Required = required;
        }

        internal LoadingSlot Advance() => Round == Ammunition.Empty || Ready ? this :
            new LoadingSlot(Round, Progress + 1, Required);
    }

    // StockDelta 只表示散存件数的预期变化。实际货物和人员均不在本模块写入。
    internal readonly struct BatteryChange
    {
        public readonly BatteryState Next;
        public readonly Verdict Status;
        public readonly Ammunition Round;
        public readonly int StockDelta, FiredMask, HitMask;
        public int Spent => Count(FiredMask);
        public int Hits => Count(HitMask);

        internal BatteryChange(BatteryState next, Verdict status, Ammunition round = Ammunition.Empty,
            int stock = 0, int fired = 0, int hit = 0)
        {
            Next = next;
            Status = status;
            Round = round;
            StockDelta = stock;
            FiredMask = fired;
            HitMask = hit;
        }

        private static int Count(int bits)
        {
            int n = 0;
            for (; bits != 0; bits &= bits - 1) n++;
            return n;
        }
    }

    /// <summary>
    /// 单一战局和船只的不可变试算状态。每步先 Advance，再尝试命令。
    /// 只有外部所有者接受该步全部变化后，才可将 Next 作为接下来的状态。
    /// </summary>
    internal sealed class BatteryState
    {
        private const int MaximumPositions = 24;
        private readonly LoadingSlot[] slots;
        private readonly GunPost[] crew;
        private readonly bool commanded;
        public long Tick { get; }
        public long LastSequence { get; }
        public bool Boarding { get; }
        public int Cannons => slots.Length;
        public int LoadedCount
        {
            get
            {
                int n = 0;
                foreach (var slot in slots) if (slot.Ready) n++;
                return n;
            }
        }

        public LoadingSlot this[int position] => slots[position];
        public static Broadside Side(int position) => position >= 0 && position < MaximumPositions
            ? (position % 2 == 0 ? Broadside.Port : Broadside.Starboard)
            : throw new ArgumentOutOfRangeException(nameof(position));

        private BatteryState(long tick, LoadingSlot[] positions, GunPost[] posts, bool boarding,
            long sequence, bool used)
        {
            Tick = tick;
            slots = positions;
            crew = posts;
            Boarding = boarding;
            LastSequence = sequence;
            commanded = used;
        }

        // 试验只创建空炮膛。limit 来自已确认的船型，installed 来自实装清单。
        public static BatteryState Start(long tick, int limit, int installed)
        {
            if (tick < 0 || tick == long.MaxValue) throw new ArgumentOutOfRangeException(nameof(tick));
            if (limit < 0 || limit > MaximumPositions) throw new ArgumentOutOfRangeException(nameof(limit));
            if (installed < 0 || installed > limit) throw new ArgumentOutOfRangeException(nameof(installed));
            return new BatteryState(tick, new LoadingSlot[installed], new GunPost[installed], false, 0, false);
        }

        // 仅恢复已核验的炮位。加载当步禁止再次下令，下一步重新从真实值更取得人员。
        internal static BatteryState Resume(long tick, int limit, LoadingSlot[] saved, long sequence)
        {
            if (saved == null || tick < 0 || tick == long.MaxValue || limit < 0 || limit > MaximumPositions ||
                saved.Length > limit || sequence < 0 || sequence == long.MaxValue)
                throw new FormatException("炮位清单或动作序号无效");
            foreach (var slot in saved)
            {
                if (slot.Round == Ammunition.Empty ? slot.Progress != 0 || slot.Required != 0 :
                    !ValidRound(slot.Round) || slot.Required != 300 && slot.Required != 400 ||
                    slot.Progress < 0 || slot.Progress > slot.Required)
                    throw new FormatException("装填进度与弹种不匹配");
            }
            return new BatteryState(tick, (LoadingSlot[])saved.Clone(), new GunPost[saved.Length], false, sequence, true);
        }

        public BatteryChange Advance(long tick, ReadOnlySpan<GunPost> posts, bool boarding)
        {
            if (tick == long.MaxValue || tick != Tick + 1) return Reject(Verdict.BadTick);
            if (posts.Length != Cannons) return Reject(Verdict.BadCrew);
            LoadingSlot[] changed = null;
            for (int i = 0; i < Cannons; i++)
            {
                var post = posts[i];
                if (!post.Valid) return Reject(Verdict.BadCrew);
                if (post.Member == 0) continue;
                for (int j = 0; j < i; j++)
                    if (posts[j].Member == post.Member) return Reject(Verdict.BadCrew);
                if (boarding || slots[i].Round == Ammunition.Empty || slots[i].Ready) continue;
                changed ??= (LoadingSlot[])slots.Clone();
                changed[i] = slots[i].Advance();
            }
            // 不可变快照之间仅共享未变化的内部数组。绝不持有调用方的人员数组。
            bool same = true;
            for (int i = 0; i < Cannons; i++)
                if (posts[i].Member != crew[i].Member || posts[i].Skill != crew[i].Skill ||
                    posts[i].Fatigue != crew[i].Fatigue) { same = false; break; }
            var next = new BatteryState(tick, changed ?? slots, same ? crew : posts.ToArray(),
                boarding, LastSequence, false);
            return new BatteryChange(next, Verdict.Accepted);
        }

        public BatteryChange Load(long tick, long sequence, int position, Ammunition round, int available)
        {
            Verdict guard = Check(tick, sequence);
            if (guard != Verdict.Accepted) return Reject(guard);
            if (!ValidRound(round)) return Reject(Verdict.BadRound);
            if (position < 0 || position >= Cannons) return Reject(Verdict.BadPosition);
            if (crew[position].Member == 0) return Reject(Verdict.Vacant);
            if (slots[position].Round != Ammunition.Empty) return Reject(Verdict.Occupied);
            if (available <= 0) return Reject(Verdict.NoStock);
            var changed = (LoadingSlot[])slots.Clone();
            changed[position] = new LoadingSlot(round, 0, crew[position].Fatigue < 75 ? 300 : 400);
            return new BatteryChange(Applied(sequence, changed), Verdict.Accepted, round, -1);
        }

        public BatteryChange Unload(long tick, long sequence, int position, bool room)
        {
            Verdict guard = Check(tick, sequence);
            if (guard != Verdict.Accepted) return Reject(guard);
            if (position < 0 || position >= Cannons) return Reject(Verdict.BadPosition);
            if (crew[position].Member == 0) return Reject(Verdict.Vacant);
            var round = slots[position].Round;
            if (round == Ammunition.Empty) return Reject(Verdict.Empty);
            if (!room) return Reject(Verdict.NoRoom);
            var changed = (LoadingSlot[])slots.Clone();
            changed[position] = default;
            return new BatteryChange(Applied(sequence, changed), Verdict.Accepted, round, 1);
        }

        public BatteryChange Fire(long tick, long sequence, Broadside side, Ammunition round, in GameSight sight)
        {
            Verdict guard = Check(tick, sequence);
            if (guard != Verdict.Accepted) return Reject(guard);
            if (!ValidRound(round)) return Reject(Verdict.BadRound);
            if (side != Broadside.Port && side != Broadside.Starboard) return Reject(Verdict.BadPosition);
            int fired = 0, hit = 0;
            bool vacant = false;
            for (int i = 0; i < Cannons; i++)
            {
                if (Side(i) != side || !slots[i].Ready || slots[i].Round != round) continue;
                if (crew[i].Member == 0) { vacant = true; continue; }
                var outcome = Gunnery.Evaluate(tick, side, crew[i], sight);
                if (outcome.Status != Verdict.Accepted) return Reject(outcome.Status);
                fired |= 1 << i;
                if (outcome.Hit) hit |= 1 << i;
            }
            if (fired == 0) return Reject(vacant ? Verdict.Vacant : Verdict.NoMatch);
            var changed = (LoadingSlot[])slots.Clone();
            for (int i = 0; i < Cannons; i++)
                if ((fired & (1 << i)) != 0) changed[i] = default;
            return new BatteryChange(Applied(sequence, changed), Verdict.Accepted, round, 0, fired, hit);
        }

        private Verdict Check(long tick, long sequence)
        {
            if (tick != Tick) return Verdict.BadTick;
            if (sequence <= LastSequence || sequence == long.MaxValue) return Verdict.OldCommand;
            if (commanded) return Verdict.Busy;
            return Boarding ? Verdict.Boarding : Verdict.Accepted;
        }

        private static bool ValidRound(Ammunition round) =>
            round == Ammunition.Solid || round == Ammunition.Chain || round == Ammunition.Grape;

        private BatteryState Applied(long sequence, LoadingSlot[] changed) =>
            new BatteryState(Tick, changed, crew, Boarding, sequence, true);

        private BatteryChange Reject(Verdict reason) => new BatteryChange(this, reason);
    }
}
