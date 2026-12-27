using System;
using System.Linq;
using System.Text;
using Whalebone.Systems.Crew;

namespace Whalebone.Agent
{
    /// <summary>只将允许共享的本人记忆投影到上下文。没有白名单的事件默认不公开。</summary>
    internal static class AgentMemory
    {
        internal static string PublicNotes(MemorySnapshot snapshot)
        {
            var text = new StringBuilder();
            var allowed = snapshot.Events.AsEnumerable().Reverse().Where(e => e.Kind is "captain_pledge" or "promise" or "public" or "report")
                .OrderByDescending(e => e.Kind == "captain_pledge")
                .ThenByDescending(e => e.Kind == "captain_pledge" ? 1 : e.Importance).Take(3);
            foreach (var entry in allowed)
            {
                text.Append(entry.Kind is "captain_pledge" or "promise" ? "\n承诺「" : "\n见闻「")
                    .Append(Excerpt(entry.Text, 240)).Append("」");
            }
            if (snapshot.Summary.Length != 0)
                text.Append("\n航程摘录「").Append(Excerpt(snapshot.Summary, 760)).Append("」");
            foreach (var turn in snapshot.Recent)
                text.Append("\n对话「").Append(Excerpt(turn, 210)).Append("」");
            return text.ToString();
        }

        internal static string Excerpt(string value, int limit)
        {
            int length = Math.Min(value.Length, limit);
            if (length > 0 && char.IsHighSurrogate(value[length - 1])) length--;
            var fragment = new StringBuilder(length);
            for (int i = 0; i < length; i++)
            {
                char c = value[i];
                fragment.Append(char.IsControl(c) || c == '「' || c == '」' ? ' ' : c);
            }
            return fragment.ToString();
        }
    }
}
