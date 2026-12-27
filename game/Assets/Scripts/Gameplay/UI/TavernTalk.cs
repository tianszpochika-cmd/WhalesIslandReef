using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Whalebone.Agent;
using Whalebone.Systems.Crew;
using Whalebone.Systems.Save;
using static Whalebone.Gameplay.UI.BookStyle;
using static Whalebone.Gameplay.UI.MarketText;

namespace Whalebone.Gameplay.UI
{
    /// <summary>本机模型问询单独显示。预览、换人和返回均不调用模型。只有明确点选才提交本次选中的事实。</summary>
    internal sealed partial class PortOffice
    {
        private Button askCrew, askNow, switchActor;
        private readonly Button[] topics=new Button[3];
        private RectTransform talk;
        private Text speaker,fact,speech,response,disclosure;
        private TaleShare topic;
        private PortTaleSession narrator;
        private TalePreview draft;
        private CrewMember[] speakers;
        private int actorIndex;
        private bool telling, wasEnglish;
        private float nextAsk;

        private void BuildTales()
        {
            talk=Element(root,"CrewTales",0,0,1552,928);
            speaker=Print(talk,"TaleSpeaker","",-530,225,400,75,34,Gold);
            switchActor=Button(talk,"TaleNext",T("换位船员","Next hand"),-161,225,238,NextSpeaker);
            var choices=new[] {T("本港所见","At this port"),T("转述上次异港交易","Share a past trade"),
                T("转述异港见闻","Share a sighting")};
            for (int i=0;i<topics.Length;++i)
            {
                var selected=(TaleShare)i;
                topics[i]=Button(talk,"TaleTopic"+i,choices[i],-386,103-i*89,683,()=> ChooseTopic(selected));
            }
            Paper(talk,"Rule",-387,-153,682,2,Line);
            disclosure=Print(talk,"TalePrivacy","",-379,-278,695,183,24,Soft);
            var page=Paper(talk,"TaleCard",371,-77,714,696,PaperTint);
            Print(page,"Approval",T("本次话题","Topic to share"),0,288,635,70,32,Pen);
            fact=Print(page,"TaleFact","",0,189,635,119,25,Bronze);
            Paper(page,"Divider",0,111,634,2,new Color32(170,139,93,255));
            speech=Print(page,"TaleSpeech","",0,15,635,171,28,Pen);
            response=Print(page,"TaleResponse","",0,-151,635,140,23,Bronze);
            askNow=Button(page,"TaleSend","",0,-280,628,RequestOrCancel);
            talk.gameObject.SetActive(false);
        }

        private bool InFront() => telling && Visible && talk.gameObject.activeInHierarchy &&
            Application.isFocused && Time.timeScale>0 && wasEnglish==Localization.IsEnglish && !host.RequiresReload;

        private void OpenTales()
        {
            if (!asking || !Visible || telling || latest==null || !Application.isFocused || GameState.CurrentShip==null) return;
            speakers=GameState.CrewAgents.Where(c=>GameState.CurrentShip.CrewIds.Contains(c.Id)).ToArray();
            if (speakers.Length==0) return;
            actorIndex=0;
            wasEnglish=Localization.IsEnglish;
            telling=true;
            bulletin.gameObject.SetActive(false);
            talk.gameObject.SetActive(true);
            title.text=T("船员说法","From the crew");
            report.text=T("港口闲谈","Harbour talk");
            back.GetComponentInChildren<Text>().text=T("返回消息","News");
            NextTopicSession();
            Focus(back);
        }

        private void NextTopicSession()
        {
            narrator?.Dispose();
            var person=speakers[actorIndex];
            speaker.text=WatchText.Name(person.DisplayName);
            face.sprite=crewPortrait(person.Id);
            face.enabled=face.sprite;
            switchActor.interactable=speakers.Length>1;
            narrator=new PortTaleSession(host,person,InFront,wasEnglish);
            ChooseTopic(TaleShare.LocalOnly);
        }

        private void NextSpeaker()
        {
            if (!InFront() || speakers.Length<2) return;
            actorIndex=(actorIndex+1)%speakers.Length;
            NextTopicSession();
        }

        private void CheckLanguage()
        {
            if (!InFront()) CloseTales(true);
        }

        private void CloseTales(bool reopen)
        {
            if (!telling) return;
            telling=false;
            face.sprite=merchant;
            face.enabled=merchant;
            narrator?.Dispose();
            narrator=null;
            draft=null;
            speakers=null;
            speech.text=fact.text=response.text="";
            talk.gameObject.SetActive(false);
            readAgain.interactable=true;
            back.GetComponentInChildren<Text>().text=T("返回集市","Market");
            if (!reopen) return;
            title.text=T("港口消息","Port news");
            bulletin.gameObject.SetActive(true);
            Refresh();
            Focus(back);
        }

        private void ChooseTopic(TaleShare next)
        {
            if (!InFront()) return;
            topic=next;
            narrator.Cancel();
            draft=narrator.Preview(topic);
            nextAsk=Time.unscaledTime+.28f;
            fact.text=string.IsNullOrWhiteSpace(draft.Fact) ? T("暂无已核实的消息。","No verified observation.") : draft.Fact;
            speech.text="";
            disclosure.text=T("确认后才向本机模型发送消息、岗位、船员编号和提问。私人记忆和金额不会发送。回复不改变价格、好感或船舶状态。",
                "Only confirmation sends the selected topic, role, crew ID and a fixed prompt to the local model. No private memories or amounts. It cannot change prices, relationships or the ship.");
            for (int i=0;i<topics.Length;i++)
            {
                var colors=topics[i].colors;
                colors.normalColor=(int)topic==i ? Teal : new Color32(25,59,68,255);
                topics[i].colors=colors;
            }
            SetTaleState(draft.Status);
        }

        private void SetTaleState(TaleStatus status)
        {
            if (status==TaleStatus.Changed)
            {
                draft=null;
                fact.text="—";
                speech.text="";
            }
            bool busy=status==TaleStatus.Busy && draft==null;
            readAgain.interactable=!busy;
            askNow.interactable=busy || draft?.CanRequest==true;
            askNow.GetComponentInChildren<Text>().text=busy ? T("取消问询","Cancel") :
                T("确认并请船员讲述","Confirm and ask");
            response.text=status switch
            {
                TaleStatus.Ready => T("核对上方内容。船员只会谈论这一条消息。","Review the topic above. Only this topic will be shared."),
                TaleStatus.Received => T("船员的个人看法，仅供参考。","Personal impression. Verify prices at the counter."),
                TaleStatus.Offline => T("本地模型未连接或会话已过期。上方保留已核实的消息。",
                    "Local model unavailable or session expired. The verified fact remains above."),
                TaleStatus.CrewUnsupported => T("此船员未启用本地讲述，可以换一位船员。","This hand is unavailable. Choose another."),
                TaleStatus.NoNews => T("还没有这类见闻。请换个话题。","No matching news. Choose a different topic."),
                TaleStatus.Timeout => T("等候超时，重新问询后可再试。","Timed out. Refresh to try again."),
                TaleStatus.Rejected => T("回复与话题不符，已保留原消息。","Reply could not be verified. Original fact retained."),
                TaleStatus.Busy => busy ? T("正在听船员讲述……","Listening…") : T("上一轮尚未结束，请稍后刷新。","Previous request pending. Refresh shortly."),
                TaleStatus.Cancelled => T("已取消。","Cancelled."),
                _ => T("情况已改变，请重新问询。","Conditions changed. Refresh this topic.")
            };
        }

        private async void RequestOrCancel()
        {
            if (!InFront() || narrator==null) return;
            if (narrator.Busy)
            {
                narrator.Cancel();
                SetTaleState(TaleStatus.Cancelled);
                return;
            }
            if (draft?.CanRequest!=true || Time.unscaledTime<nextAsk) return;
            var active=narrator;
            var confirmed=draft;
            draft=null;
            SetTaleState(TaleStatus.Busy);
            try
            {
                var result=await active.TellAsync(confirmed);
                if (active!=narrator || !InFront() || draft!=null) return;
                if (result.HasSpeech) speech.text=result.Speech;
                SetTaleState(result.Status);
            }
            catch (Exception)
            {
                if (active==narrator && InFront()) SetTaleState(TaleStatus.Unavailable);
            }
        }
    }
}
