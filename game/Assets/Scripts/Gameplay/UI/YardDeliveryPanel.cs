using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.BookStyle;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay.UI
{
    internal sealed partial class ShipyardWindow
    {
        private readonly SaveSystem.SavedTradeHost host;
        private readonly Func<long> tick;
        private readonly Action delivered;
        private Button exchange, cancel, pay;
        private Text exchangeLabel, vessel, manifest, cost, balance, clock;
        private RectTransform deed;
        private DeliveryOffer approval;
        private float acceptTime;
        private bool committing;
        private long lastSeconds;
        private bool Reviewing => deed && deed.gameObject.activeSelf;

        private void BuildExchange(Transform sheet)
        {
            exchange=KeyAt(sheet,"YardReview","",0,-341,478,60,Review);
            exchangeLabel=exchange.GetComponentInChildren<Text>();
            deed=Paper(root.parent,"Delivery",0,0,1190,868,Ink);
            Paper(deed,"Edge",0,431,1190,6,Gold);
            Print(deed,"Title",T("核对换船契据","Review vessel exchange"),-113,356,854,92,40,Light);
            Print(deed,"Port",T("圣玛格丽特港","Sainte-Marguerite"),346,356,380,58,25,Gold,TextAnchor.MiddleRight);
            var page=Paper(deed,"Terms",0,55,1078,484,Card);
            vessel=Print(page,"TransferRoute","",0,173,977,76,35,Pen);
            Paper(page,"Rule",0,114,977,2,Ochre);
            manifest=Print(page,"TransferManifest","",0,41,977,114,26,Pen);
            cost=Print(page,"TransferAmount","",0,-61,977,75,30,Ochre);
            balance=Print(page,"TransferBalance","",0,-158,977,90,27,Pen);
            clock=Print(deed,"DeliveryStatus","",0,-248,1050,111,25,Soft,TextAnchor.MiddleCenter);
            cancel=KeyAt(deed,"DeliveryCancel",T("取消    Esc","Cancel    Esc"),-278,-353,505,76,Cancel);
            pay=KeyAt(deed,"DeliveryConfirm",T("付款并换船","Pay and exchange"),278,-353,505,76,Accept);
            deed.gameObject.SetActive(false);
        }

        private string Blocked(DeliveryOffer offer)
        {
            if (host.RequiresReload) return T("存档有变化，请重新载入","Save changed. Reload required");
            if (offer==null) return T("柜台不可用，请重开集市","Counter unavailable. Reopen market.");
            return offer.Status switch
            {
                YardStatus.PassageOpen => T("返港后先结清航次","Settle the voyage first"),
                YardStatus.Ready => T("银币不足，无法换船","Not enough silver"),
                YardStatus.NoAccess => T("需在登记的本港交船","Use the registered home port"),
                _ => T("当前船况或泊位无法交船","Check ship and berth")
            };
        }

        private void EnableExchange()
        {
            var offer=host.ReviewSloop();
            // 估价页无确认权限，必须进入独立核对页。
            host.CancelDelivery();
            RefreshPrice(offer);
            exchange.interactable=offer?.CanPay==true;
            exchangeLabel.text=exchange.interactable ? T("核对换船契据","Review exchange") : Blocked(offer);
        }

        private void Review()
        {
            if (committing || Reviewing || !root.gameObject.activeInHierarchy || !exchange.interactable) return;
            approval=host.ReviewSloop();
            RefreshPrice(approval);
            if (approval?.CanPay!=true)
            {
                exchange.interactable=false;
                exchangeLabel.text=Blocked(approval);
                return;
            }
            var quote=approval.Price;
            vessel.text=T("小渔船    →    单桅纵帆船","Fishing boat    →    Sloop");
            manifest.text=T(
                $"船籍不变，随船转移 {approval.Hands} 名船员、{approval.CargoKg} kg 货物及全部补给。\n新船可载 {sloop.CrewLimit} 名船员，货舱 {sloop.CargoSlots} 格。小艇和改装件随原船交回。",
                $"Keep the registry, {approval.Hands} crew, {approval.CargoKg} kg of cargo and all stores.\nSloop capacity   {sloop.CrewLimit} crew, {sloop.CargoSlots} slots. Tender and fittings stay with the old ship.");
            cost.text=T($"标价 {quote.Charge}    −    旧船折抵 {quote.Allowance}    =    补差 {quote.Due} 银币",
                $"Price {quote.Charge}    −    trade-in {quote.Allowance}    =    {quote.Due} silver due");
            balance.text=T($"余额 {approval.MoneyBefore}    →    {quote.ProjectedBalance} 银币。交付前自动备份，成交后在原柜台继续。",
                $"Purse {approval.MoneyBefore}    →    {quote.ProjectedBalance} silver. Backup before payment. Resume at this counter.");
            root.gameObject.SetActive(false);
            deed.gameObject.SetActive(true);
            acceptTime=Time.unscaledTime+.45f;
            lastSeconds=-1;
            pay.gameObject.SetActive(true);
            pay.interactable=false;
            TickExchange();
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(cancel.gameObject);
        }

        private void TickExchange()
        {
            if (committing || approval==null) return;
            if (!approval.Current)
            {
                Failed(T("航程已更新。未扣款，请取消后重新核对。","Voyage updated. No charge. Cancel to review again."));
                return;
            }
            long left=approval.Expires-tick();
            if (left<=0)
            {
                Failed(T("报价已过期，未扣款。取消后重新核对。","Quote expired. No charge. Cancel to review again."));
                return;
            }
            pay.interactable=Time.unscaledTime>=acceptTime;
            long seconds=(left+WeatherClock.TicksPerSecond-1)/WeatherClock.TicksPerSecond;
            if (seconds==lastSeconds) return;
            lastSeconds=seconds;
            clock.text=T($"确认期限还剩 {seconds} 秒。付款将交出原渔船。\n换船差额不计入贸易盈亏。",
                $"{seconds}s to confirm. Payment surrenders your fishing boat.\nThe price difference is excluded from trade profit.");
        }

        private void Failed(string message)
        {
            approval=null;
            host.CancelDelivery();
            pay.gameObject.SetActive(false);
            clock.text=message;
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(cancel.gameObject);
        }

        private void Accept()
        {
            if (!Reviewing || approval==null || committing || !pay.interactable ||
                Time.unscaledTime<acceptTime || !Application.isFocused) return;
            var manager=Whalebone.Core.GameManager.Instance;
            if (!manager || !manager.CanEnterHarbor)
            {
                Failed(T("暂时无法重新登船，未扣款。","Cannot reload the harbour. No charge."));
                return;
            }
            committing=true;
            try
            {
                var status=host.AcceptSloop(approval);
                if (status==DeliveryResult.Applied)
                {
                    approval=null;
                    delivered();
                    return;
                }
                Failed(host.RequiresReload ? Reload : status==DeliveryResult.SaveFailed ?
                    T("备份或写入失败，原船与银币已保留。","Backup or save failed. Your vessel and silver are unchanged.") :
                    T("船况、报价或存档已改变。未扣款，请重新核对。","Ship, quote or save changed. No charge. Review again."));
            }
            finally { committing=false; }
        }

        internal bool CancelReview()
        {
            if (!Reviewing) return false;
            Cancel();
            return true;
        }

        private void Cancel()
        {
            if (!Reviewing || committing) return;
            host.CancelDelivery();
            approval=null;
            deed.gameObject.SetActive(false);
            root.gameObject.SetActive(true);
            model.Open(exhibit);
            model.Select(0);
            Select(angles,0);
            EnableExchange();
            if (EventSystem.current) EventSystem.current.SetSelectedGameObject(back.gameObject);
        }
    }
}
