using System;
using System.Collections.Generic;
using System.IO;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Navigation;
using Whalebone.Systems.Survival;

namespace Whalebone.Systems.Save
{
    public static partial class SaveSystem
    {
        private sealed class CounterRejected : Exception
        {
            internal readonly TradeStatus Reason;
            internal CounterRejected(TradeStatus reason) { Reason = reason; }
        }

        public sealed partial class SavedTradeHost
        {
            private TradeContext AtCounter(Snapshot state, string orderId, out VoyageSnapshot frame)
            {
                if (!Bound || state == null || state.Player.Id != player.Id || state.Ship.Id != ship.Id ||
                    (!ship.SupplyBound && ship.Provisions == null) || SkiffStore.Away(ship) || state.Voyage?.Skiff != null)
                    throw new CounterRejected(TradeStatus.Unavailable);
                RequiresReload |= state.Revision != GameState.Revision;
                if (RequiresReload) throw new CounterRejected(TradeStatus.Stale);
                if (!SupplyState.SameStores(state.Ship.Supplies, ship.Supplies) ||
                    !SupplyStore.Same(state.Ship.Provisions, ship.Provisions)) throw new CounterRejected(TradeStatus.Mismatch);

                frame = Capture(state);
                var context = Context(state.Book, frame, orderId);
                if (frame.Mode != "shore" || frame.Skiff != null || !context.Reachable || context.Port == null ||
                    frame.ShoreId != frame.BerthId || frame.BerthId != context.Port.Id ||
                    IslandChart.MooredAt(vessel)?.Id != context.Port.Id || vessel.Helm != HelmSource.None ||
                    SkiffStore.Away(ship)) throw new CounterRejected(TradeStatus.Unavailable);
                if (context.Day != context.Port.DayCursor) throw new CounterRejected(TradeStatus.InvalidClock);
                return context;
            }

            private TradeStatus InspectCounter(out ProvisionView view, out TradeContext context, out ProvisionStock stock)
            {
                view = null;
                context = null;
                stock = null;
                if (!Bound || committing) return TradeStatus.Unavailable;
                committing = true;
                try
                {
                    using var db = new SqliteDb(ResolveDbPath(), readOnly: true);
                    db.Execute("BEGIN");
                    if (VersionOf(db) != SchemaVersion) return TradeStatus.Unavailable;
                    var state = ReadSnapshot(db);
                    context = AtCounter(state, null, out _);
                    // 只预演独立读事务的供给副本，不向场景或数据库发布。
                    var supplies = state.Ship.Provisions ?? SupplyState.Open(state.Voyage?.Tick ?? 0,
                        state.Crew.Count + 1, state.Ship.Supplies);
                    supplies.Advance(context.Tick);
                    supplies.SetPeople(GameState.CrewAgents.Count + 1);
                    stock = state.Book.Provisions;
                    view = new ProvisionView(context, stock, supplies.Water, supplies.Food, supplies.WaterDebt,
                        supplies.FoodDebt, SupplyRules.WaterMax, SupplyRules.FoodMax);
                    return TradeStatus.Ready;
                }
                catch (CounterRejected e) { return e.Reason; }
                catch (TradeChangedException) { return TradeStatus.Unavailable; }
                catch (Exception e) when (IsReadError(e)) { return TradeStatus.SaveFailed; }
                finally { committing = false; }
            }

            /// <summary>只读实际停靠柜台。与普通行情一样，当前日在先时先调用 AdvanceMarketDay。</summary>
            public ProvisionView ReadProvisions() => InspectCounter(out var view, out _, out _) == TradeStatus.Ready
                ? view : null;

            /// <summary>只接受种类和件数。报价不锁货、不开新账户，也不改变补给。</summary>
            public TradeResult QuoteProvision(ProvisionKind kind, int units)
            {
                var status = InspectCounter(out var view, out var context, out var stock);
                if (status != TradeStatus.Ready) return new TradeResult(status);
                var quote = ProvisionRulesV1.Quote(context, stock, kind, units);
                return quote.Status == TradeStatus.Ready && units > view.Space(kind)
                    ? new TradeResult(TradeStatus.Capacity) : quote;
            }

            /// <summary>同一个玩家确认号只能成交一次。付费补给属于柜台服务，不进入货物格或船体装载量。</summary>
            public TradeResult BuyProvisions(string id, TradeQuote quote)
            {
                if (!Bound || committing) return new TradeResult(TradeStatus.Unavailable);
                if (!Market.ValidId(id) || quote == null || quote.Side != TradeSide.Provision ||
                    !ProvisionRulesV1.Identify(quote.ItemId, out var kind)) return new TradeResult(TradeStatus.Invalid);
                var previous = FindReceipt(id);
                if (previous != null) return Existing(previous, quote);
                if (RequiresReload) return new TradeResult(TradeStatus.Stale);
                var status = InspectCounter(out var view, out var context, out var stock);
                if (status != TradeStatus.Ready) return new TradeResult(status);
                status = ProvisionRulesV1.Prepare(context, stock, id, quote, out _);
                if (status != TradeStatus.Ready) return new TradeResult(status);
                if (quote.Units > view.Space(kind)) return new TradeResult(TradeStatus.Capacity);

                committing = true;
                try
                {
                    var next = new Snapshot
                    {
                        Player = player, Ship = ship, Crew = new List<CrewMember>(GameState.CrewAgents)
                    };
                    string revision = Persist(next, GameState.Revision, false, (db, old) =>
                    {
                        var current = AtCounter(old, id, out var frame);
                        var check = ProvisionRulesV1.Prepare(current, old.Book.Provisions, id, quote, out var post);
                        if (check != TradeStatus.Ready) throw new CounterRejected(check);
                        if (old.Ship.Provisions != null && old.Ship.Provisions.Find(id, out _))
                            throw new CounterRejected(TradeStatus.Conflict);

                        // 原本未启用补给时，ProtectSupply 已完成备份。已有生存记录首次付费另存一份。
                        if (old.Ship.Provisions != null && old.Ship.Provisions.Deliveries == 0)
                        {
                            string source = Path.GetFullPath(ResolveDbPath());
                            string backup = CreateRecoveryCopy(source, Path.Combine(Path.GetDirectoryName(source), "Backups"));
                            if (!Describe(db, old).SameSource(Inspect(backup)) || PathStatus() != SaveStatus.Ready)
                                throw new InvalidDataException("首次付费补给前备份无效");
                            next.PassageBackup = true;
                        }
                        next.Voyage = frame;
                        next.Approved = post;
                        next.ChangeSupply = stores =>
                        {
                            if (stores.Space(kind) < quote.Units) throw new CounterRejected(TradeStatus.Capacity);
                            if (SkiffStore.Away(ship) || authorizedPort() != current.Port.Id ||
                                !MarketStore.SameVoyage(frame, Capture(old)))
                                throw new CounterRejected(TradeStatus.Unavailable);
                            stores.Receive(id, kind, quote.Units);
                        };
                        old.Book.Record(post.Receipt);
                        MarketStore.Write(db, player.Id, old.Book, post.Receipt);
                    });
                    next.Approved.PublishBalance(ref player.Money);
                    GameState.Revision = revision;
                    GameState.Voyage = next.Voyage;
                    player.Location = next.Voyage.ToLocation();
                    return new TradeResult(TradeStatus.Applied, quote, next.Approved.Receipt);
                }
                catch (CounterRejected e) { return new TradeResult(e.Reason); }
                catch (TradeChangedException) { }
                catch (OverflowException) { return new TradeResult(TradeStatus.Overflow); }
                catch (Exception e) when (IsReadError(e)) { return new TradeResult(TradeStatus.SaveFailed); }
                finally { committing = false; }
                var winner = FindReceipt(id);
                if (winner != null) return Existing(winner, quote);
                return new TradeResult(RequiresReload ? TradeStatus.Stale : TradeStatus.Unavailable);
            }

            private static TradeResult Existing(TradeReceipt receipt, TradeQuote quote) => quote.SameRequest(receipt.Quote)
                ? new TradeResult(TradeStatus.Replay, receipt.Quote, receipt)
                : new TradeResult(TradeStatus.Conflict);
        }
    }
}
