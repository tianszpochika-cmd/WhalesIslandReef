using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Whalebone.Systems.Combat;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    public static partial class SaveSystem
    {
        private static VoyageSnapshot ReplaceHold(VoyageSnapshot frame,VesselLoading load) =>
            new VoyageSnapshot(frame.Seed,frame.Tick,load.Snapshot,frame.Mode,frame.X,frame.Y,frame.Z,frame.Yaw);

        // 先用本步船损的投影，再依次过账弹药与战果。任何拒绝均回滚到同一份原库。
        private static void SettleEncounter(SqliteDb db,Snapshot old,Snapshot draft,FishingBoat vessel)
        {
            var unit=draft.Combat;
            if (unit==null) return;
            var data=unit.Next;
            if (old.Trail==null || data.Id!=EncounterStore.Passage(old.Trail) ||
                old.Book.SeaClosed(data.Id) && data.Result!=BattleOutcome.Wreck ||
                draft.Voyage.Mode=="shore" || draft.Voyage.Skiff!=null ||
                draft.Voyage.Tick!=data.Battle.Tick || data.Battle.Id!=data.Id)
                throw new InvalidDataException("战局不在出港航次中");
            if (old.Ship.Encounter?.Id!=data.Id)
            {
                if (unit.Change!=null || data.Started!=draft.Voyage.Tick)
                    throw new InvalidDataException("缺少发现步骤");
                if (!draft.PassageBackup) ProtectPassage(db,old,draft);
            }
            if (unit.Change==null) return;
            var effect=unit.Change;
            var ship=draft.Ship.ForPosting(draft.LoadPlan);
            var frame=draft.Voyage;
            var shot=effect.PlayerShot;
            if (shot.Spent>0)
            {
                draft.SeaOrder=MarketStore.PostSea(db,old.Book,draft.Player,ship,old.Trail,frame,
                    unit.FireId,SeaTrade.Fire,data.Id,shot.Round==Ammunition.Solid?shot.Spent:0,
                    shot.Round==Ammunition.Chain?shot.Spent:0,shot.Round==Ammunition.Grape?shot.Spent:0,ship.Cargo);
            }
            if (data.Result!=BattleOutcome.None && data.Result!=BattleOutcome.Wreck)
            {
                var kind=data.Result switch
                {
                    BattleOutcome.Defeat=>SeaTrade.Defeat,
                    BattleOutcome.Surrender=>SeaTrade.Surrender,
                    BattleOutcome.Prize=>SeaTrade.Prize,
                    BattleOutcome.Release=>SeaTrade.Release,
                    BattleOutcome.Escape=>SeaTrade.Escape,
                    _=>throw new InvalidOperationException("无效战果")
                };
                var goods=SeaReceipt.Transfer(kind,ship.ShipTypeId,ship.Installed,ship.Cargo);
                draft.SeaOrder=MarketStore.PostSea(db,old.Book,draft.Player,ship,old.Trail,frame,unit.FinishId,kind,
                    data.Id,0,0,0,goods);
                int units=draft.SeaOrder.Transferred.Values.Sum();
                data.PrizeUnits=kind==SeaTrade.Prize?units:0;
                data.GivenUnits=kind==SeaTrade.Prize?0:units;
                if (units!=0)
                {
                    draft.LoadPlan=new VesselLoading(vessel,ship.Hull,goods);
                    draft.Voyage=ReplaceHold(frame,draft.LoadPlan);
                }
            }
            for(int i=0;i<draft.Crew.Count;i++)
            {
                var actor=draft.Crew[i];
                bool hurt=effect.PlayerInjured.Contains(actor.Id);
                if (!hurt && data.Active) continue;
                var after=new CrewMember(actor.Capture());
                if (hurt) after.Stats.WoundInBattle();
                if (!data.Active)
                {
                    var text=data.Result switch
                    {
                        BattleOutcome.Prize=>$"接受红旗船投降，收下 {data.PrizeUnits} 件货物。",
                        BattleOutcome.Surrender or BattleOutcome.Defeat=>$"红旗船带走了 {data.GivenUnits} 件货物。",
                        BattleOutcome.Wreck=>"交锋中失去船只，等候救援。",
                        BattleOutcome.Release=>"放过了红旗船。",
                        _=>"摆脱红旗船的追逐。"
                    };
                    after.Memory.RecordEvent("sea_encounter",text,.85f);
                }
                draft.Crew[i]=after;
            }
        }

        private static void PrepareEncounter(Snapshot draft,Snapshot old)
        {
            var ship=draft.Ship;
            var host=ship.SeaHost;
            if (!ship.Magazine.Same(old.Ship.Magazine) || ship.Cannons!=old.Ship.Cannons ||
                ship.LoadedCount!=old.Ship.LoadedCount)
                throw new InvalidOperationException("专用舱或装填记录已变化");
            if (draft.Combat!=null && host==null)
                throw new InvalidOperationException("无人主持的战局不能过账");
            var record=host==null ? old.Ship.Encounter : host.Freeze(draft.Voyage,draft.Combat);
            if (old.Ship.Encounter?.Active==true && host==null && !MarketStore.SameVoyage(old.Voyage,draft.Voyage))
                throw new InvalidOperationException("未恢复的战局无法独立推进");
            if (record?.Active==true && (draft.Approved!=null || draft.ApprovedRoster!=null || draft.Exchange!=null ||
                draft.Refit!=null || draft.Payroll!=null || draft.Muster!=null || draft.SeaOrder?.AtPort==true ||
                EncounterStore.Passage(draft.Trail)!=record.Id))
                throw new InvalidOperationException("交锋期间不可更换船舶、名册或交割货物");
            if (draft.SeaOrder?.AtPort==true && (draft.Combat!=null || draft.Payroll!=null || draft.Refit!=null ||
                draft.Exchange!=null || draft.Casualty!=null || draft.LoadPlan!=null || draft.Approved!=null))
                throw new InvalidOperationException("专用舱不得与其他工单混合");
            draft.SeaPlan=record;
        }

        private static bool SameEncounter(Snapshot draft,Snapshot read)
        {
            var a=draft.SeaPlan;
            var b=read.Ship.Encounter;
            if (a==null || b==null) return a==b;
            string Stamp(SeaRecord value)=>
                (string)EncounterStore.Encode(value,read.Player.Id,read.Ship.Id,read.Voyage)["check"];
            return Stamp(a)==Stamp(b);
        }

        private static void PublishSea(Snapshot draft)
        {
            var ship=draft.Ship;
            ship.Encounter=draft.SeaPlan;
            ship.SeaKey=EncounterStore.Passage(draft.Trail);
            if (draft.Muster!=null) draft.Muster.Muster();
            if (draft.Combat!=null)
            {
                ship.Magazine=draft.AfterLocker;
                var effect=draft.Combat.Change;
                if (effect!=null)
                {
                    foreach (var actual in GameState.CrewAgents)
                    {
                        if (effect.PlayerInjured.Contains(actual.Id)) actual.Stats.WoundInBattle();
                        if (effect.Outcome!=BattleOutcome.None)
                            actual.Memory.Restore(draft.Crew.Find(c=>c.Id==actual.Id).Memory.ExportSnapshot());
                    }
                }
                ship.SeaHost.Published(draft.Combat);
            }
        }
    }
}
