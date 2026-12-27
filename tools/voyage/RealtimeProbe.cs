using System;
using System.Diagnostics;
using System.IO;
using UnityEngine;
using IslandTrial;
using Profiler = UnityEngine.Profiling.Profiler;

/// <summary>仅注入常速测试副本。记录单调时钟、输入和内存，不写游戏数据。</summary>
public sealed partial class VoyageProbe
{
    static readonly Stopwatch wall = new Stopwatch();
    static StreamWriter frames, helm, actions;
    static long nextSample;
    static float highestScale;
    static int pausedFrames;
    static long CurrentTick => voyage == null ? -1L : voyage.Tick;
    static double Elapsed => wall.Elapsed.TotalSeconds;

    static StreamWriter BeginFile(string suffix, string header)
    {
        var w = new StreamWriter(Path.Combine(root, mode + "-" + suffix + ".csv"));
        w.WriteLine(header);
        return w;
    }

    static void BeginTrace()
    {
        frames = BeginFile("samples","wallSeconds,frame,tick,scale,peakScale,pausedFrames,dt,allocated,reserved,managed,dbBytes");
        helm = BeginFile("inputs","wallSeconds,tick,waypoint,weigh,drop,sail,rudder,row,drive,turn");
        actions = BeginFile("ui","wallSeconds,tick,operation,button,arg1,arg2");
        actions.AutoFlush = true;
        Application.quitting += EndTrace;
        wall.Start();
    }

    static void EndTrace()
    {
        if (frames == null) return;
        RecordFrame(true);
        frames.Dispose();
        frames = null;
        helm.Dispose();
        actions.Dispose();
    }

    static void CheckRate()
    {
        float speed = Time.timeScale;
        highestScale = Mathf.Max(highestScale, speed);
        if ((speed != 0 && speed != 1) || Mathf.Abs(Time.fixedDeltaTime - .02f) > .000001f)
            Check(false, "unexpected playback rate");
    }

    static void RecordFrame(bool final = false)
    {
        if (frames == null) return;
        CheckRate();
        if (Time.timeScale == 0 && !final) pausedFrames++;
        if (!final && wall.ElapsedMilliseconds < nextSample) return;
        nextSample = wall.ElapsedMilliseconds + 1000;
        var file = new FileInfo(Path.Combine(root,"save.db"));
        long size = file.Exists ? file.Length : 0;
        frames.WriteLine(FormattableString.Invariant($"{Elapsed:F6},{Time.frameCount},{CurrentTick},{Time.timeScale},{highestScale},{pausedFrames},{Time.fixedDeltaTime:R},{Profiler.GetTotalAllocatedMemoryLong()},{Profiler.GetTotalReservedMemoryLong()},{GC.GetTotalMemory(false)},{size}"));
        frames.Flush();
        helm.Flush();
    }

    static void TraceKey(string operation, string button, float a = 0, float b = 0)
    {
        actions.WriteLine(FormattableString.Invariant($"{Elapsed:F6},{CurrentTick},{operation},{button},{a:R},{b:R}"));
    }

    static void TraceHelm(long tick, PilotInput command)
    {
        CheckRate();
        helm.WriteLine(FormattableString.Invariant($"{Elapsed:F6},{tick},{pilot.Waypoint},{command.Weigh},{command.Drop},{command.Sail:R},{command.Rudder:R},{command.Row},{command.Drive:R},{command.Turn:R}"));
    }
}
