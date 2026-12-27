using UnityEngine;
using UnityEngine.InputSystem;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Combat;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay
{
    public sealed partial class HarborVoyage
    {
        private SaveSystem.SavedSeaHost action;
        private SaveSystem.SavedTradeHost armory;
        private HarborRival rival;
        private EngagementPanel orders;
        private OutfitOffer price, authorized;
        private bool give, observed;
        private int leftPage=-1, selectedGun;
        private long seenCommand, seenShot=-1, seenReturn=-1;
        private float enableAt, refreshOrders;
        private string feedback;
        internal bool Engaged=>action?.Active==true || action?.Waiting==true;
        internal Transform ContactInSight=>ManifestOpen && patrol.Active && cutter?.Root &&
            patrol.Range<=clock.Current.Visibility ? cutter.Root :
            BattleOpen && action?.Active==true && rival?.Root &&
            action.Read()?.Visible==true ? rival.Root : null;
        private bool BattleOpen=>orders?.Visible==true;
        private bool BattleLock=>BattleOpen || leftPage==Time.frameCount;

        private void BindEncounter()
        {
            action=SaveSystem.OpenSeaHost(boat,clock,book.Watch);
            if (market) armory=SaveSystem.OpenTradeHost(boat,Capture,market.ArmoryPort);
        }

        private bool BattleEscape()
        {
            if (!BattleLock) return false;
            CloseOrders();
            return true;
        }

        private void CloseOrders()
        {
            if (!BattleOpen) return;
            orders.Hide();
            armory?.CancelOutfit();
            authorized=price=null;
            give=false;
            leftPage=Time.frameCount;
            if (instruments) instruments.SetMapVisible(false);
            Neutralize();
        }

        private bool OrdersInput()
        {
            if (action==null) return false;
            var keys=Keyboard.current;
            bool toggle=keys!=null && keys.vKey.wasPressedThisFrame;
            if (BattleOpen)
            {
                if (HullBlocked) { CloseOrders(); return false; }
                if (toggle || !Application.isFocused) CloseOrders();
                else if (!InputBlocked && keys!=null && keys.f5Key.wasPressedThisFrame && !action.Waiting && authorized==null)
                    feedback=SaveProgress()?T("已保存交锋进度","Progress saved"):T("保存失败","Unable to save");
                Neutralize();
                return true;
            }
            if (InputBlocked || Away || CapturingInput) return false;
            if (Engaged && keys!=null && (keys.kKey.wasPressedThisFrame || keys.fKey.wasPressedThisFrame))
            {
                instruments.NotifyText(T("先结束交锋，再交易或放艇。","End the encounter before trading or launching."));
                Neutralize();
                return true;
            }
            if (!toggle) return false;
            Neutralize();
            if (!Engaged && sloop!=null && market && market.ArmoryPort()!=null && book.Register())
                price=armory?.ReviewOutfit(false);
            selectedGun=0;
            feedback="";
            orders??=new EngagementPanel(ChooseOrder);
            instruments.SetMapVisible(true);
            PresentOrders();
            return true;
        }

        private void PresentOrders()
        {
            if (price!=null && (!price.Current || price.Expires<=Tick))
            {
                authorized=null;
                armory?.CancelOutfit();
                price=armory?.ReviewOutfit(false);
                feedback=T("工单已过期，请复核。","Order expired. Review again.");
            }
            orders.Display(action,selectedGun,price,authorized!=null,give,
                Time.unscaledTime>=enableAt,action.CanChangePost,feedback);
            refreshOrders=Time.unscaledTime+.065f;
        }

        private void ChooseOrder(string key)
        {
            if (!BattleOpen || InputBlocked || unusable || HullBlocked || action.Waiting) return;
            feedback="";
            if (key=="Close") { CloseOrders(); return; }
            if (!action.Active) Outfit(key);
            else Command(key);
            if (BattleOpen && !unusable) PresentOrders();
        }

        private void Outfit(string key)
        {
            if (key=="Post" && authorized==null)
            {
                if (action.ChangePost()==SeaDecision.Saved)
                {
                    captain.RefreshHands();
                    crewPanel.RefreshRoster();
                    if (price!=null) price=armory?.ReviewOutfit(false);
                    feedback=T("换岗已保存","Duty change saved");
                }
                else feedback=T("未能换岗。检查锚泊与船员状态。","Check your anchor and crew.");
            }
            else if (key=="Order")
            {
                if (authorized==null)
                {
                    price=authorized=armory?.ReviewOutfit(true);
                    if (authorized?.Available!=true) authorized=null;
                    enableAt=Time.unscaledTime+.45f;
                }
                else { armory?.CancelOutfit(); authorized=null; }
            }
            else if (key=="Confirm" && authorized!=null && Time.unscaledTime>=enableAt)
            {
                var order=authorized;
                authorized=null;
                if (armory.AcceptOutfit(order)==DeliveryResult.Applied)
                {
                    CloseOrders();
                    BoardNewShip();
                    return;
                }
                price=armory.ReviewOutfit(false);
                feedback=T("未扣款。请在柜台前重新核对。","No charge. Review at the counter.");
            }
        }

        private void Command(string key)
        {
            var v=action.Read();
            if (v==null) return;
            if (key=="Yield") { enableAt=Time.unscaledTime+.45f; give=true; return; }
            if (key=="Back") { give=false; return; }
            if (key=="Give" && (!give || Time.unscaledTime<enableAt || v.EnemySurrendered)) return;
            if (key=="Port" || key=="Starboard")
            {
                selectedGun=key=="Port"?0:1;
                if (selectedGun>=v.Slots.Count || v.Slots[selectedGun].Staffed) return;
            }
            if (key=="Fire" && selectedGun>=v.Slots.Count) return;
            var ammo=key switch
            {
                "Fire"=>v.Slots[selectedGun].Round,
                "Solid"=>Ammunition.Solid, "Chain"=>Ammunition.Chain, "Grape"=>Ammunition.Grape,
                _=>Ammunition.Empty
            };
            var intent=key switch
            {
                "Port" or "Starboard"=>BattleAction.Assign,
                "Fire"=>BattleAction.Fire, "Unload"=>BattleAction.Unload,
                "Solid" or "Chain" or "Grape"=>BattleAction.Load,
                "Retreat"=>BattleAction.Retreat, "Board"=>BattleAction.Board,
                "Steady"=>BattleAction.Steady, "Give"=>BattleAction.Surrender,
                "Take"=>BattleAction.Accept, "Release"=>BattleAction.Release,
                _=>BattleAction.None
            };
            int at=intent>=BattleAction.Assign && intent<=BattleAction.Fire ? selectedGun : 0;
            if (action.Request(intent,at,ammo)!=SeaDecision.Ready)
                feedback=T("命令未送达","Order unavailable");
        }

        private string OutcomeText()=>action.Result switch
        {
            BattleOutcome.Prize=>T($"已接收朗姆酒 {action.PrizeUnits} 件",$"Took {action.PrizeUnits} rum"),
            BattleOutcome.Release=>T("已放行红旗船","Passage granted"),
            BattleOutcome.Surrender or BattleOutcome.Defeat=>
                T($"交锋结束，失去货物 {action.GivenUnits} 件",$"Lost {action.GivenUnits} cargo"),
            BattleOutcome.Wreck=>T("船只沉没，按 H 求救","Ship lost. H for rescue"),
            _=>T("已摆脱追逐","Pursuit ended")
        };

        private void DrawEncounter()
        {
            if (action==null) return;
            if (observed!=action.Active)
            {
                observed=action.Active;
                CloseOrders();
                feedback="";
                instruments.NotifyText(observed?T("发现红旗船！按 V 应战或交货，转舵可避开。","Red pennant! V for orders or steer clear."):OutcomeText());
                if (!observed) book.RefreshPassage();
            }
            instruments.BattleHint=observed?T("V 海上交锋    ·    空格 抛锚 / 起锚    ·    H 船况    ·    F5 保存",
                "V Action    ·    Space Anchor    ·    H Hull    ·    F5 Save"):
                action.NearWatch?T("东侧有红旗船出没。可转向避开，按 V 查看戒备。","Red pennant to the east. Steer clear or press V."):null;
            if (action.Opponent!=null && market && market.TransferModel)
            {
                rival??=new HarborRival(market.TransferModel,captain.SailorVisual,captain.StandAnimation);
                bool colors=observed?action.Read()?.EnemySurrendered==true:
                    action.Result is BattleOutcome.Prize or BattleOutcome.Release;
                rival.Draw(action.Opponent,clock.Current,colors,!observed);
                if (action.EnemyShotTick>seenReturn)
                {
                    seenReturn=action.EnemyShotTick;
                    rival.Volley(rival.Root,transform,action.EnemyFired,action.EnemyHit,seenReturn);
                    feedback=action.EnemyHit!=0?T("我船中弹，H 查看船况","Hit taken. H for damage"):T("敌方落空","Enemy missed");
                }
                if (action.PlayerShotTick>seenShot)
                {
                    seenShot=action.PlayerShotTick;
                    rival.Volley(transform,rival.Root,action.PlayerFired,action.PlayerHit,seenShot);
                    feedback=action.PlayerHit!=0?T("命中","Hit"):T("落空","Miss");
                }
            }
            if (seenCommand!=action.ChangeNumber)
            {
                seenCommand=action.ChangeNumber;
                if (action.LastVerdict!=Verdict.Accepted)
                    feedback=T("命令未执行。请复核岗位、时机和射界。","Check crew, timing and firing arc.");
                refreshOrders=0;
            }
            if (HullBlocked) CloseOrders();
            if (BattleOpen && Time.unscaledTime>=refreshOrders) PresentOrders();
        }
    }
}
