using System;
using Whalebone.Systems.Ecology;

namespace Whalebone.Systems.Survival
{
    /// <summary>动作值写入补给记录。新增动作只能追加新值。</summary>
    public enum SupplyAction { Water = 1, Fruit, Wood, Fish, Light, Cook, Extinguish, Craft, Torch }

    /// <summary>Ready 只表示当前允许。Applied 才有新提交，Replay 是原操作的成功回执。</summary>
    public enum SupplyStatus
    {
        Ready, Applied, Replay, Invalid, Unavailable, WrongPlace, AnchorFirst, Rain, Empty, Full, Cooldown,
        NeedWood, NeedFish, NeedFire, AlreadyLit, Conflict, SaveFailed, BackupFailed, AlreadyCrafted
    }

    /// <summary>单次操作结果。Amount 是实际取得、烹成或使用的件数，回执不重复发放。</summary>
    public readonly struct SupplyResult
    {
        public SupplyStatus Status { get; }
        public int Amount { get; }
        public SupplyView View { get; }

        internal SupplyResult(SupplyStatus status, int amount = 0, SupplyView view = null)
        {
            Status = status;
            Amount = amount;
            View = view;
        }
    }

    /// <summary>容器容量与时限。所有时间使用 50 Hz 物理步，不使用系统日期。</summary>
    public static class SupplyRules
    {
        public const int WaterMax = 40, FoodMax = 40, FruitMax = 8, FishMax = 6, WoodMax = 10;
        public const int WaterSourceMax = ReefPatch.Spring, FruitSourceMax = ReefPatch.Grove, WoodSourceMax = ReefPatch.Brush;
        public const int FireTicks = 3000, TorchTicks = 4500, FishCooldown = 1500, GatherCooldown = ReefPatch.Delay;
        public const int WaterInterval = 30000, FoodInterval = 60000, FruitLife = 120000, FishLife = 60000;
        public const int CraftWood = 2, CookYield = 2, RetryDelay = 500;
        public const double SpringX = ReefPatch.X, SpringY = ReefPatch.Y, SpringZ = ReefPatch.Z;
        public const double SpringRadius = ReefPatch.Radius, SpringHeight = ReefPatch.Height;
    }

    /// <summary>不可变的现场预览。不持有可写背包、货物、船员或船体。</summary>
    public sealed class SupplyView
    {
        public int Water { get; }
        public int Food { get; }
        public int Fruit { get; }
        public int Fish { get; }
        public int Wood { get; }
        public int People { get; }
        public int WaterLeft { get; }
        public int FruitLeft { get; }
        public int WoodLeft { get; }
        public int WaterYield => ReefPatch.WaterYield(Tool);
        public int FruitYield => ReefPatch.FruitYield(Tool);
        public int WoodYield => ReefPatch.WoodYield(Tool);
        public int WaterDebt { get; }
        public int FoodDebt { get; }
        public long Tick { get; }
        public long NextWaterTick { get; }
        public long NextFoodTick { get; }
        public long NextRefreshTick { get; }
        public long FruitExpires { get; }
        public long FishExpires { get; }
        public long FireUntil { get; }
        public long TorchUntil { get; }
        public long NextFishTick { get; }
        public long NextGatherTick { get; }
        public long NextDueTick { get; }
        public long WaterMissed { get; }
        public long FoodMissed { get; }
        public long Spoiled { get; }
        public bool Fire => FireUntil > Tick;
        public bool Torch => TorchUntil > Tick;
        public bool Thirsty => WaterDebt > 0;
        public bool Hungry => FoodDebt > 0;
        public bool CanSprint => !Hungry && !Thirsty;
        public double OarPower => Thirsty && Hungry ? .55 : Thirsty ? .70 : Hungry ? .85 : 1;
        public bool Tool { get; }
        public bool AtSpring { get; }
        public bool Anchored { get; }
        public bool OnDeck { get; }
        public bool Raining { get; }

        internal SupplyView(SupplyState state, long tick, bool spring, bool deck, bool anchored, bool raining)
        {
            Tick = tick;
            AtSpring = spring;
            OnDeck = deck;
            Anchored = anchored;
            Raining = raining;
            Water = state.Water;
            Food = state.Food;
            Fruit = state.Fruit;
            Fish = state.Fish;
            Wood = state.Wood;
            People = state.People;
            WaterLeft = state.Patch.Water;
            FruitLeft = state.Patch.Fruit;
            WoodLeft = state.Patch.Wood;
            NextWaterTick = state.NextWater;
            NextFoodTick = state.NextFood;
            NextRefreshTick = state.Patch.NextRefresh <= tick && state.Patch.Water == SupplyRules.WaterSourceMax &&
                state.Patch.Fruit == SupplyRules.FruitSourceMax && state.Patch.Wood == SupplyRules.WoodSourceMax
                ? ReefPatch.RefreshAfter(tick) : state.Patch.NextRefresh;
            FruitExpires = state.FruitExpires;
            FishExpires = state.FishExpires;
            FireUntil = state.FireUntil;
            TorchUntil = state.TorchUntil;
            NextFishTick = state.NextFish > tick ? state.NextFish : 0;
            NextGatherTick = state.Patch.NextGather > tick ? state.Patch.NextGather : 0;
            NextDueTick = state.NextDue;
            WaterDebt = state.WaterDebt;
            FoodDebt = state.FoodDebt;
            WaterMissed = state.WaterMissed;
            FoodMissed = state.FoodMissed;
            Spoiled = state.Spoiled;
            Tool = state.Tool;
        }

        public bool CanExecute(SupplyAction action) => Check(action) == SupplyStatus.Ready;

        /// <summary>只解释这一帧的条件。提交时要在同一事务内用真实角色重新校验。</summary>
        public SupplyStatus Check(SupplyAction action)
        {
            if (action < SupplyAction.Water || action > SupplyAction.Torch) return SupplyStatus.Invalid;
            if (action == SupplyAction.Fish)
            {
                if (!OnDeck) return SupplyStatus.WrongPlace;
                if (!Anchored) return SupplyStatus.AnchorFirst;
                if (Fish >= SupplyRules.FishMax) return SupplyStatus.Full;
                return NextFishTick > Tick ? SupplyStatus.Cooldown : SupplyStatus.Ready;
            }
            if (!AtSpring) return SupplyStatus.WrongPlace;
            if (!Anchored) return SupplyStatus.AnchorFirst;
            switch (action)
            {
                case SupplyAction.Water: return Gather(WaterLeft, Water, SupplyRules.WaterMax);
                case SupplyAction.Fruit: return Gather(FruitLeft, Fruit, SupplyRules.FruitMax);
                case SupplyAction.Wood: return Gather(WoodLeft, Wood, SupplyRules.WoodMax);
                case SupplyAction.Craft:
                    if (Tool) return SupplyStatus.AlreadyCrafted;
                    return Wood < SupplyRules.CraftWood ? SupplyStatus.NeedWood : SupplyStatus.Ready;
                case SupplyAction.Extinguish: return Fire ? SupplyStatus.Ready : SupplyStatus.NeedFire;
                case SupplyAction.Light:
                case SupplyAction.Torch:
                    if (Raining) return SupplyStatus.Rain;
                    if (action == SupplyAction.Light ? Fire : Torch) return SupplyStatus.AlreadyLit;
                    if (action == SupplyAction.Torch && !Fire) return SupplyStatus.NeedFire;
                    return Wood == 0 ? SupplyStatus.NeedWood : SupplyStatus.Ready;
                case SupplyAction.Cook:
                    if (Raining) return SupplyStatus.Rain;
                    if (!Fire) return SupplyStatus.NeedFire;
                    if (Fish == 0) return SupplyStatus.NeedFish;
                    return Food + SupplyRules.CookYield > SupplyRules.FoodMax + FoodDebt ? SupplyStatus.Full : SupplyStatus.Ready;
                default: return SupplyStatus.Invalid;
            }
        }

        private SupplyStatus Gather(int left, int current, int max)
        {
            if (current >= max) return SupplyStatus.Full;
            if (left <= 0) return SupplyStatus.Empty;
            return NextGatherTick > Tick ? SupplyStatus.Cooldown : SupplyStatus.Ready;
        }
    }
}
