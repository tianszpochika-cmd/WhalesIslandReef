using System;
using System.IO;
using Whalebone.Systems.Save;

// 临时 .NET 项目使用 Unity 实际快照，正反两份数据库均为测试工具创建的副本。
internal static class PassageProbe
{
    public static void Main()
    {
        SaveSystem.LegacyDbPath = null;
        SaveSystem.DbPath = Path.GetFullPath("negative.db");
        var negative = SaveSystem.Preview().Status;
        SaveSystem.DbPath = Path.GetFullPath("checked.db");
        var preview = SaveSystem.Preview();
        bool ok = preview.Status == SaveStatus.Ready && SaveSystem.LoadCurrent(preview);
        long tick = ok ? GameState.Voyage.Tick : -1;
        int silver = ok ? GameState.CurrentPlayer.Money : -1;
        Console.WriteLine(FormattableString.Invariant($"{preview.Status},{negative},{tick},{silver}"));
    }
}
