using System;

namespace PitchTimer
{
    // 시간 계산만 담당한다. ../mac/TimerCore.swift와 규칙이 같아야 한다. 단위는 모두 밀리초.
    public sealed class TimerCore
    {
        public const double Minute = 60_000, Max = 180 * Minute;
        double left;
        double? endAt;

        public TimerCore(double total = 5 * Minute) { Set(total); }
        public double Total { get; private set; }
        public bool Running => endAt.HasValue;
        // 시작한 적이 없거나 처음으로 되돌린 상태
        public bool Fresh => !Running && left == Total;

        public void Set(double total) { Total = Math.Min(Max, Math.Max(Minute, total)); left = Total; endAt = null; }
        public double Remaining(double now) => endAt.HasValue ? endAt.Value - now : left;
        public void Start(double now) { if (!Running) endAt = now + left; }
        public void Pause(double now) { if (endAt.HasValue) { left = endAt.Value - now; endAt = null; } }
        public void Toggle(double now) { if (Running) Pause(now); else Start(now); }
        public void Reset() { endAt = null; left = Total; }

        // 시작 전에는 발표 시간을 바꾸고, 진행 중에는 남은 시간만 늘리거나 줄인다.
        public void Add(double ms, double now)
        {
            if (Fresh) { Set(Total + ms); return; }
            if (ms < 0 && Remaining(now) + ms <= 0) return;
            if (endAt.HasValue) endAt += ms; else left += ms;
        }

        public static double WarnAt(double total) => total > Minute ? Minute : 10_000;

        public static string Format(double ms)
        {
            bool over = ms <= -1000;
            int s = over ? (int)Math.Floor(-ms / 1000) : Math.Max(0, (int)Math.Ceiling(ms / 1000));
            return (over ? "+" : "") + s / 60 + ":" + (s % 60).ToString("00");
        }

        public static Phase PhaseOf(double ms, double total) => ms <= 0 ? Phase.Over : ms <= WarnAt(total) ? Phase.Warn : Phase.Normal;

        // 마지막 10초 깜빡임. 0은 깜빡이는 구간이 아님, 1은 꺼진 순간, 2는 켜진 순간. 숫자가 바뀔 때마다 0.4초 켜진다.
        public static int Flash(double ms) => ms <= 0 || ms > 10_000 ? 0 : (10_000 - ms) % 1000 < 400 ? 2 : 1;

        // 직전 화면과 지금 사이에 알림 시점을 지났는지 본다.
        public static Cue CueOf(double before, double after, double total)
        {
            if (before > 0 && after <= 0) return Cue.End;
            double w = WarnAt(total);
            return before > w && after <= w ? Cue.Warn : Cue.None;
        }
    }

    public enum Phase { Normal, Warn, Over }
    public enum Cue { None, Warn, End }
}
