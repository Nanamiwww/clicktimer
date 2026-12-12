// 鼠标定时点击器 —— Windows 原生调用
// 说明：本文件只使用 C# 5 语法，Windows 自带的 csc.exe 即可编译。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace ClickTimer
{
    internal static class Native
    {
        // ---------- 鼠标输入 ----------
        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        // INPUT 结构里联合体最大的成员就是 MOUSEINPUT，所以这样声明在 32/64 位下大小都正确
        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public MOUSEINPUT mi;
        }

        private const uint INPUT_MOUSE = 0;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        private const int SM_SWAPBUTTON = 23;
        private static readonly object buttonGate = new object();
        // 只在按下成功后记录物理键。系统左右键设置在按住期间改变，也要抬起原来的键。
        private static int heldKey;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetCursorPos(int x, int y);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int virtualKey);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT lpPoint);

        public static bool MoveCursor(Point p)
        {
            return SetCursorPos(p.X, p.Y);
        }

        /// <summary>读取光标实际位置（用于确认确实移到了目标点）。</summary>
        public static bool GetCursor(out Point p)
        {
            POINT pt;
            bool ok = GetCursorPos(out pt);
            p = new Point(pt.X, pt.Y);
            return ok;
        }

        private static int PrimaryKey()
        {
            return GetSystemMetrics(SM_SWAPBUTTON) != 0 ? 2 : 1;
        }

        public static bool PrimaryIsDown()
        {
            lock (buttonGate)
                return GetAsyncKeyState(heldKey != 0 ? heldKey : PrimaryKey()) < 0;
        }

        /// <summary>输入失败或中途换键时，所有松开重试都对应同一个物理键。</summary>
        public static bool PrimaryButton(bool down)
        {
            lock (buttonGate)
            {
                if (down && heldKey != 0) return false;
                if (!down && heldKey == 0) return true; // 已在其他恢复路径松开
                int key = down ? PrimaryKey() : heldKey;
                if (down && GetAsyncKeyState(key) < 0) return false;
                INPUT[] input = new INPUT[1];
                input[0].type = INPUT_MOUSE;
                input[0].mi.dwFlags = key == 2
                    ? (down ? MOUSEEVENTF_RIGHTDOWN : MOUSEEVENTF_RIGHTUP)
                    : (down ? MOUSEEVENTF_LEFTDOWN : MOUSEEVENTF_LEFTUP);
                if (SendInput(1, input, Marshal.SizeOf(typeof(INPUT))) != 1) return false;
                heldKey = down ? key : 0;
                return true;
            }
        }

        // ---------- DPI：使用物理像素坐标，避免缩放 125%/150% 时点偏 ----------
        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("shcore.dll")]
        private static extern int SetProcessDpiAwareness(int value);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetProcessDPIAware();

        public static void EnableDpiAwareness()
        {
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return; } // Per-Monitor V2（Win10 1703+）
            catch (Exception) { }
            try { if (SetProcessDpiAwareness(2) == 0) return; }                 // Per-Monitor（Win8.1+）
            catch (Exception) { }
            try { SetProcessDPIAware(); }                                        // System（Vista+）
            catch (Exception) { }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(Point point, uint flags);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dx, out uint dy);

        public static float ScaleAt(Point point, float fallback)
        {
            try
            {
                uint dx, dy;
                IntPtr h = MonitorFromPoint(point, 0);
                if (h != IntPtr.Zero && GetDpiForMonitor(h, 0, out dx, out dy) == 0 && dx != 0) return dx / 96f;
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            return fallback;
        }

        // ---------- 计时精度与防睡眠 ----------
        [DllImport("winmm.dll")]
        private static extern uint timeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll")]
        private static extern uint timeEndPeriod(uint uPeriod);

        [DllImport("kernel32.dll")]
        private static extern uint SetThreadExecutionState(uint esFlags);

        private const uint ES_CONTINUOUS = 0x80000000;
        private const uint ES_SYSTEM_REQUIRED = 0x00000001;
        private const uint ES_DISPLAY_REQUIRED = 0x00000002;

        /// <summary>运行期间：系统计时器精度设为 1 毫秒，并阻止电脑睡眠/关屏（关屏后可能锁屏，点击会失效）。</summary>
        public static void BeginRunMode()
        {
            try { timeBeginPeriod(1); } catch (Exception) { }
            try { SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED); } catch (Exception) { }
        }

        public static void EndRunMode()
        {
            try { timeEndPeriod(1); } catch (Exception) { }
            try { SetThreadExecutionState(ES_CONTINUOUS); } catch (Exception) { }
        }

        // ---------- 全局热键与窗口 ----------
        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_NOREPEAT = 0x4000;
        public const uint VK_F6 = 0x75;
        public const uint VK_F7 = 0x76;
        public const uint VK_F8 = 0x77;
        public const uint VK_F9 = 0x78;
        public const int SW_SHOWNOACTIVATE = 4;

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        public static string CheckNotSelf(Point point)
        {
            return TargetWindow.CheckNotSelf(point);
        }
    }

    /// <summary>
    /// 当前会话内绑定的顶层窗口。句柄与标题不写入方案；同一窗口内的按钮、网页内容变化无法由此识别。
    /// </summary>
    internal sealed class TargetWindow
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
            public Rectangle Bounds { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
        }

        private delegate bool WindowVisitor(IntPtr hwnd, IntPtr data);
        [DllImport("user32.dll")] private static extern bool EnumWindows(WindowVisitor visit, IntPtr data);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int size);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder text, int size);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentProcessId();
        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
        private static extern int GetCloaked(IntPtr hwnd, int attribute, out int data, int size);
        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
        private static extern int GetFrame(IntPtr hwnd, int attribute, out RECT data, int size);

        private readonly IntPtr handle;
        private readonly uint pid, tid;
        private readonly Rectangle bounds, frame;
        private readonly string className;
        private readonly bool enabled;
        private const int GwlExStyle = -20, TransparentLayer = 0x80000 | 0x20;
        private const int DwmCloaked = 14, DwmExtendedFrameBounds = 9;
        private const uint Root = 2;

        private TargetWindow(IntPtr hwnd, Rectangle outer, Rectangle visible)
        {
            handle = hwnd;
            bounds = outer;
            frame = visible;
            tid = GetWindowThreadProcessId(hwnd, out pid);
            enabled = IsWindowEnabled(hwnd);
            StringBuilder s = new StringBuilder(256);
            GetClassName(hwnd, s, s.Capacity);
            className = s.ToString();
        }

        // 仅在需要人工确认时读取目标标题。后台时序检查不访问进程名和窗口文本。
        public string Label
        {
            get
            {
                uint current;
                if (GetWindowThreadProcessId(handle, out current) != tid || current != pid) return "窗口已关闭";
                string app = className;
                try { using (Process p = Process.GetProcessById((int)pid)) app = p.ProcessName; }
                catch (Exception) { }
                StringBuilder title = new StringBuilder(120);
                GetWindowText(handle, title, title.Capacity);
                string s = title.ToString().Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
                if (s.Length > 46) s = s.Substring(0, 45) + "…";
                return string.IsNullOrEmpty(s) ? app : app + " · " + s;
            }
        }

        private bool IsUsable
        {
            get { return enabled && pid != 0 && tid != 0 && pid != GetCurrentProcessId() && className.Length != 0; }
        }

        internal bool SameAs(TargetWindow other)
        {
            return other != null && other.IsUsable && IsUsable && handle == other.handle &&
                pid == other.pid && tid == other.tid && className == other.className &&
                bounds == other.bounds && frame == other.frame;
        }

        // 先检查普通矩形，再排除隐藏/最小化、其他虚拟桌面以及明确允许点击穿透的分层窗口。
        // 对禁用窗口保留其遮挡关系，避免 WindowFromPoint 跳过它而选到后面的窗口。
        private static TargetWindow Read(IntPtr hwnd, Point? point)
        {
            RECT r;
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || !GetWindowRect(hwnd, out r)) return null;
            Rectangle b = r.Bounds;
            if (b.Width <= 0 || b.Height <= 0 || (point.HasValue && !b.Contains(point.Value))) return null;
            if ((GetWindowLong(hwnd, GwlExStyle) & TransparentLayer) == TransparentLayer) return null;
            Rectangle visible = b;
            try
            {
                int cloaked;
                if (GetCloaked(hwnd, DwmCloaked, out cloaked, 4) == 0 && cloaked != 0) return null;
                if (GetFrame(hwnd, DwmExtendedFrameBounds, out r, 16) == 0 && r.Right > r.Left && r.Bottom > r.Top)
                    visible = r.Bounds;
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            if (point.HasValue && !visible.Contains(point.Value)) return null;
            return new TargetWindow(hwnd, b, visible);
        }

        internal static List<TargetWindow> Snapshot(HashSet<IntPtr> overlays)
        {
            List<TargetWindow> windows = new List<TargetWindow>();
            bool ok = EnumWindows(delegate(IntPtr h, IntPtr unused)
            {
                if (overlays.Contains(h)) return true;
                TargetWindow w = Read(h, null);
                if (w != null) windows.Add(w);
                return true;
            }, IntPtr.Zero);
            if (!ok) windows.Clear();
            return windows;
        }

        internal static TargetWindow At(List<TargetWindow> windows, Point p)
        {
            if (windows != null)
                foreach (TargetWindow w in windows)
                    if (w.frame.Contains(p)) return w;
            return null;
        }

        private static IntPtr RootAt(Point p)
        {
            IntPtr hit = WindowFromPoint(p);
            return hit == IntPtr.Zero ? IntPtr.Zero : GetAncestor(hit, Root);
        }

        public static TargetWindow Capture(Point p)
        {
            TargetWindow top = null;
            EnumWindows(delegate(IntPtr h, IntPtr unused)
            {
                top = Read(h, p);
                return top == null;
            }, IntPtr.Zero);
            return top != null && top.IsUsable && top.handle == RootAt(p) ? top : null;
        }

        public string Check(Point p)
        {
            TargetWindow now = Capture(p);
            if (now == null) return "位置被遮挡，或目标窗口当前不可用，请重新选点。";
            if (now.handle != handle) return "该位置已被其他窗口覆盖，请重新选点。";
            return SameAs(now) ? null : "目标窗口已变化或移动，请重新选点。";
        }

        // 关闭可选的绑定保护后，仍不能向本程序自身发出点击。
        public static string CheckNotSelf(Point p)
        {
            IntPtr h = RootAt(p);
            uint pid;
            if (h == IntPtr.Zero || GetWindowThreadProcessId(h, out pid) == 0 || pid == 0)
                return "无法确认该位置所属的窗口。";
            return pid == GetCurrentProcessId() ? "点击位置被本程序遮挡。" : null;
        }
    }
}
