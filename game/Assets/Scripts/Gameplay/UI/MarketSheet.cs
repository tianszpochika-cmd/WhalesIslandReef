using System;
using UnityEngine;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay.UI
{
    /// <summary>一次交互持有一份限时报价。只有确认可发出一次订单，任何错误都不会改价重发。</summary>
    internal sealed class MarketSheet
    {
        private enum Phase { Edit, Review, Receipt, Failed }
        private readonly SaveSystem.SavedTradeHost host;
        private readonly Market market;
        private readonly Func<long> now;
        private readonly Action close;
        private MarketView ui;
        private PortOffice office;
        private readonly GameObject exhibit;
        private readonly Action delivered;
        private ShipyardWindow yard;
        private RefitWindow workshop;
        private readonly bool hasWorkshop;
        private readonly Sprite portrait;
        private readonly Func<string, Sprite> crewPortrait;
        private TradeContext context;
        private TradeQuote quote;
        private string orderId;
        private Phase phase;
        private TradeSide side;
        private string selected = "sugar";
        private int quantity = 1, readyFrame, lastSeconds = -1;
        private bool submitting;

        internal bool Visible => ui != null && ui.Visible;

        internal MarketSheet(SaveSystem.SavedTradeHost host, Func<long> now, Action close, Sprite portrait, Func<string, Sprite> crewPortrait, GameObject exhibit, Action delivered, bool hasWorkshop)
        {
            this.host = host;
            this.now = now;
            this.close = close;
            this.portrait = portrait;
            this.crewPortrait = crewPortrait;
            this.exhibit = exhibit;
            this.delivered = delivered;
            this.hasWorkshop=hasWorkshop;
            market = new Market(host);
        }

        internal void Open()
        {
            if (Visible) return;
            ui ??= new MarketView(close, Select, SetSide, Adjust, Review, Submit, Reset, portrait,
                () => Visit(true),() => Visit(false), OpenYard, exhibit,hasWorkshop ? (Action)OpenWorkshop : null);
            ui.CounterVisible(true);
            ui.Show();
            quantity = 1;
            side = TradeSide.Buy;
            Reset();
        }

        private void OpenWorkshop()
        {
            if (!hasWorkshop || phase!=Phase.Edit || submitting || !Visible || !Refresh()) return;
            workshop ??= new RefitWindow(ui.CanvasRoot,host,now,LeaveWorkshop,delivered);
            ui.CounterVisible(false);
            workshop.Open();
        }

        private void LeaveWorkshop()
        {
            if (workshop?.Visible!=true) return;
            workshop.Hide();
            ui.CounterVisible(true);
            Reset();
        }

        private void OpenYard()
        {
            if (!exhibit || phase!=Phase.Edit || submitting || !Visible || !Refresh()) return;
            yard ??= new ShipyardWindow(ui.CanvasRoot,exhibit,LeaveYard,host,now,delivered);
            if (!yard.Open(context)) { Fail(TradeStatus.Unavailable); return; }
            ui.CounterVisible(false);
        }

        private void LeaveYard()
        {
            if (yard?.Visible!=true) return;
            yard.Hide();
            ui.CounterVisible(true);
            Reset();
        }

        private void Visit(bool news)
        {
            if (phase!=Phase.Edit || submitting || !Visible || !Refresh()) return;
            office ??= new PortOffice(ui.CanvasRoot,host,now,Return,portrait,crewPortrait);
            ui.CounterVisible(false);
            office.Open(news,selected);
        }

        private void Return(string item)
        {
            if (office?.Visible!=true) return;
            office.Hide();
            ui.CounterVisible(true);
            if (item!=null)
            {
                selected=item;
                quantity=1;
                side=TradeSide.Buy;
            }
            Reset();
        }

        internal void Hide()
        {
            workshop?.Hide();
            yard?.Hide();
            office?.Hide();
            ui.Hide();
            context = null;
            quote = null;
            orderId = null;
        }

        internal bool Back()
        {
            if (workshop?.Visible==true) { workshop.Back(); return true; }
            if (yard?.Visible==true) { if (!yard.CancelReview()) LeaveYard(); return true; }
            if (office?.Visible==true) { office.Back(); return true; }
            if (phase != Phase.Review) return false;
            Reset();
            return true;
        }

        internal void Tick()
        {
            if (workshop?.Visible==true) { workshop.Tick(); return; }
            if (yard?.Visible==true) { yard.Tick(); return; }
            if (office?.Visible==true) { office.Tick(); return; }
            if (phase==Phase.Edit && context?.Warrant!=null && now()>=context.Warrant.ChangeAt)
            {
                if (Refresh()) Preview();
                return;
            }
            if (phase != Phase.Review) return;
            if (quote.Warrant!=null && now()>=quote.Warrant.ChangeAt) { Fail(TradeStatus.Stale); return; }
            long left = quote.Expires - now();
            if (left <= 0) { Fail(TradeStatus.Expired); return; }
            int seconds = (int)((left + WeatherClock.TicksPerSecond - 1) / WeatherClock.TicksPerSecond);
            if (seconds == lastSeconds) return;
            lastSeconds = seconds;
            ui.Countdown(seconds);
        }

        private bool Refresh()
        {
            context = host.Read(null);
            if (context?.Port != null && context.Day > context.Port.DayCursor)
            {
                if (host.AdvanceMarketDay() != TradeCommit.Committed)
                {
                    Fail(TradeStatus.SaveFailed);
                    return false;
                }
                context = host.Read(null);
            }
            if (host.RequiresReload || context?.Hold == null || context.Port == null || !context.Reachable ||
                !context.Hold.TryGetUsage(out int slots, out int kilograms))
            {
                Fail(TradeStatus.Unavailable);
                return false;
            }
            ui.Inventory(context, slots, kilograms);
            return true;
        }

        private void Reset()
        {
            if (submitting || !Visible) return;
            quote = null;
            orderId = null;
            phase = Phase.Edit;
            if (Refresh()) Preview();
        }

        private void Select(string id)
        {
            if (phase != Phase.Edit || !Visible) return;
            if (side == TradeSide.Repair) side = TradeSide.Buy;
            selected = id;
            quantity = 1;
            Preview();
        }

        private void SetSide(TradeSide next)
        {
            if (phase != Phase.Edit || !Visible) return;
            side = next;
            quantity = 1;
            Preview();
        }

        private void Adjust(int amount)
        {
            if (phase != Phase.Edit || !Visible) return;
            quantity = Math.Clamp(quantity + amount, 1, Goods.StockLimit);
            Preview();
        }

        private string Item => side == TradeSide.Repair ? "hull" : selected;

        private TradeStatus Evaluate(string id, out TradeQuote priced, out TradePost forecast)
        {
            forecast = null;
            var listing = Market.PriceAt(context, side, Item, quantity);
            priced = listing.Quote;
            if (listing.Status != TradeStatus.Ready) return listing.Status;
            return Market.Prepare(context, id, priced, out forecast).Status;
        }

        private void Preview()
        {
            TradeStatus status = Evaluate("estimate", out var current, out var forecast);
            ui.Offer(side, Item, quantity, current, forecast, status, false);
        }

        private void Review()
        {
            if (!Visible || phase != Phase.Edit || !Refresh()) return;
            orderId = Guid.NewGuid().ToString("N");
            TradeStatus status = Evaluate(orderId, out quote, out var forecast);
            if (status != TradeStatus.Ready) { Preview(); return; }
            phase = Phase.Review;
            readyFrame = Time.frameCount;
            lastSeconds = -1;
            ui.Offer(side, Item, quantity, quote, forecast, status, true);
            Tick();
        }

        private void Submit()
        {
            if (submitting || phase != Phase.Review || !Visible || Time.frameCount <= readyFrame) return;
            submitting = true;
            try
            {
                if (now() >= quote.Expires) { Fail(TradeStatus.Expired); return; }
                var result = market.Execute(orderId, quote);
                if (host.RequiresReload || result.Receipt == null ||
                    !(result.Status is TradeStatus.Applied or TradeStatus.Replay))
                {
                    bool weatherChanged = result.Status == TradeStatus.Stale && !host.RequiresReload &&
                        quote.Weather != null && host.Read(null)?.Weather is MarketWeather current &&
                        !quote.Weather.SameBand(current);
                    Fail(result.Status, weatherChanged);
                    return;
                }
                phase = Phase.Receipt;
                if (Refresh()) ui.Settled(result.Receipt.Quote, context.Money, result.Status == TradeStatus.Replay);
            }
            finally { submitting = false; }
        }

        private void Fail(TradeStatus status, bool weatherChanged = false)
        {
            phase = Phase.Failed;
            quote = null;
            orderId = null;
            string reason = weatherChanged
                ? T("天气已影响货价，本单未成交。请返回重新询价。",
                    "Weather changed the price factor. No trade. Request a new quote.")
                : MarketText.Failure(status);
            ui.Failure(host.RequiresReload ? Reload : reason, host.RequiresReload);
        }
    }
}
