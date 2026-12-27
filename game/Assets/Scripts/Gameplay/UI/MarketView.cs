using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay.UI
{
    /// <summary>贸易镇行情表和票据，金额、件数限制、货舱预测全部由当前世界的报价提供。</summary>
    internal sealed class MarketView
    {
        private static readonly Color Ink = new Color32(12, 35, 43, 255);
        private static readonly Color Mint = new Color32(145, 215, 190, 255);
        private static readonly Color Rule = new Color32(68, 95, 96, 255);
        private static readonly Color Muted = new Color32(188, 207, 204, 255);
        private static readonly Color Paper = new Color32(245, 231, 194, 255);
        private static readonly Color Pen = new Color32(37, 54, 53, 255);
        private static readonly Color Brown = new Color32(113, 73, 36, 255);
        private static readonly Color Red = new Color32(146, 50, 34, 255);
        private static Color Gold => MenuTheme.Brass;
        private static Color Ivory => MenuTheme.Ivory;
        private readonly GameObject root;
        private readonly Dictionary<string, Row> rows = new Dictionary<string, Row>();
        private readonly Button[] sides = new Button[3], quantityKeys = new Button[4];
        private readonly Button request, confirm, amend, again, exit;
        private readonly Text portName, wallet, capacity, hull, merchant, item, packaging, units, bill, amounts, net, sum;
        private readonly Text result, estimate, timing, weather;
        private readonly RectTransform table;
        private readonly Button news,stores,yard,workshop;
        internal Transform CanvasRoot => root.transform;
        internal void CounterVisible(bool value)
        {
            table.gameObject.SetActive(value);
            if (value && EventSystem.current) EventSystem.current.SetSelectedGameObject(exit.gameObject);
        }
        private readonly GameObject slip;
        private readonly Button closeSlip;
        private readonly Text slipName, slipDetail, slipTotal;
        internal bool Visible => root && root.activeSelf;

        private sealed class Row
        {
            internal Button Select;
            internal Image Bar;
            internal Text Stock, Cargo, Buy, Sell;
        }

        internal MarketView(Action close, Action<string> select, Action<TradeSide> switchSide, Action<int> change,
            Action review, Action execute, Action reset, Sprite portrait, Action ask, Action provision, Action inspectShip, bool hasYard, Action refit)
        {
            root = new GameObject("MarketPanel", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler),
                typeof(GraphicRaycaster));
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 73;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1780, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            var shade = Panel(root.transform, "Night", 0, 0, 0, 0, new Color32(1, 10, 15, 192));
            shade.anchorMin = Vector2.zero;
            shade.anchorMax = Vector2.one;
            table = Panel(root.transform, "Board", 0, 0, 1552, 928, Ink);
            Panel(table, "Trim", 0, 462, 1552, 4, Gold);
            var badge = Rect(table,"TraderPortrait",-682,384,122,130).gameObject;
            if (portrait)
            {
                var likeness = badge.AddComponent<Image>();
                likeness.sprite = portrait;
                likeness.preserveAspect = true;
                likeness.raycastTarget = false;
            }
            else badge.AddComponent<CompassRose>().raycastTarget = false;
            Label(table, "MarketTitle", T("港口集市", "Port market"), -468, 400, 278, 90, 42, Ivory);
            portName = Label(table, "Port", Localization.Get("harbor"), -468, 346, 278, 42, 24, Gold);
            news = Key(table,"MarketNews",T("港口消息","Port news"),hasYard ? -231 : -158,384,154,64,ask);
            stores = Key(table,"MarketStores",T("补给","Provisions"),hasYard ? -67 : 7,384,154,64,provision);
            if (hasYard) yard = Key(table,"MarketYard",T("船坞","Shipyard"),87,384,132,64,inspectShip);
            if (refit!=null) workshop=Key(table,"MarketRefit",T("改装","Refit"),hasYard ? 226 : 172,384,126,64,refit);
            wallet = Label(table, "MarketWallet", "", 417, 384, 234, 65, 31, Gold, TextAnchor.MiddleRight);
            wallet.resizeTextMaxSize = 31;
            wallet.resizeTextMinSize = 22;
            wallet.resizeTextForBestFit = true;
            exit = Key(table, "MarketClose", T("离开", "Close"), 641, 384, 173, 64, close);
            Panel(table, "Line", 0, 302, 1464, 2, Rule);

            Label(table, "Articles", T("货品", "Goods"), -593, 260, 212, 44, 24, Gold);
            Head("Stock", T("库存", "Stock"), -358);
            Head("Cargo", T("船货", "Aboard"), -215);
            Head("Buy", T("买价", "Buy"), -74);
            Head("Sell", T("卖价", "Sell"), 53);
            int index = 0;
            foreach (string id in Goods.Data.Keys)
            {
                var row = new Row();
                var name = id;
                var key = Key(table, "MarketRow_" + id, "", -306, 203 - 60 * index, 852, 57, () => select(name));
                row.Select = key;
                row.Bar = Panel(key.transform, "Flag", -423, 0, 6, 56, Gold).GetComponent<Image>();
                row.Bar.raycastTarget = false;
                Label(key.transform, "Good", Name(id), -287, 0, 210, 52, 25, Ivory);
                row.Stock = Numeric(key, "Stock", -52, Muted);
                row.Cargo = Numeric(key, "Cargo", 91, Mint);
                row.Buy = Numeric(key, "Buy", 232, Ivory);
                row.Sell = Numeric(key, "Sell", 359, Ivory);
                rows.Add(id, row);
                Mark(key, false, index++ % 2 == 0);
            }
            weather = Label(table, "MarketWeather", "", -308, -391, 376, 45, 23, Gold, TextAnchor.MiddleCenter);
            merchant = Label(table, "Merchant", "", -307, -434, 850, 42, 23, Muted);
            for (int i = 0; i < sides.Length; i++)
            {
                var side = (TradeSide)i;
                sides[i] = Key(table, "Market" + side, Side(side), 251 + i * 193, 252, 182, 64,
                    () => switchSide(side));
            }
            var paper = Panel(table, "Ticket", 444, -76, 572, 558, Paper);
            item = Label(paper, "MarketGood", "", 0, 220, 510, 67, 36, Pen);
            packaging = Label(paper, "Unit", "", 0, 166, 510, 44, 23, Brown);
            var changes = new[] { -10, -1, 1, 10 };
            var pos = new[] { -199, -94, 94, 199 };
            for (int i = 0; i < quantityKeys.Length; i++)
            {
                int step = changes[i];
                var sign = step > 0 ? "+" : "−";
                quantityKeys[i] = Key(paper, "MarketDelta" + step, sign + Math.Abs(step), pos[i], 94, 94, 65,
                    () => change(step));
            }
            units = Label(paper, "MarketUnits", "", 0, 94, 89, 68, 32, Pen, TextAnchor.MiddleCenter);
            Panel(paper, "Ink", 0, 33, 510, 2, Brown);
            bill = Label(paper, "Terms", "", -110, -23, 290, 90, 24, Pen);
            amounts = Label(paper, "Breakdown", "", 165, -23, 180, 90, 24, Pen, TextAnchor.MiddleRight);
            net = Label(paper, "Side", "", -144, -103, 222, 64, 29, Brown);
            sum = Label(paper, "MarketNet", "", 118, -103, 273, 66, 34, Brown, TextAnchor.MiddleRight);
            estimate = Label(paper, "MarketForecast", "", 0, -163, 510, 50, 23, Pen);
            result = Label(paper, "MarketResult", "", 0, -220, 510, 78, 23, Red);
            capacity = Label(table, "MarketHold", "", -619, -391, 224, 45, 23, Mint);
            hull = Label(table, "MarketHull", "", 3, -391, 228, 45, 23, Mint, TextAnchor.MiddleRight);
            request = Key(table, "MarketReview", T("核对订单", "Review order"), 444, -402, 572, 67, review);

            // 确认页的按钮与询价按钮分离，双击询价不会落在成交按钮上。
            var face = Panel(table, "MarketSlip", 444, -46, 580, 722, Paper);
            slip = face.gameObject;
            Panel(face, "Bar", 0, 349, 580, 7, Brown);
            slipName = Label(face, "SlipName", "", 0, 270, 504, 85, 34, Pen);
            slipDetail = Label(face, "SlipDetail", "", 0, 130, 504, 170, 25, Pen);
            Panel(face, "Rule", 0, 21, 505, 2, Brown);
            slipTotal = Label(face, "SlipTotal", "", 0, -46, 504, 96, 34, Brown);
            timing = Label(face, "MarketTimer", "", 0, -147, 504, 96, 24, Pen);
            confirm = Key(face, "MarketConfirm", T("确认成交", "Confirm"), 133, -256, 240, 72, execute);
            amend = Key(face, "MarketBack", T("修改订单", "Edit"), -133, -256, 240, 72, reset);
            again = Key(face, "MarketAgain", T("返回行情表", "View prices"), 0, -266, 504, 70, reset);
            closeSlip = Key(face, "SlipClose", T("关闭", "Close"), 0, -266, 504, 70, close);
            root.SetActive(false);
        }

        internal void Show()
        {
            root.SetActive(true);
            EventSystem.current?.SetSelectedGameObject(exit.gameObject);
        }

        internal void Hide()
        {
            if (!root) return;
            root.SetActive(false);
            EventSystem.current?.SetSelectedGameObject(null);
        }

        private static string UnitPrice(TradeContext c, string id, TradeSide side)
        {
            var q = Market.PriceAt(c, side, id, 1);
            return q.Status==TradeStatus.Embargo ? T("禁","Ban") : q.Status == TradeStatus.Ready ? q.Quote.Gross.ToString() : "—";
        }

        internal void Inventory(TradeContext c, int slots, int kg)
        {
            portName.text = HarborChart.SiteName(IslandChart.Find(c.Port.Id));
            sides[(int)TradeSide.Repair].interactable = c.Port.Id == Goods.Town;
            wallet.text = T($"持有  {c.Money}  银币", $"Purse    {c.Money}  silver");
            capacity.text = T($"货舱  {slots}/{c.Hold.MaxSlots} 格", $"Hold  {slots}/{c.Hold.MaxSlots} slots");
            hull.text = T($"货重  {kg}/{c.Hold.MaxKilograms} kg", $"Load  {kg}/{c.Hold.MaxKilograms} kg");
            weather.text = Conditions(c.Weather);
            merchant.text = T($"单件税前价    ·    商人持有 {c.Port.Cash} 银币    ·    船体 {c.Hold.Hull}/{c.Hold.MaxHull}",
                $"Unit prices before tax    ·    Merchant  {c.Port.Cash}    ·    Hull  {c.Hold.Hull}/{c.Hold.MaxHull}");
            foreach (var pair in rows)
            {
                string id = pair.Key;
                Row row = pair.Value;
                row.Stock.text = c.Port.Stock[id].ToString();
                row.Cargo.text = c.Hold.Cargo.TryGetValue(id, out var n) ? n.ToString() : "—";
                row.Buy.text = UnitPrice(c, id, TradeSide.Buy);
                row.Sell.text = UnitPrice(c, id, TradeSide.Sell);
            }
        }

        internal void Offer(TradeSide side, string id, int n, TradeQuote quote, TradePost plan,
            TradeStatus status, bool review)
        {
            int i = 0;
            foreach (var pair in rows)
            {
                pair.Value.Select.interactable = !review;
                pair.Value.Bar.enabled = pair.Key == id;
                Mark(pair.Value.Select, pair.Key == id, i++ % 2 == 0);
            }
            for (i = 0; i < sides.Length; i++) Mark(sides[i], i == (int)side, false);
            news.interactable = stores.interactable = !review;
            if (yard) yard.interactable=!review;
            if (workshop) workshop.interactable=!review;
            slip.SetActive(review);
            if (!review && EventSystem.current && !EventSystem.current.currentSelectedGameObject)
                EventSystem.current.SetSelectedGameObject(rows[side == TradeSide.Repair ? "sugar" : id].Select.gameObject);
            request.gameObject.SetActive(!review);
            if (review)
            {
                Slip(T("核对订单", "Review order"), quote, plan.MoneyAfter);
                Buttons(true, false);
                return;
            }
            item.text = Name(id);
            packaging.text = side == TradeSide.Repair ? T("按耐久点数计费", "Priced per point of hull") :
                T($"每件  {Goods.Data[id].Kilograms} kg    ·    {Goods.Data[id].Slots} 格",
                  $"Per unit  {Goods.Data[id].Kilograms} kg    ·    {Goods.Data[id].Slots} " +
                  (Goods.Data[id].Slots == 1 ? "slot" : "slots"));
            units.text = n.ToString();
            quantityKeys[0].interactable = quantityKeys[1].interactable = n > 1;
            quantityKeys[2].interactable = quantityKeys[3].interactable = n < Goods.StockLimit;
            bill.text = T("税前合计\n港口税", "Subtotal\nDuty");
            amounts.text = quote == null ? "—\n—" : $"{quote.Gross}\n{quote.Tax}";
            net.text = side == TradeSide.Sell ? T("实收", "Receive") : T("应付", "Pay");
            sum.text = quote == null ? "—" : Math.Abs(quote.Delta) + T("  银币", "  silver");
            estimate.text = plan == null ? "" : T($"余款 {plan.MoneyAfter}    ·    {plan.KilogramsAfter} kg    ·    {plan.SlotsAfter} 格",
                $"Balance {plan.MoneyAfter}    ·    {plan.KilogramsAfter} kg    ·    {plan.SlotsAfter} " +
                (plan.SlotsAfter == 1 ? "slot" : "slots"));
            request.interactable = status == TradeStatus.Ready;
            result.text = !request.interactable ? MarketText.Failure(status) :
                quote?.Warrant?.War==true && quote.Warrant.Supply==id ?
                    T("战时需求已计入货价。按 N 查阅港令。","Wartime rate included. N for orders.") :
                quote?.Warrant?.RebateBps>0 ?
                    T("声望减免已计入关税。","Standing discount included.") : "";
        }

        internal void Countdown(int seconds)
            => timing.text = T($"报价还剩 {seconds} 秒。确认后自动保存。", $"Valid for {seconds}s. Confirmation saves the game.");

        internal void Settled(TradeQuote q, int money, bool replay)
        {
            Slip(replay ? T("已成交过", "Already settled") : T("交易已入账", "Order settled"), q, money);
            timing.text = replay ? T("已查到原回执，未重复结算。", "Original receipt. No second charge.") :
                T("货舱和账目已保存。", "The hold and ledger have been saved.");
            Buttons(false, false);
        }

        internal void Failure(string reason, bool reload)
        {
            slip.SetActive(true);
            request.gameObject.SetActive(false);
            slipName.text = T("交易暂停", "Trading paused");
            slipDetail.text = reason;
            slipTotal.text = timing.text = "";
            wallet.text = capacity.text = hull.text = merchant.text = portName.text = weather.text = "—";
            foreach (var pair in rows)
            {
                var row = pair.Value;
                row.Stock.text = row.Cargo.text = row.Buy.text = row.Sell.text = "—";
                row.Select.interactable = false;
            }
            Buttons(false, reload);
        }

        private void Slip(string title, TradeQuote q, int money)
        {
            slipName.text = title;
            slipDetail.text = $"{Side(q.Side)}   {Name(q.ItemId)}   × {q.Units}\n" +
                T($"货款   {q.Gross}       税   {q.Tax}\n余款   {money} 银币",
                  $"Subtotal  {q.Gross}      Duty  {q.Tax}\nBalance  {money} silver");
            if (q.Weather != null) slipDetail.text += "\n" + Conditions(q.Weather);
            slipTotal.text = (q.Delta > 0 ? "+" : "−") + Math.Abs(q.Delta) + T("  银币", "  silver");
        }

        private void Buttons(bool review, bool reload)
        {
            news.interactable = stores.interactable = false;
            if (yard) yard.interactable=false;
            if (workshop) workshop.interactable=false;
            confirm.gameObject.SetActive(review);
            amend.gameObject.SetActive(review);
            again.gameObject.SetActive(!review && !reload);
            closeSlip.gameObject.SetActive(reload);
            EventSystem.current?.SetSelectedGameObject((review ? amend : reload ? closeSlip : again).gameObject);
        }

        private void Head(string name, string text, int x)
            => Label(table, name, text, x, 260, 122, 44, 24, Gold, TextAnchor.MiddleCenter);

        private static Text Numeric(Button owner, string name, int x, Color color)
            => Label(owner.transform, name, "", x, 0, 119, 50, 25, color, TextAnchor.MiddleCenter);

        private static void Mark(Button key, bool selected, bool alternate)
        {
            var colors = key.colors;
            colors.normalColor = selected ? new Color32(112, 76, 38, 255) :
                alternate ? new Color32(22, 57, 66, 255) : new Color32(17, 47, 56, 255);
            colors.disabledColor = colors.normalColor;
            colors.selectedColor = colors.highlightedColor;
            key.colors = colors;
        }

        private static RectTransform Rect(Transform parent, string name, float x, float y, float w, float h)
        {
            var r = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            r.SetParent(parent, false);
            r.anchoredPosition = new Vector2(x, y);
            r.sizeDelta = new Vector2(w, h);
            return r;
        }

        private static RectTransform Panel(Transform parent, string name, float x, float y, float w, float h, Color color)
        {
            var r = Rect(parent, name, x, y, w, h);
            r.gameObject.AddComponent<Image>().color = color;
            return r;
        }

        private static Text Label(Transform parent, string name, string text, float x, float y,
            float w, float h, int size, Color color, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var t = Rect(parent, name, x, y, w, h).gameObject.AddComponent<Text>();
            t.font = Fonts.Default;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.supportRichText = false;
            t.raycastTarget = false;
            t.text = text;
            return t;
        }

        private static Button Key(Transform parent, string name, string text, float x, float y,
            float w, float h, Action action)
        {
            var r = Panel(parent, name, x, y, w, h, Ivory);
            var key = r.gameObject.AddComponent<Button>();
            key.targetGraphic = r.GetComponent<Image>();
            MenuTheme.Apply(key);
            key.onClick.AddListener(() => action());
            if (text.Length > 0) Label(r, "Legend", text, 0, 0, w - 8, h - 4, 25, Ivory, TextAnchor.MiddleCenter);
            return key;
        }
    }
}
