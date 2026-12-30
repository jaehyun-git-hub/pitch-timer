using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace PitchTimer
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            // 두 번 실행하면 새로 띄우지 않고 이미 떠 있는 타이머를 보여 준다.
            using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "PitchTimer.Show", out bool first))
            {
                if (!first) { signal.Set(); return; }
                Application.EnableVisualStyles();
                // 발표 중에 오류 창이 화면을 가리지 않게 기록만 남기고 계속한다.
                Application.ThreadException += (o, e) => { try { Directory.CreateDirectory(App.Folder); File.WriteAllText(Path.Combine(App.Folder, "error.txt"), DateTime.Now + "\n" + e.Exception); } catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { } };
                using (var app = new App(signal)) Application.Run();
            }
        }
    }

    sealed class TimerWindow : OverlayWindow
    {
        public delegate bool Handler(ref Message m);
        public Handler OnMessage;
        public TimerWindow() : base("발표 타이머", false) { }
        protected override void WndProc(ref Message m) { if (OnMessage == null || !OnMessage(ref m)) base.WndProc(ref m); }
    }

    sealed class App : IDisposable
    {
        const int WmShowAgain = 0x8001;
        static readonly float[] Scales = { 1, 1.5f, 2.2f };
        static readonly int[] Presets = { 3, 5, 7, 10 };
        // 단축키: 아래 이름과 글자가 순서대로 짝이다(Ctrl+Alt+S/R/F/T).
        static readonly string[] HotIds = { "play", "reset", "full", "show" };
        const string HotKeys = "SRFT";

        readonly TimerCore timer = new TimerCore();
        readonly Stopwatch watch = Stopwatch.StartNew();
        readonly TimerWindow win = new TimerWindow();
        readonly OverlayWindow cover = new OverlayWindow("발표 타이머 테두리", true), tip = new OverlayWindow("발표 타이머 설명", true);
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer ticker = new System.Windows.Forms.Timer { Interval = 50 };
        readonly RegisteredWaitHandle wait;
        readonly HashSet<string> keysReady = new HashSet<string>();

        // 창 위쪽 가운데. 접었다 펼 때 시계가 같은 자리에 있게 한다.
        PointF anchor;
        float scale = 1;
        bool sound = true, full, compact, hover, idle;
        double before, alarmAt = double.NaN, sureUntil, movedAt, hoverSince, raisedAt;
        int light;
        string hoverId, downId, drawn;
        Point lastCursor, grab;
        bool dragging;
        Surface surface;
        View view;
        Rectangle coverFor;

        double Now => watch.Elapsed.TotalMilliseconds;

        public App(EventWaitHandle signal)
        {
            LoadPrefs();
            before = timer.Total;
            win.OnMessage = OnMessage;
            for (int i = 0; i < HotKeys.Length; i++)
                if (Native.RegisterHotKey(win.Handle, i + 1, 0x4003 /* Ctrl+Alt, 누르고 있어도 한 번 */, HotKeys[i])) keysReady.Add(HotIds[i]);
            using (var s = typeof(App).Assembly.GetManifestResourceStream("icon.ico")) tray.Icon = new Icon(s, SystemInformation.SmallIconSize);
            tray.Text = "발표 타이머"; tray.ContextMenu = new ContextMenu(); tray.ContextMenu.Popup += (o, e) => FillMenu();
            tray.MouseClick += (o, e) => { if (e.Button == MouseButtons.Left) ToggleShow(); };
            FillMenu(); tray.Visible = true;
            wait = ThreadPool.RegisterWaitForSingleObject(signal, (o, timeout) => Native.PostMessage(win.Handle, WmShowAgain, IntPtr.Zero, IntPtr.Zero), null, -1, false);
            Show();
            ticker.Tick += (o, e) => { CheckButton(); Tick(); }; ticker.Start();
        }

        public void Dispose()
        {
            ticker.Stop(); wait.Unregister(null); tray.Visible = false; tray.Dispose();
            for (int i = 0; i < HotKeys.Length; i++) Native.UnregisterHotKey(win.Handle, i + 1);
            tip.DestroyHandle(); cover.DestroyHandle(); win.DestroyHandle(); surface?.Dispose();
        }

        // ── 설정 ──
        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PitchTimer");
        static string PrefsFile => Path.Combine(Folder, "settings.txt");
        void LoadPrefs()
        {
            var saved = new Dictionary<string, float>();
            try
            {
                foreach (string line in File.ReadAllLines(PrefsFile))
                {
                    var part = line.Split('=');
                    if (part.Length == 2 && float.TryParse(part[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float n) && !float.IsNaN(n) && Math.Abs(n) < 1e8) saved[part[0]] = n;
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { /* 처음 실행이거나 읽을 수 없으면 기본값을 쓴다 */ }
            if (saved.TryGetValue("minutes", out float minutes)) timer.Set(Math.Round(minutes) * TimerCore.Minute);
            if (saved.TryGetValue("sound", out float on)) sound = on != 0;
            if (saved.TryGetValue("scale", out float s) && Array.IndexOf(Scales, s) >= 0) scale = s;
            if (saved.TryGetValue("x", out float x) && saved.TryGetValue("y", out float y)) anchor = new PointF(x, y); else PlaceOn(Monitor.Primary());
        }
        void SavePrefs()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(PrefsFile, string.Format(CultureInfo.InvariantCulture, "minutes={0}\nsound={1}\nscale={2}\nx={3}\ny={4}\n", timer.Total / TimerCore.Minute, sound ? 1 : 0, scale, anchor.X, anchor.Y));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { /* 저장이 안 되어도 타이머는 쓸 수 있다 */ }
        }

        // ── 창 위치 ──
        void PlaceOn(Monitor m) { float u = m.Dpi * scale; anchor = new PointF(m.Work.Right - 152 * u - 24 * m.Dpi, m.Work.Top + 24 * m.Dpi); }
        Rectangle Place(Monitor m)
        {
            if (full) return m.Bounds;
            var b = m.Bounds; var size = Painter.SizeOf(compact, m.Dpi * scale);
            float x = Math.Min(Math.Max(anchor.X - size.Width / 2f, b.Left), b.Right - size.Width), y = Math.Min(Math.Max(anchor.Y, b.Top), b.Bottom - size.Height);
            return new Rectangle(new Point((int)Math.Round(x), (int)Math.Round(y)), size);
        }

        // ── 보이기와 숨기기 ──
        void Show() { if (!win.Visible) win.Show(); drawn = null; Tick(); SetCover(); if (!cover.Visible) win.Raise(); }
        void ToggleShow() { if (!win.Visible) { Show(); return; } EndDrag(); win.Hide(); tip.Hide(); SetCover(); }
        // 크기를 바꾼 뒤 Show가 자리를 한 번 더 잡는다. 창 관리 프로그램이 전체 화면을 풀면서 창을 옮기는 경우가 있다.
        void SetFull(bool on) { EndDrag(); full = on; hover = false; drawn = null; Tick(); Show(); }
        void NextMonitor()
        {
            var all = Monitor.All(); var here = Monitor.At(anchor).Handle; int i = all.FindIndex(m => m.Handle == here);
            PlaceOn(all[(i + 1) % all.Count]); SavePrefs(); Show();
        }
        void SetCover()
        {
            // 타이머를 숨겼으면 깜빡이지 않는다.
            if (light != 2 || !win.Visible) { if (cover.Visible) cover.Hide(); return; }
            var m = Monitor.At(anchor);
            if (coverFor != m.Bounds) { using (var s = Painter.Cover(m.Bounds.Size, m.Dpi)) cover.Paint(s, m.Bounds.Location); coverFor = m.Bounds; }
            if (!cover.Visible) cover.Show();
            // 작은 타이머는 테두리 위에, 전체 화면 타이머는 테두리 아래에 둔다.
            if (full) cover.Raise(); else win.Raise();
        }

        void FillMenu()
        {
            var menu = tray.ContextMenu.MenuItems; menu.Clear();
            void Item(string text, string key, Action run, bool enabled = true)
            {
                if (key != null && keysReady.Contains(key)) text += "\tCtrl+Alt+" + HotKeys[Array.IndexOf(HotIds, key)];
                menu.Add(new MenuItem(text, (o, e) => run()) { Enabled = enabled });
            }
            Item(win.Visible ? "타이머 숨기기" : "타이머 보이기", "show", ToggleShow);
            menu.Add("-");
            Item(timer.Running ? "멈춤" : "시작", "play", () => Run("play"));
            Item("처음부터", "reset", () => Run("reset"));
            Item(full ? "작은 창으로" : "전체 화면", "full", () => Command("full"));
            Item("다른 모니터로 옮기기", null, NextMonitor, Monitor.All().Count > 1);
            menu.Add("-");
            Item("종료", null, Application.ExitThread);
        }

        // 단축키와 메뉴
        void Command(string id)
        {
            if (id == "show") ToggleShow();
            else if (id == "full") SetFull(!full);
            else Run(id);
        }
        // 타이머 안의 단추
        void Run(string id)
        {
            double now = Now;
            if (id.StartsWith("set")) { timer.Set(int.Parse(id.Substring(3)) * TimerCore.Minute); before = timer.Total; SavePrefs(); }
            else if (id == "minus" || id == "plus") { timer.Add(id == "plus" ? TimerCore.Minute : -TimerCore.Minute, now); before = timer.Remaining(now); SavePrefs(); }
            else if (id == "play") timer.Toggle(now);
            else if (id == "reset") { timer.Reset(); before = timer.Total; }
            else if (id == "sound") { sound = !sound; SavePrefs(); if (sound) Bell.Ring(1); }
            else if (id == "size") { scale = Scales[(Array.IndexOf(Scales, scale) + 1) % Scales.Length]; SavePrefs(); }
            else if (id == "full") { SetFull(!full); return; }
            // 진행 중에 잘못 눌러 시간이 사라지지 않도록 한 번 더 확인한다.
            else if (id == "quit") { if (!timer.Running || now < sureUntil) { Application.ExitThread(); return; } sureUntil = now + 2500; }
            Tick();
        }

        // ── 화면 갱신 ──
        void Tick()
        {
            double now = Now, left = timer.Remaining(now); var cue = TimerCore.CueOf(before, left, timer.Total);
            before = left;
            if (cue == Cue.Warn && sound) Bell.Ring(1);
            if (cue == Cue.End) { if (sound) Bell.Ring(3); alarmAt = Native.AnimationsOn() ? now : double.NaN; }
            if (left > 0) alarmAt = double.NaN;
            int next = timer.Running ? TimerCore.Flash(left) : 0;
            if (next != light) { light = next; SetCover(); }
            if (!win.Visible) return;

            var cursor = Native.CursorPos();
            if (cursor != lastCursor) { lastCursor = cursor; movedAt = now; }
            if (!dragging) hover = win.Bounds.Contains(cursor) && (!full || now - movedAt < 2500);
            // 진행 중에 마우스를 치우면 시계만 남긴다.
            bool quiet = timer.Running && !hover && !dragging;
            // 끄는 동안에는 창 크기를 바꾸지 않는다.
            if (!dragging) compact = quiet && !full;
            Render(now, left, quiet);

            string over = hover && !dragging && view.Tools ? HitTest(cursor) : null;
            if (over != hoverId) { hoverId = over; hoverSince = now; tip.Hide(); Render(now, left, quiet); }
            else if (hoverId != null && downId == null && !tip.Visible && now - hoverSince > 600 && now - hoverSince < 700) ShowTip();
            if (idle != (quiet && full)) { idle = quiet && full; if (Native.WindowFromPoint(new Native.POINT { X = cursor.X, Y = cursor.Y }) == win.Handle) SetPointer(); }
            // 나중에 열린 전체 화면 슬라이드 쇼가 위로 올라올 수 있어 주기적으로 맨 위로 올린다.
            if (now - raisedAt > 1500 && !Native.MenuOpen()) { raisedAt = now; win.Raise(); if (full && cover.Visible) cover.Raise(); if (tip.Visible) tip.Raise(); }
        }

        void Render(double now, double left, bool quiet)
        {
            var m = Monitor.At(anchor); var place = dragging ? win.Bounds : Place(m);
            float u = full ? m.Dpi : m.Dpi * scale; if (dragging) u = view.Unit;
            var v = new View
            {
                Clock = TimerCore.Format(left), Phase = TimerCore.PhaseOf(left, timer.Total), Red = light == 2 && !full, Full = full, Compact = compact, Tools = dragging ? view.Tools : !quiet, Muted = !sound, Unit = u,
                Dim = now - alarmAt < 3000 && (int)((now - alarmAt) / 250) % 2 == 1, Progress = (float)Math.Min(1, Math.Max(0, left / timer.Total)), Hover = hoverId, Down = downId,
            };
            bool locked = timer.Running && left > 0, sure = timer.Running && now < sureUntil;
            string play = timer.Running ? "멈춤" : timer.Fresh ? "시작" : "이어서";
            // 바뀐 것이 없으면 다시 그리지 않는다.
            string state = string.Join("|", v.Clock, v.Phase, v.Red, v.Dim, full, compact, quiet, sound, u, place, (int)(v.Progress * place.Width), hoverId, downId, locked, sure, play, timer.Total);
            if (state == drawn) return;
            drawn = state;

            var presets = new List<Button>();
            // 진행 중에 시간 단추를 잘못 눌러 처음으로 돌아가지 않게 막는다. 시간이 끝난 뒤에는 다음 발표를 바로 고를 수 있다.
            foreach (int min in Presets) presets.Add(new Button { Id = "set" + min, Text = min + "분", Flex = 1, Pressed = timer.Total == min * TimerCore.Minute, Disabled = locked });
            presets.Add(new Button { Id = "minus", Text = "−1", Flex = .8f, Look = Look.Outline, Tip = "1분 줄이기" });
            presets.Add(new Button { Id = "plus", Text = "+1", Flex = .8f, Look = Look.Outline, Tip = "1분 늘리기" });
            var actions = new List<Button>
            {
                new Button { Id = "play", Text = play, Flex = 1.25f, Look = Look.Main },
                new Button { Id = "reset", Text = "처음부터", Flex = 1.75f },
                new Button { Id = "sound", Width = 36 * u, Look = Look.Icon, Tip = sound ? "소리 끄기" : "소리 켜기" },
            };
            if (!full) actions.Add(new Button { Id = "size", Width = 36 * u, Look = Look.Icon, Tip = "창 크기 바꾸기" });
            actions.Add(new Button { Id = "full", Width = 36 * u, Look = Look.Icon, Tip = full ? "작은 창으로" : "전체 화면" });
            actions.Add(sure
                ? new Button { Id = "quit", Text = "끝내기", Width = Painter.TextWidth("끝내기", (full ? 16 : 13.1f) * u) + 12 * u, Look = Look.Main }
                : new Button { Id = "quit", Width = 36 * u, Look = Look.Icon, Tip = "끝내기" });
            Painter.Place(v, presets, actions, place.Size);
            view = v;

            if (surface == null || surface.Size != place.Size) { var next = new Surface(place.Size); surface?.Dispose(); surface = next; }
            Painter.Draw(surface, v);
            win.Paint(surface, place.Location);
        }

        string HitTest(Point screen)
        {
            if (view == null || !view.Tools) return null;
            var p = new PointF(screen.X - win.Bounds.X, screen.Y - win.Bounds.Y); var hit = view.Buttons.Find(b => b.Rect.Contains(p));
            return hit == null || hit.Disabled ? null : hit.Id;
        }

        // 끌거나 두 번 눌러 전체 화면으로 바꿀 수 있는 곳: 단추 두 줄의 위쪽 전체
        bool OnClock(Point screen) => view != null && (!view.Tools || screen.Y - win.Bounds.Y < view.Buttons[0].Rect.Top - 6 * view.Unit);

        void ShowTip()
        {
            var b = view.Buttons.Find(x => x.Id == hoverId); if (b?.Tip == null) return;
            var m = Monitor.At(anchor);
            using (var s = Painter.Tip(b.Tip, m.Dpi))
            {
                int x = (int)(win.Bounds.X + b.Rect.X + b.Rect.Width / 2 - s.Size.Width / 2f), y = (int)(win.Bounds.Y + b.Rect.Bottom + 8 * m.Dpi);
                x = Math.Max(m.Bounds.Left, Math.Min(x, m.Bounds.Right - s.Size.Width));
                if (y + s.Size.Height > m.Bounds.Bottom) y = (int)(win.Bounds.Y + b.Rect.Top - 8 * m.Dpi) - s.Size.Height;
                tip.Paint(s, new Point(x, y));
            }
            tip.Show();
        }
        void SetPointer() { Native.SetCursor(idle ? IntPtr.Zero : Cursors.Arrow.Handle); }

        // ── 마우스와 단축키 ──
        void EndDrag()
        {
            downId = null;
            if (!dragging) return;
            dragging = false; ticker.Interval = 50; Native.ReleaseCapture();
            anchor = new PointF(win.Bounds.X + win.Bounds.Width / 2f, win.Bounds.Y); drawn = null; SavePrefs();
            SetCover(); // 다른 모니터로 옮겼으면 테두리도 따라간다.
        }
        // 선택되지 않는 창은 마우스가 창 밖으로 빠르게 나가면 단추를 뗀 신호를 못 받을 수 있어 직접 확인한다.
        void CheckButton()
        {
            if (!dragging && downId == null) return;
            if (!Native.ButtonDown()) { Native.ReleaseCapture(); EndDrag(); return; }
            if (dragging) { var c = Native.CursorPos(); win.MoveTo(new Point(c.X - grab.X, c.Y - grab.Y)); }
        }

        // 처리를 끝냈으면 true
        bool OnMessage(ref Message m)
        {
            // 끌 때는 지금 마우스 위치를, 누르고 뗄 때는 누른 순간의 위치를 쓴다.
            Point cursor = Native.CursorPos(), at = win.Bounds.Location + new Size((short)(long)m.LParam, (short)((long)m.LParam >> 16));
            switch (m.Msg)
            {
                case 0x21: m.Result = (IntPtr)3; return true; // 눌러도 이 창이 선택되지 않게 한다.
                case 0x20: SetPointer(); m.Result = (IntPtr)1; return true;
                case 0x201: // 왼쪽 단추 누름
                    tip.Hide(); movedAt = Now;
                    downId = HitTest(at);
                    if (downId != null) Native.SetCapture(win.Handle);
                    else if (!full && OnClock(at)) { dragging = true; ticker.Interval = 15; grab = new Point(at.X - win.Bounds.X, at.Y - win.Bounds.Y); Native.SetCapture(win.Handle); }
                    Tick(); return true;
                case 0x200: // 움직임
                    if (dragging) win.MoveTo(new Point(cursor.X - grab.X, cursor.Y - grab.Y));
                    return true;
                case 0x202: // 뗌
                    if (dragging) { win.MoveTo(new Point(at.X - grab.X, at.Y - grab.Y)); EndDrag(); Tick(); return true; }
                    string id = downId; downId = null; Native.ReleaseCapture();
                    if (id != null && id == HitTest(at)) Run(id); else Tick();
                    return true;
                case 0x203: // 두 번 누름: 단추 위에서는 한 번 더 누른 것으로, 시계 위에서는 전체 화면으로
                    downId = HitTest(at);
                    if (downId != null) { Native.SetCapture(win.Handle); Tick(); }
                    else if (OnClock(at)) SetFull(!full);
                    return true;
                case 0x215: if (m.LParam != win.Handle) EndDrag(); return true; // 다른 창이 마우스를 가져감
                case 0x312: Command(HotIds[(int)m.WParam - 1]); return true;
                case 0x7E: case 0x2E0: // 모니터 구성이나 배율이 바뀜
                    coverFor = Rectangle.Empty; drawn = null;
                    if (ticker.Enabled && !dragging) { Tick(); SetCover(); }
                    return true;
                case WmShowAgain: Show(); return true;
            }
            return false;
        }
    }
}
