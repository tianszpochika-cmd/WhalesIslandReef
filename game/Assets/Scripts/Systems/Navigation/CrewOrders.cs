using System;
using System.Collections.Generic;
using System.Globalization;
using Whalebone.Systems.Crew;

namespace Whalebone.Systems.Navigation
{
    /// <summary>给出可本地化的业务结果。数值状态以船只系统为准。</summary>
    public enum OrderOutcome
    {
        None, Applied, AlreadySet, TooFast, InvalidArgument, UnknownAction, Unauthorized, WrongRole,
        TooTired, Unfit, Refused, NoHelmsman, Anchored, Duplicate, ShipReport, WeatherReport
    }

    /// <summary>每艘活动船一个调度器，确认、快捷操作和人工交舵共用连续序号。</summary>
    public sealed class CrewOrders
    {
        private readonly FishingBoat _boat;
        private readonly CrewMember _member;
        private readonly Func<bool> _authorized;
        private long _lastRequest;

        /// <summary>显式绑定受令者和船只，执行时重新核对授权，避免换档后操作旧船。</summary>
        public CrewOrders(FishingBoat boat, CrewMember member, Func<bool> authorized)
        {
            _boat = boat ?? throw new ArgumentNullException(nameof(boat));
            _member = member ?? throw new ArgumentNullException(nameof(member));
            _authorized = authorized ?? throw new ArgumentNullException(nameof(authorized));
        }

        /// <summary>只允许在船长亲自监督时交接。收回舵权不受船员疲劳限制。</summary>
        public OrderOutcome HandOver(long sequence, bool delegateToCrew)
        {
            if (!Consume(sequence)) return OrderOutcome.Duplicate;
            if (!_authorized() || _boat.CommitPaused || _boat.UnderInspection && delegateToCrew || _boat.Helm == HelmSource.None) return OrderOutcome.Unauthorized;
            var requested = delegateToCrew ? HelmSource.Crew : HelmSource.Player;
            if (_boat.Helm == requested) return OrderOutcome.AlreadySet;
            if (delegateToCrew)
            {
                var decision = _member.TryVolunteer("helmsman", true);
                if (decision != CrewDecision.Allowed) return Reason(decision);
            }
            else
            {
                _member.RelieveHelm();
            }
            _boat.AssignHelm(requested);
            return OrderOutcome.Applied;
        }

        /// <summary>界面预览和正式执行使用同一语法。null 表示参数合法，不代表已获执行权。</summary>
        public static OrderOutcome? RejectInput(string action, IReadOnlyList<string> args)
        {
            if (args == null) return OrderOutcome.InvalidArgument;
            bool valid;
            switch (action)
            {
                case "none": return OrderOutcome.None;
                case "steer":
                    valid = args.Count == 1 && !string.IsNullOrEmpty(args[0]) && args[0].Length <= 16 &&
                        double.TryParse(args[0], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                            CultureInfo.InvariantCulture, out double helm) && Math.Abs(helm) <= 1;
                    break;
                case "trim_sail":
                    valid = args.Count == 2 && args[0] == "main" && !string.IsNullOrEmpty(args[1]) &&
                        args[1].Length <= 3 && int.TryParse(args[1], NumberStyles.None,
                            CultureInfo.InvariantCulture, out int percent) && percent >= 0 && percent <= 100;
                    break;
                case "weigh_anchor":
                case "drop_anchor":
                    valid = args.Count == 0;
                    break;
                case "report":
                    valid = args.Count == 1 && (args[0] == "weather" || args[0] == "ship");
                    break;
                default: return OrderOutcome.UnknownAction;
            }
            return valid ? null : OrderOutcome.InvalidArgument;
        }

        /// <summary>只有白名单命令可进入船只规则。报告分支只读，重放拒绝包括之前的失败。</summary>
        public OrderOutcome Issue(long sequence, string action, IReadOnlyList<string> args)
        {
            if (!Consume(sequence)) return OrderOutcome.Duplicate;
            if (!_authorized() || _boat.CommitPaused || _boat.CustomsHold) return OrderOutcome.Unauthorized;
            var rejected = RejectInput(action, args);
            if (rejected.HasValue) return rejected.Value;
            if (action == "steer" && _boat.Helm != HelmSource.Crew) return OrderOutcome.NoHelmsman;
            var decision = _member.CheckCommand(action, true);
            if (decision != CrewDecision.Allowed) return Reason(decision);
            VesselCommandResult result;
            switch (action)
            {
                case "steer":
                    if (_boat.IsAnchored) return OrderOutcome.Anchored;
                    result = _boat.Command(HelmSource.Crew, VesselCommand.Rudder,
                        double.Parse(args[0], CultureInfo.InvariantCulture));
                    break;
                case "trim_sail":
                    result = _boat.OnDeck(VesselCommand.Sail, int.Parse(args[1], CultureInfo.InvariantCulture) / 100d);
                    break;
                case "weigh_anchor":
                case "drop_anchor":
                    result = _boat.OnDeck(action == "drop_anchor" ? VesselCommand.DropAnchor : VesselCommand.WeighAnchor);
                    break;
                case "report":
                    return args[0] == "weather" ? OrderOutcome.WeatherReport : OrderOutcome.ShipReport;
                default: return OrderOutcome.UnknownAction;
            }

            return result switch
            {
                VesselCommandResult.Applied => OrderOutcome.Applied,
                VesselCommandResult.AlreadySet => OrderOutcome.AlreadySet,
                VesselCommandResult.TooFast => OrderOutcome.TooFast,
                VesselCommandResult.Unauthorized => OrderOutcome.Unauthorized,
                _ => OrderOutcome.InvalidArgument
            };
        }

        private bool Consume(long sequence)
        {
            if (sequence <= _lastRequest) return false;
            _lastRequest = sequence;
            return true;
        }

        private static OrderOutcome Reason(CrewDecision decision) => decision switch
        {
            CrewDecision.UnknownAction => OrderOutcome.UnknownAction,
            CrewDecision.WrongRole => OrderOutcome.WrongRole,
            CrewDecision.Unauthorized => OrderOutcome.Unauthorized,
            CrewDecision.TooTired => OrderOutcome.TooTired,
            CrewDecision.Unfit => OrderOutcome.Unfit,
            _ => OrderOutcome.Refused
        };
    }
}
