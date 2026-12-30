using System;
using PitchTimer;

// ../../test/timer.test.mjs와 같은 항목을 확인한다. 하나라도 틀리면 0이 아닌 값으로 끝난다.
static class Test
{
    const double M = TimerCore.Minute;
    static int failed;
    static void Equal<T>(T actual, T expected, string what)
    {
        if (Equals(actual, expected)) return;
        failed++; Console.WriteLine($"틀림: {what} — 나온 값 {actual}, 맞는 값 {expected}");
    }

    static int Main()
    {
        var t = new TimerCore(5 * M);
        t.Start(1000); Equal(t.Remaining(61_000), 4 * M, "시작");
        t.Pause(61_000); Equal(t.Remaining(999_000), 4 * M, "멈춤");
        t.Start(200_000); Equal(t.Remaining(260_000), 3 * M, "이어서");
        t.Reset(); Equal(t.Running, false, "처음부터"); Equal(t.Remaining(0), 5 * M, "처음부터");

        t = new TimerCore(5 * M);
        t.Add(M, 0); Equal(t.Total, 6 * M, "시작 전에는 발표 시간을 바꾼다");
        t.Start(0); t.Add(M, 0); Equal(t.Remaining(0), 7 * M, "진행 중에는 남은 시간"); Equal(t.Total, 6 * M, "진행 중에는 발표 시간 그대로");
        t.Reset(); Equal(t.Remaining(0), 6 * M, "되돌리면 발표 시간");

        t = new TimerCore(M);
        t.Add(-M, 0); Equal(t.Total, M, "최소 1분");
        t.Start(0); t.Add(-M, 30_000); Equal(t.Remaining(30_000), 30_000.0, "남은 시간보다 많이 줄이지 않는다");
        t = new TimerCore(TimerCore.Max); t.Add(M, 0); Equal(t.Total, TimerCore.Max, "최대 180분");

        foreach (var (ms, text) in new[] { (5 * M, "5:00"), (59_001, "1:00"), (9_500, "0:10"), (0, "0:00"), (-500, "0:00"), (-999, "0:00"), (-1000, "+0:01"), (-72_400, "+1:12"), (180 * M, "180:00") })
            Equal(TimerCore.Format(ms), text, "시간 표시");

        Equal(TimerCore.PhaseOf(61_000, 5 * M), Phase.Normal, "색"); Equal(TimerCore.PhaseOf(60_000, 5 * M), Phase.Warn, "색"); Equal(TimerCore.PhaseOf(0, 5 * M), Phase.Over, "색");
        Equal(TimerCore.PhaseOf(60_000, M), Phase.Normal, "1분 색"); Equal(TimerCore.PhaseOf(10_000, M), Phase.Warn, "1분 색");

        Equal(TimerCore.CueOf(60_100, 59_900, 5 * M), Cue.Warn, "1분 전 알림"); Equal(TimerCore.CueOf(59_900, 59_700, 5 * M), Cue.None, "알림은 한 번");
        Equal(TimerCore.CueOf(100, -100, 5 * M), Cue.End, "끝 알림"); Equal(TimerCore.CueOf(-100, -300, 5 * M), Cue.None, "끝 알림은 한 번");
        Equal(TimerCore.CueOf(90_000, -5_000, 5 * M), Cue.End, "건너뛰어도 끝 알림");

        foreach (var (ms, light) in new[] { (10_100.0, 0), (10_000, 2), (9_500, 1), (9_000, 2), (200, 1), (0, 0), (-700, 0) }) Equal(TimerCore.Flash(ms), light, "깜빡임 " + ms);
        int on = 0, was = 0;
        for (double ms = 10_500; ms > -500; ms -= 50) { int v = TimerCore.Flash(ms); if (v == 2 && was != 2) on++; was = v; }
        Equal(on, 10, "깜빡이는 횟수");

        Console.WriteLine(failed == 0 ? "모두 통과" : failed + "건 틀림");
        return failed;
    }
}
