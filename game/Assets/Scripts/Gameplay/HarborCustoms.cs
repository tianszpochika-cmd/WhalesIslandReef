using UnityEngine;
using UnityEngine.InputSystem;
using Whalebone.Gameplay.UI;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay
{
    public sealed partial class HarborVoyage
    {
        private SaveSystem.SavedTradeHost customs;
        private CustomsPanel ordersDesk;
        private CustomsOffer privateSale;
        private string selectedPort,deskMessage;
        private int closedDesk=-1,historyIndex=-1;
        private float refreshDesk,allowDelivery;
        private bool DeskOpen=>ordersDesk?.Visible==true;
        private bool DeskLock=>DeskOpen || closedDesk==Time.frameCount;

        private bool DeskEscape()
        {
            if (!DeskLock) return false;
            CloseDesk();
            return true;
        }

        private void CloseDesk()
        {
            if (!DeskOpen) return;
            historyIndex=-1;
            ordersDesk.Hide();
            privateSale=null;
            customs.CancelContraband();
            closedDesk=Time.frameCount;
            if (instruments) instruments.SetMapVisible(false);
            Neutralize();
        }

        private bool DeskInput()
        {
            if (customs==null || patrol?.Active==true) return false;
            bool key=Keyboard.current!=null && Keyboard.current.nKey.wasPressedThisFrame;
            if (DeskOpen)
            {
                if (HullBlocked || Engaged) { CloseDesk(); return false; }
                if (key || !Application.isFocused) CloseDesk();
                else if (Time.unscaledTime>=refreshDesk) RefreshDesk();
                Neutralize();
                return true;
            }
            if (!key || Engaged || Away || InputBlocked || CapturingInput) return false;
            string destination=(Docked??routes.Destination??routes.Nearest)?.Id;
            selectedPort=destination==Goods.Village?Goods.Village:Goods.Town;
            deskMessage="";
            Neutralize();
            ordersDesk??=new CustomsPanel(HandleDesk);
            instruments.SetMapVisible(true);
            RefreshDesk();
            return true;
        }

        private void RefreshDesk()
        {
            var rule=SaveSystem.Signals(selectedPort,Tick);
            if (rule==null) { CloseDesk(); return; }
            bool here=routes.CounterPort()==selectedPort;
            if (privateSale!=null && (!here || !privateSale.Current ||
                Tick>=privateSale.Quote.Expires || Tick>=privateSale.Quote.Warrant.ChangeAt))
            {
                privateSale=null;
                customs.CancelContraband();
                deskMessage=T("现场或港令已变化，原单撤销。","Terms changed. Order cancelled.");
            }
            GameState.CurrentShip.Cargo.TryGetValue(rule.Embargo,out int units);
            ordersDesk.Paint(rule,Tick,here,units,privateSale,Time.unscaledTime>=allowDelivery,deskMessage);
            ordersDesk.History(patrol.ClosedCount,historyIndex,patrol.Entry(historyIndex),privateSale!=null);
            refreshDesk=Time.unscaledTime+.15f;
        }

        private void HandleDesk(string key)
        {
            if (!DeskOpen || unusable || InputBlocked || HullBlocked || Engaged) return;
            if (key=="Close") { CloseDesk(); return; }
            deskMessage="";
            if (key=="History" && privateSale==null)
                historyIndex=historyIndex<0?patrol.ClosedCount-1:-1;
            else if (historyIndex>=0)
            {
                if (key=="Previous" && historyIndex>0) historyIndex--;
                if (key=="Next" && historyIndex+1<patrol.ClosedCount) historyIndex++;
            }
            else if (key=="Town" || key=="Village" || key=="Cancel")
            {
                if (key!="Cancel") selectedPort=key=="Town"?Goods.Town:Goods.Village;
                customs.CancelContraband();
                privateSale=null;
            }
            else if (key=="Review" && privateSale==null && routes.CounterPort()==selectedPort)
            {
                // 远程读告示不触发注册。办理时沿用原柜台的登记与跨日补库顺序。
                if (book.Register() && customs.AdvanceMarketDay()==TradeCommit.Committed)
                    privateSale=customs.ReviewContraband();
                allowDelivery=Time.unscaledTime+.45f;
                if (privateSale==null) deskMessage=T("请核对货舱、泊位和港令。","Check cargo, berth and port rules.");
            }
            else if (key=="Confirm" && privateSale!=null && Time.unscaledTime>=allowDelivery)
            {
                var q=privateSale.Quote;
                var result=customs.ConfirmContraband(privateSale);
                if (result!=TradeStatus.SaveFailed) privateSale=null;
                if (result==TradeStatus.Applied)
                {
                    book.RefreshPassage();
                    deskMessage=q.Seized?T($"没收 1 件，已缴 {q.Fine} 银币。",$"1 seized. Paid {q.Fine} silver."):
                        T($"交货 1 件，收入 {q.Delta} 银币。",$"1 sold. Earned {q.Delta} silver.");
                }
                else deskMessage=result==TradeStatus.SaveFailed?
                    T("保存失败，可重试。","Save failed. Retry."):T("工单失效，未成交。","Order expired. No sale.");
            }
            RefreshDesk();
        }
    }
}
