using System;
using System.Collections.Generic;
using System.Linq;

namespace Whalebone.Systems.Factions
{
    /// <summary>两港轮值的中性旗号。只表示游戏局势，不对历史国名作绑定。</summary>
    public enum MaritimePower { Anchor=1, Gull=2, Sun=3, Star=4 }

    /// <summary>从游戏时钟和已结案事项生成的只读港令。当前时刻不由客户端按钮决定。</summary>
    public sealed class PortWarrant
    {
        public string Port { get; }
        public long Day { get; }
        public MaritimePower Authority { get; }
        public MaritimePower Other { get; }
        public bool War { get; }
        public bool Inspection { get; }
        public bool Wanted { get; }
        public bool Detained { get; }
        public int Reputation { get; }
        public int RebateBps { get; }
        public long ChangeAt { get; }
        public long ClearAt { get; }
        public long ReleaseAt { get; }
        public string Supply { get; }
        public string Embargo { get; }
        public bool Recognized { get; }
        public int PremiumBps => War ? 11000 : 10000;

        internal PortWarrant(ForeignOffice office,string port,bool town,long day,long tick)
        {
            Port=port;
            Day=day;
            // 游戏日从凌晨换日。第一天正午开战，随后每两个游戏日轮换一对执旗方。
            long midnight=tick-(tick%60000+20000)%60000;
            long hour=tick-midnight;
            int pair=(int)(Day/2%2)*2;
            Authority=(MaritimePower)(pair+(town?1:2));
            Other=(MaritimePower)(pair+(town?2:1));
            War=Day%2==0 && hour>=30000;
            Supply=town?"timber":"silk";
            Embargo=town?"tobacco":"dye";
            Reputation=office.Score(Authority);
            Recognized=office.LastSupply(Authority)==Day;
            ClearAt=office.Clear(Authority);
            ReleaseAt=office.Release(Authority);
            Detained=tick<ReleaseAt;
            Wanted=tick<ClearAt;
            RebateBps=Reputation>=8 ? 150 : Reputation>=4 ? 100 : 0;
            Inspection=War && (Wanted || (hour-30000)%10000<5000);
            long next=Day%2!=0 ? 60000 : !War ? 30000 :
                Wanted ? 60000 : Math.Min(60000,hour+5000-hour%5000);
            long edge=tick>long.MaxValue-(next-hour)?long.MaxValue:tick+(next-hour);
            if (Wanted) edge=Math.Min(edge,ClearAt);
            if (Detained) edge=Math.Min(edge,ReleaseAt);
            ChangeAt=edge;
        }

        internal bool Same(PortWarrant b) => b!=null && Day==b.Day && Port==b.Port &&
            Authority==b.Authority && War==b.War && Inspection==b.Inspection && Wanted==b.Wanted &&
            Detained==b.Detained && Reputation==b.Reputation && Recognized==b.Recognized &&
            ReleaseAt==b.ReleaseAt && ClearAt==b.ClearAt;

        /// <summary>停靠与救援不受限制。只限制普通商品通行，旧报价重新核对。</summary>
        public bool Banned(string item) => War && Embargo==item;
        internal bool Applies(string item) => Detained || RebateBps>0 || Wanted ||
            War && (item==Embargo || item==Supply);

        internal static bool Same(PortWarrant a,PortWarrant b) => a==null?b==null:a.Same(b);
    }

    /// <summary>声望、查扣与放行的唯一写者。只接受已经过市场复算的交易事实，可从零重放。</summary>
    internal sealed class ForeignOffice
    {
        internal const string Legal="trade-warrant-v1", Covert="trade-covert-v1";
        internal const string Mark="_warrant1";
        internal const string PaidSearch="trade-patrol-v1", HeldSearch="trade-custody-v1";
        private readonly int[] values=new int[4];
        private readonly long[] awarded={-1,-1,-1,-1};
        private readonly long[] wanted=new long[4], detained=new long[4];
        internal int Entries { get; private set; }
        internal int Confiscated { get; private set; }
        internal long Paid { get; private set; }
        internal long LastTick { get; private set; }
        internal int Score(MaritimePower id)=>values[(int)id-1];
        internal long LastSupply(MaritimePower id)=>awarded[(int)id-1];
        internal long Clear(MaritimePower id)=>wanted[(int)id-1];
        internal long Release(MaritimePower id)=>detained[(int)id-1];

        private void Change(MaritimePower id,int delta)
        {
            int index=(int)id-1;
            values[index]=Math.Max(-100,Math.Min(100,values[index]+delta));
        }

        internal void Apply(PortWarrant order,long tick,bool supplies,bool covert,bool seized,long fine,int pieces,bool paidAtSea)
        {
            if (tick<LastTick || order.Detained || pieces<=0 || fine<0 || fine>6L*pieces || seized!=(covert && order.Inspection))
                throw new InvalidOperationException("重复或无效的检查记录");
            int n=(int)order.Authority-1;
            if (covert)
            {
                Change(order.Authority,seized?-6:-2);
                if (seized)
                {
                    detained[n]=paidAtSea?tick:checked(tick+1500);
                    wanted[n]=checked(tick+18000);
                    Paid=checked(Paid+fine);
                    Confiscated=checked(Confiscated+pieces);
                }
            }
            else if (order.War && supplies && !order.Recognized)
            {
                awarded[n]=order.Day;
                Change(order.Authority,4);
                Change(order.Other,-1);
            }
            LastTick=tick;
            Entries++;
        }

        private static string Name(int index)=>"ensign_v1_"+(char)('1'+index);

        // 不解释旧国名。仅本版本的四个保留键由可重放凭证生成。
        internal Dictionary<string,int> Project(Dictionary<string,int> original)
        {
            var copy=new Dictionary<string,int>(original,StringComparer.Ordinal);
            if (Entries!=0) for(int i=0;i<4;i++) copy[Name(i)]=values[i];
            return copy;
        }

        internal bool UsesReservedKey(Dictionary<string,int> stored)
        {
            for (int i=0;i<4;i++) if (stored.ContainsKey(Name(i))) return true;
            return false;
        }

        internal bool Matches(Dictionary<string,int> stored)
        {
            if (Entries==0) return true;
            for(int i=0;i<4;i++)
            {
                bool exists=stored.TryGetValue(Name(i),out int score);
                if (!exists || score!=values[i]) return false;
            }
            return true;
        }

        internal static bool SameScores(Dictionary<string,int> a,Dictionary<string,int> b)=>
            a!=null && b!=null && a.Count==b.Count && a.All(x=>b.TryGetValue(x.Key,out int score) && x.Value==score);
    }
}
