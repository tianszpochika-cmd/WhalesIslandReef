using System;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Events;
using Whalebone.Systems.Navigation;

namespace Whalebone.Systems.Save
{
    public static partial class SaveSystem
    {
        private static void SettlePatrol(SqliteDb db,Snapshot old,Snapshot draft,FishingBoat ship)
        {
            if (draft.Inspection==null) return;
            var record=draft.Inspection.Last;
            var site=draft.Voyage;
            if (old.Trail==null || record.Leg!=old.Trail.Number || record.VesselType!=ship.ShipTypeId ||
                site.Skiff!=null || !old.Trail.HailWindow(record.Leg,record.VesselType,record.Start))
                throw new InvalidOperationException("巡查与离港航次不一致");
            if (record.Start==site.Tick)
            {
                if (record.Result!=PatrolResult.Hailed || site.Mode!="helm" ||
                    PatrolCutter.InRoads(ship)?.Id!=record.Port || !old.Book.Office.Policy(record.Port,site.Tick).Inspection)
                    throw new InvalidOperationException("无效巡船接触");
                if (old.Ship.Patrol==null) ProtectPassage(db,old,draft);
                return;
            }
            var prior=old.Ship.Patrol;
            if (prior==null || !prior.Last.Open || prior.Last.Leg!=record.Leg || prior.Last.Port!=record.Port ||
                prior.Last.Start!=record.Start || prior.Cases.Count!=draft.Inspection.Cases.Count)
                throw new InvalidOperationException("缺失在先巡查");
            if (record.Decision!=site.Tick) return;
            if (record.Result==PatrolResult.Cleared)
            {
                if (ship.Helm!=HelmSource.Player || !ship.IsAnchored || site.Mode!="helm" ||
                    draft.Ship.PatrolHost.Pieces!=0 || !draft.Ship.PatrolHost.Vessel.IsAnchored)
                    throw new InvalidOperationException("货单与查验结果不一致");
                WitnessInspection(draft,record);
                return;
            }
            var book=old.Book;
            var player=draft.Player;
            var vessel=draft.Ship;
            var cutter=vessel.PatrolHost.Vessel;
            if (prior.Last.Result!=PatrolResult.Hailed || draft.Approved!=null || draft.LoadPlan!=null ||
                draft.Combat!=null || draft.Casualty!=null || site.Mode!="helm" ||
                ship.Helm!=HelmSource.Player || !ship.IsAnchored || !cutter.IsAnchored ||
                site.BerthId!=null || site.Tick!=cutter.LastTick || PatrolCutter.Distance(ship,cutter)>19 ||
                !old.Trail.SearchWindow(record.Leg,site.Tick,book.Count))
                throw new InvalidOperationException("登检现场已变化");
            MarketStore.RequireSameAssets(old.Player,old.Ship,player,vessel);
            MarketStore.RequirePostingCursor(db,book,player,site);
            if (book.Office.Entries==0 && book.Office.UsesReservedKey(player.Reputation))
                throw new InvalidOperationException("旧声望字段未转换");
            if (!draft.PassageBackup) ProtectPassage(db,old,draft);
            long day=MarketRulesV1.DayAt(site.Tick);
            book.Advance(day);
            var policy=book.Office.Policy(record.Port,site.Tick);
            var hold=VesselLoading.Describe(vessel.Id,RefitRules.Slots(vessel.ShipTypeId,vessel.Installed),
                vessel.Hull,vessel.HullMax,vessel.Cargo,vessel.ShipTypeId,vessel.Installed);
            var context=new TradeContext(player.Id,player.Id,book.Revision,site.Tick,day,true,player.Money,hold,
                book.Port(record.Port)).ObserveWeather(site.Seed,vessel.Climate,policy,false);
            var penalty=record.Result==PatrolResult.Paid?SearchPenalty.Fine:SearchPenalty.Custody;
            var q=Market.QuoteAt(context,TradeSide.Sell,policy.Embargo,record.Units,true,penalty).Quote;
            if (q==null || q.Fine!=record.Amount || !q.Seized || q.Warrant.Authority!=record.Flag ||
                Market.Prepare(context,record.Receipt,q,out var post).Status!=TradeStatus.Ready)
                throw new InvalidOperationException("海上查验与当时港令不符");
            var plan=new VesselLoading(ship,post,vessel.Cargo,vessel.Hull,vessel.HullMax);
            draft.Approved=post;
            draft.LoadPlan=plan;
            draft.Voyage=ReplaceHold(site,plan);
            book.Record(post.Receipt);
            MarketStore.Write(db,player.Id,book,post.Receipt);
            WitnessInspection(draft,record);
        }

        // 只记录已裁决的决定。减免、缴罚和留置的结果不由船员台词产生。
        private static void WitnessInspection(Snapshot draft,PatrolCase result)
        {
            var place=result.Port==Goods.Town?"圣玛格丽特港":"海湾渔村";
            var detail=result.Result switch
            {
                PatrolResult.Cleared=>"船长出示货单，巡船核准放行，货物完好。",
                PatrolResult.Paid=>$"巡船查扣 {result.Units} 件货物，船长付了 {result.Amount} 银币罚金。",
                PatrolResult.Held=>$"巡船查扣 {result.Units} 件货物，船长选择留船等候，未缴罚金。",
                _=>throw new InvalidOperationException("未裁决登检")
            };
            draft.Crew=draft.Crew.ConvertAll(member=>
            {
                if (!draft.Ship.CrewIds.Contains(member.Id)) return member;
                var copy=new CrewMember(member.Capture());
                copy.Memory.RecordEvent("customs_inspection",place+"外海。"+detail,.83f);
                return copy;
            });
        }

        private static void PreparePatrol(Snapshot state,Snapshot old)
        {
            var host=state.Ship.PatrolHost;
            if (host==null && (state.Inspection!=null || old.Ship.Patrol?.Last.Open==true &&
                !MarketStore.SameVoyage(old.Voyage,state.Voyage)))
                throw new InvalidOperationException("活动巡船未绑定");
            var next=host==null?old.Ship.Patrol:host.Freeze(state.Voyage,state.Inspection);
            if (next?.Last.Open==true &&
                (state.Combat!=null || state.Exchange!=null || state.Refit!=null || state.Payroll!=null ||
                 state.ApprovedRoster!=null || state.SeaOrder!=null || state.Muster!=null ||
                 state.Approved!=null && state.Approved.Receipt.Quote.Search==SearchPenalty.None))
                throw new InvalidOperationException("登检期间不能另行结算");
            state.PatrolPlan=next;
        }

        private static bool SamePatrol(Snapshot expected,Snapshot read)
        {
            var a=expected.PatrolPlan;
            var b=read.Ship.Patrol;
            if (a==null || b==null) return a==b;
            string Stamp(PatrolJournal journal)=>(string)PatrolStore.Encode(journal,read.Player.Id,read.Ship.Id,read.Voyage)["check"];
            return Stamp(a)==Stamp(b);
        }

        private static void PublishPatrol(Snapshot state)
        {
            var ship=state.Ship;
            ship.Patrol=state.PatrolPlan;
            ship.PatrolLeg=ship.SeaKey==null?0:state.Trail.Number;
            if (state.Inspection!=null && state.Approved!=null)
            {
                state.Approved.PublishBalance(ref state.Player.Money);
                state.LoadPlan.Publish(ref ship.Hull,ref ship.Cargo);
            }
            if (state.Inspection!=null && state.Inspection.Last.Decision==state.Voyage.Tick)
                foreach (var member in GameState.CrewAgents)
                {
                    if (!ship.CrewIds.Contains(member.Id)) continue;
                    var witnessed=state.Crew.Find(c=>c.Id==member.Id);
                    member.Memory.Restore(witnessed.Memory.ExportSnapshot());
                }
            ship.PatrolHost?.Published(state.PatrolPlan);
        }
    }
}
