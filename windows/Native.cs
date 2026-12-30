using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PitchTimer
{
    // 윈도우 기본 기능을 부르는 부분
    static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int W, H; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; public Rectangle ToRectangle() => Rectangle.FromLTRB(L, T, R, B); }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLEND { public byte Op, Flags, Alpha, Format; }
        [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int Size; public RECT Monitor, Work; public int Flags; }
        [StructLayout(LayoutKind.Sequential)] public struct GUITHREADINFO { public int Size, Flags; public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret; public RECT CaretRect; }
        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant, Colors; }
        public delegate bool MonitorProc(IntPtr monitor, IntPtr dc, ref RECT rect, IntPtr data);

        [DllImport("user32")] public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dst, ref POINT pos, ref SIZE size, IntPtr src, ref POINT srcPos, int key, ref BLEND blend, int flags);
        [DllImport("user32")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32")] public static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32")] public static extern IntPtr SetCapture(IntPtr hwnd);
        [DllImport("user32")] public static extern bool ReleaseCapture();
        [DllImport("user32")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32")] static extern int GetSystemMetrics(int index);
        [DllImport("user32")] public static extern IntPtr SetCursor(IntPtr cursor);
        [DllImport("user32")] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint key);
        [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32")] public static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32")] public static extern IntPtr MonitorFromPoint(POINT p, int flags);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
        [DllImport("user32")] public static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorProc proc, IntPtr data);
        [DllImport("user32")] public static extern bool GetGUIThreadInfo(int thread, ref GUITHREADINFO info);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern bool SystemParametersInfo(int action, int param, out int value, int ini);
        [DllImport("shcore")] public static extern int GetDpiForMonitor(IntPtr monitor, int type, out int x, out int y);
        [DllImport("kernel32")] public static extern int GetCurrentThreadId();
        [DllImport("gdi32")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO info, int usage, out IntPtr bits, IntPtr section, int offset);
        [DllImport("gdi32")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("winmm", CharSet = CharSet.Unicode)] public static extern bool PlaySound(IntPtr sound, IntPtr module, int flags);

        public static Point CursorPos() { GetCursorPos(out var p); return new Point(p.X, p.Y); }
        // 지금 주 단추를 누르고 있는지(왼손잡이 설정이면 오른쪽 단추)
        public static bool ButtonDown() => GetAsyncKeyState(GetSystemMetrics(23) != 0 ? 2 : 1) < 0;
        // 메뉴가 열려 있는 동안에는 타이머를 맨 위로 올리지 않는다(메뉴를 가리지 않게).
        public static bool MenuOpen()
        {
            var info = new GUITHREADINFO { Size = Marshal.SizeOf(typeof(GUITHREADINFO)) };
            return GetGUIThreadInfo(GetCurrentThreadId(), ref info) && (info.Flags & 0x14) != 0;
        }
        public static bool AnimationsOn() => !SystemParametersInfo(0x1042, 0, out int on, 0) || on != 0;
    }

    sealed class Monitor
    {
        public IntPtr Handle; public Rectangle Bounds, Work; public float Dpi = 1;

        static Monitor Read(IntPtr handle)
        {
            var info = new Native.MONITORINFO { Size = Marshal.SizeOf(typeof(Native.MONITORINFO)) };
            Native.GetMonitorInfo(handle, ref info);
            var m = new Monitor { Handle = handle, Bounds = info.Monitor.ToRectangle(), Work = info.Work.ToRectangle() };
            if (Native.GetDpiForMonitor(handle, 0, out int x, out _) == 0 && x > 0) m.Dpi = x / 96f;
            return m;
        }
        public static Monitor At(PointF p) => Read(Native.MonitorFromPoint(new Native.POINT { X = (int)Math.Round(p.X), Y = (int)Math.Round(p.Y) }, 2));
        public static Monitor Primary() => Read(Native.MonitorFromPoint(new Native.POINT(), 1));
        public static List<Monitor> All()
        {
            var handles = new List<IntPtr>();
            Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref Native.RECT r, IntPtr d) => { handles.Add(h); return true; }, IntPtr.Zero);
            return handles.ConvertAll(Read);
        }
    }

    // 투명도를 가진 그림판. Image에 그린 내용이 그대로 창에 올라간다.
    sealed class Surface : IDisposable
    {
        public readonly Size Size; public readonly Bitmap Image; public readonly IntPtr Dc, Bits;
        readonly IntPtr bitmap, old;

        public Surface(Size size)
        {
            Size = size;
            var info = new Native.BITMAPINFO { Size = 40, Width = size.Width, Height = -size.Height, Planes = 1, BitCount = 32 };
            Dc = Native.CreateCompatibleDC(IntPtr.Zero);
            bitmap = Native.CreateDIBSection(Dc, ref info, 0, out Bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero) { Native.DeleteDC(Dc); throw new OutOfMemoryException("그림판을 만들 수 없음"); }
            old = Native.SelectObject(Dc, bitmap);
            Image = new Bitmap(size.Width, size.Height, size.Width * 4, PixelFormat.Format32bppPArgb, Bits);
        }
        public void Dispose() { Image.Dispose(); Native.SelectObject(Dc, old); Native.DeleteObject(bitmap); Native.DeleteDC(Dc); }
    }

    // 항상 위에 있고, 눌러도 선택되지 않는 창. PPT가 선택된 상태로 남아 리모컨이 계속 동작한다.
    class OverlayWindow : NativeWindow
    {
        const uint NoSize = 1, NoMove = 2, NoActivate = 0x10, ShowFlag = 0x40, HideFlag = 0x80;
        static readonly IntPtr TopMost = new IntPtr(-1);
        public Rectangle Bounds { get; private set; }
        public bool Visible { get; private set; }

        public OverlayWindow(string title, bool clickThrough)
        {
            CreateHandle(new CreateParams
            {
                Caption = title, ClassStyle = 8 /* 두 번 누르기 */, Style = unchecked((int)0x80000000) /* 테두리 없음 */,
                // 항상 위, 작업 표시줄에 없음, 투명도 있음, 선택되지 않음(+ 클릭이 아래 앱으로 지나감)
                ExStyle = 0x08 | 0x80 | 0x80000 | 0x08000000 | (clickThrough ? 0x20 : 0),
            });
        }
        public void Paint(Surface s, Point at)
        {
            Bounds = new Rectangle(at, s.Size);
            Native.POINT pos = new Native.POINT { X = at.X, Y = at.Y }, zero = new Native.POINT();
            var size = new Native.SIZE { W = s.Size.Width, H = s.Size.Height };
            var blend = new Native.BLEND { Alpha = 255, Format = 1 };
            Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref pos, ref size, s.Dc, ref zero, 0, ref blend, 2);
        }
        public void MoveTo(Point at) { Bounds = new Rectangle(at, Bounds.Size); Native.SetWindowPos(Handle, IntPtr.Zero, at.X, at.Y, 0, 0, NoSize | NoActivate | 4); }
        public void Raise() { Native.SetWindowPos(Handle, TopMost, 0, 0, 0, 0, NoSize | NoMove | NoActivate); }
        public void Show() { Visible = true; Native.SetWindowPos(Handle, TopMost, 0, 0, 0, 0, NoSize | NoMove | NoActivate | ShowFlag); }
        public void Hide() { Visible = false; Native.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, NoSize | NoMove | NoActivate | HideFlag | 4); }
    }
}
