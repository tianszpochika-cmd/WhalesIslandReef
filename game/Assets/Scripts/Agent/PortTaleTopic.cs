using System;
using System.Text.RegularExpressions;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Economy;
using Whalebone.Systems.Events;
using Whalebone.Systems.Navigation;

namespace Whalebone.Agent
{
    /// <summary>默认只用在港所见。往事每次只许分享一条，来源为船长转述。</summary>
    public enum TaleShare { LocalOnly, ShareTrade, ShareSighting }

    /// <summary>Received 仅表示本轮得到符合展示条件的模型台词，没有执行命令。</summary>
    public enum TaleStatus
    {
        Ready, Received, Offline, CrewUnsupported, Unavailable, NoNews,
        Busy, Cancelled, Changed, Rejected, Timeout
    }

    /// <summary>仅由本地已校验的港口消息生成，不含模型回复。</summary>
    public sealed class TalePreview
    {
        public TaleStatus Status { get; }
        public TaleShare Share { get; }
        public string Fact { get; }
        public bool CanRequest => Status == TaleStatus.Ready;
        internal TaleTopic Topic { get; }

        internal TalePreview(TaleStatus status, TaleShare share, TaleTopic topic = null)
        {
            Status = status;
            Share = share;
            Topic = topic;
            Fact = topic?.Fact ?? "";
        }
    }

    /// <summary>Fact 是现场核实的事实。Speech 仅为模型原话，两者不得合并用作行情、消息或操作结果。</summary>
    public sealed class TaleResult
    {
        public TaleStatus Status { get; }
        public string Fact { get; }
        public string Speech { get; }
        public bool HasSpeech => Status == TaleStatus.Received && Speech.Length != 0;

        internal TaleResult(TaleStatus status, string fact = "", string speech = "")
        {
            Status = status;
            Fact = fact;
            Speech = status == TaleStatus.Received ? speech : "";
        }
    }

    /// <summary>只持有经许可的一个话题，绝不保留原账簿、档案、船长身份、姓名或私人记忆。</summary>
    internal sealed class TaleTopic
    {
        internal readonly string Fact, Context;
        private readonly bool english;
        private readonly long tick, day;
        private readonly long? reportedDay;

        private TaleTopic(PortNews news, string role, string port, string fact, bool english, long? reportedDay)
        {
            this.english = english;
            this.reportedDay = reportedDay;
            tick = news.Tick;
            day = news.DayNumber;
            Fact = fact;
            Context = english ? $"Ship's {role}, now in {port}.\nFact: {fact}" :
                                $"岗位为{CrewMember.RoleName(role)}，现停靠{port}。\n事实：{fact}";
        }

        // 游戏时间可以正常走动。换日、回退、换港、换岗或共享片段发生变化时必须重新预览。
        internal bool StillMatches(TaleTopic current) => current != null && current.tick >= tick &&
            current.day == day && current.reportedDay == reportedDay && current.Context == Context;

        internal static TaleTopic From(PortNews news, TaleShare share, string role, bool english)
        {
            if (news == null) return null;
            string T(string zh, string en) => english ? en : zh;
            string Port(string id) => id switch
            {
                Goods.Town => T("圣玛格丽特港", "Sainte-Marguerite"),
                Goods.Village => T("海湾村", "Cove Village"),
                _ => null
            };
            string port = Port(news.PortId);
            if (port == null || !(role is "helmsman" or "lookout" or "gunner" or "cook" or
                "medic" or "carpenter" or "deckhand")) return null;
            string fact;
            long? sourceDay = null;
            switch (share)
            {
                case TaleShare.LocalOnly:
                    string weather = news.Weather switch
                    {
                        WeatherKind.Clear => T("晴朗", "clear"),
                        WeatherKind.Cloudy => T("多云", "cloudy"),
                        WeatherKind.Rain => T("有雨", "rainy"),
                        WeatherKind.Fog => T("有雾", "foggy"),
                        WeatherKind.Gale => T("刮着大风", "blowing a gale"),
                        _ => null
                    };
                    if (weather == null) return null;
                    fact = T($"{port}眼下{weather}。", $"It is {weather} at {port}.");
                    break;
                case TaleShare.ShareTrade:
                    var trade = news.OtherTrade;
                    string other = Port(news.OtherPortId);
                    if (other == null || trade == null ||
                        !(trade.Side is TradeSide.Buy or TradeSide.Sell)) return null;
                    string item = trade.ItemId switch
                    {
                        "sugar" => T("蔗糖", "sugar"), "rum" => T("朗姆酒", "rum"),
                        "tobacco" => T("烟叶", "tobacco"), "timber" => T("木材", "timber"),
                        "dye" => T("染料", "dye"), "cocoa" => T("可可豆", "cocoa"),
                        "hides" => T("皮革", "hides"), "herbs" => T("草药", "herbs"),
                        "spice" => T("香料", "spices"), "silk" => T("丝绸", "silk"),
                        _ => null
                    };
                    if (item == null) return null;
                    string side = trade.Side == TradeSide.Buy ? T("买", "bought") : T("卖", "sold");
                    sourceDay = trade.DayNumber;
                    fact = T($"听船长说，以前在{other}{side}过{item}。",
                             $"You told me you once {side} {item} at {other}.");
                    break;
                case TaleShare.ShareSighting:
                    var seen = news.OtherEvent;
                    string near = Port(seen?.NearIslandId);
                    if (near == null) return null;
                    string sight = seen.Kind switch
                    {
                        VoyageEvent.Squall => T("刮过阵风", "a squall"),
                        VoyageEvent.FogWatch => T("起过雾", "fog"),
                        VoyageEvent.WreckClue => T("有过沉船线索", "a clue to a wreck"),
                        VoyageEvent.TavernQuarrel => T("有过酒馆争执", "a tavern row"),
                        _ => null
                    };
                    if (sight == null) return null;
                    sourceDay = seen.DayNumber;
                    fact = T($"听船长说，{near}附近{sight}。",
                             $"You told me there was once {sight} near {near}.");
                    break;
                default: return null;
            }
            return new TaleTopic(news, role, port, fact, english, sourceDay);
        }

        internal string Request => english
            ? $"Give your own reaction as a sailor. Start speech exactly with: {Fact} "
              + "Then write just I feel followed by one feeling such as curious, relieved, uneasy, hopeful or wary "
              + "and a full stop. Exactly two sentences. No names, advice or extra details. "
              + "This is conversation only. Use action none, action_args [] and affinity_change 0."
            : $"说说你身为船员听到这条消息的感受。speech 只有两句，第一句逐字照写「{Fact}」不要引号。"
              + "第二句仅用“我”加一个心情词和句号。根据消息选用踏实、好奇、担心、警觉、欣慰、不安等感受。"
              + "不要称呼、建议或解释。闲聊不改变关系，affinity_change 为 0，action 为 none，action_args 为 []。";

        // 逐字核对获准的事实部分。感受仅允许封闭的人称与情绪词法，没有命令、交易、承诺或新事实。
        // 规则只决定能否展示，绝不拼接、修正或补写台词。不明措辞一律保留原来的事实卡。
        private const string ZhFeeling =
            @"\A我(?:心里|倒|还|总|看着|听着)?(?:确实|真|有点|有些|觉得|感到|挺|很|有些儿|略感|颇感|不免|着实)?"
            + @"(?:惦记|不安|放心|欣慰|吃惊|担心|挂心|紧张|警觉|好奇|犯嘀咕|害怕|踏实|纳闷|高兴|惊讶|担忧|警惕|安心|惋惜|忧心|发愁|心慌|舒坦|欢喜|发怵|宽心|忐忑|惊喜|沮丧)"
            + @"(?:啊|呢|了|得很)?[。！!]\z";
        private const string EnFeeling =
            @"\AI (?:feel|am) (?:quite |very |a little |rather |a bit |still )?"
            + @"(?:glad|happy|uneasy|nervous|sorry|surprised|curious|concerned|relieved|anxious|wary|alert|"
            + @"hopeful|pleased|sad|calm|restless|worried|afraid|intrigued|at ease|troubled|excited|grateful|cheerful)[.!]\z";

        internal bool Accepts(AgentReply reply)
        {
            if (reply == null || !reply.IsValid || reply.Action != "none" || reply.ActionArgs.Length != 0 ||
                reply.AffinityChange != 0 || reply.Speech.Length > (english ? 128 : 30) ||
                !reply.Speech.StartsWith(Fact, StringComparison.Ordinal)) return false;
            string feeling = reply.Speech.Substring(Fact.Length);
            if (feeling.StartsWith(" ", StringComparison.Ordinal)) feeling = feeling.Substring(1);
            return Regex.IsMatch(feeling, english ? EnFeeling : ZhFeeling, RegexOptions.CultureInvariant);
        }
    }
}
