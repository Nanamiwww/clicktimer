// Only compile via ui-tests/Run.ps1. No real native input, global hotkeys or user settings.
using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace ClickTimer
{
    internal static class Native
    {
        public const uint MOD_NOREPEAT = 16384;
        public const int SW_SHOWNOACTIVATE = 4, WM_HOTKEY = 0x312;
        public static bool RegisterHotKey(IntPtr w, int i, uint m, uint key)
        {
            throw new Exception("OS input disabled");
        }

        public static void UnregisterHotKey(IntPtr w, int i)
        {
            throw new Exception("OS input disabled");
        }

        public static bool ShowWindow(IntPtr w, int i)
        {
            return false;
        }

        public static bool MoveCursor(Point p)
        {
            throw new Exception("OS input disabled");
        }

        public static bool GetCursor(out Point p)
        {
            throw new Exception("OS input disabled");
        }

        public static bool PrimaryIsDown()
        {
            throw new Exception("OS input disabled");
        }

        public static bool PrimaryButton(bool down)
        {
            throw new Exception("OS input disabled");
        }

        public static void BeginRunMode()
        {
        }

        public static void EndRunMode()
        {
        }

        public static void EnableDpiAwareness()
        {
        }

        public static string CheckNotSelf(Point point)
        {
            throw new Exception("Use fake");
        }
    }

    internal static class MarkerForm
    {
        public static void ClearAll()
        {
        }

        public static void FlashAll(Point? a, Point? b, Point? c, float s)
        {
        }
    }

    internal class TargetWindow
    {
        public string Label
        {
            get
            {
                return "测试";
            }
        }

        public string Check(Point p)
        {
            return null;
        }

        public static TargetWindow Capture(Point p)
        {
            throw new Exception("Use fake");
        }
    }

    internal class PickSession
    {
        public bool IsFinished { get; set; }

        public static PickSession Begin(string s, Color c, Point p, Action<Point?, TargetWindow> done)
        {
            throw new Exception("Disabled");
        }

        public void Arm()
        {
        }

        public void Cancel()
        {
        }
    }

    internal class TestDesk : DesktopActions, IMouse
    {
        internal bool hot = true, yes = true, blocked = false, stick = false;
        internal int open = 0, count = 0, confirms = 0;
        internal Action confirming;
        Point where;
        public bool MoveTo(Point p)
        {
            where = p;
            return true;
        }

        public bool GetPosition(out Point p)
        {
            p = where;
            return true;
        }

        public bool Button(bool down)
        {
            if (down)
                count++;
            return down || !stick;
        }

        public override IMouse Mouse()
        {
            return this;
        }

        public override bool Register(IntPtr w, int id, int f)
        {
            if (hot)
                open++;
            return hot;
        }

        public override void Unregister(IntPtr w, int id)
        {
            open--;
        }

        public override BoundTarget Target(Point p)
        {
            return new BoundTarget("模拟窗口", delegate
            {
                return blocked ? "窗口发生变化" : null;
            });
        }

        public override string SelfCheck(Point p)
        {
            return null;
        }

        public override bool Release()
        {
            return !stick;
        }

        public override bool Confirm(Form owner, string text, string caption)
        {
            confirms++;
            if (confirming != null)
                confirming();
            return yes;
        }
    }

    internal sealed partial class MainForm
    {
        static string root;
        static int assertions;
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        static extern int ReadTestWindowStyle(IntPtr window, int index);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool GetLayeredWindowAttributes(IntPtr window, out uint key, out byte opacity, out uint flags);

        bool HasAlpha(byte expected)
        {
            uint key, flags;
            byte actual;
            return GetLayeredWindowAttributes(Handle, out key, out actual, out flags)
                && (flags & 2) != 0 && actual == expected && alpha == expected;
        }

        void TestWindowMotion()
        {
            IntPtr original = Handle;
            Rectangle saved = Bounds;
            Check(AllowTransparency && HasAlpha(255), "initial frame is fully opaque");
            foreach (var direction in new[] { WindowEffect.Minimize, WindowEffect.Restore, WindowEffect.Close })
            {
                byte previous = 113;
                bool rising = direction == WindowEffect.Restore;
                bool smooth = FrameAlpha(direction, previous, -1) == previous;
                for (int frame = 1; frame <= 100; ++frame)
                {
                    byte current = FrameAlpha(direction, 113, frame / 100.0);
                    smooth &= rising ? current >= previous : current <= previous;
                    previous = current;
                }
                Check(smooth && previous == (rising ? 255 : 0) &&
                    FrameAlpha(direction, 113, 2) == previous, "monotonic window transition " + direction);
            }
            SetAlpha(113);
            Check(HasAlpha(113), "intermediate opacity reaches the HWND");
            StartWindowMotion(WindowEffect.Minimize);
            RequestMinimize();
            Check(effect == WindowEffect.Minimize && fromAlpha == 113, "duplicate minimize preserves progress");
            var restore = Message.Create(Handle, 0x112, (IntPtr)0xF120, IntPtr.Zero);
            FrameMessage(ref restore);
            Check(effect == WindowEffect.Restore && fromAlpha == 113 && repaintBeforeReveal,
                "restore reverses minimize at current opacity");
            CancelWindowMotion();
            Check(!fade.Enabled && HasAlpha(255) && !repaintBeforeReveal, "input preempts window transition");
            SetAlpha(0);
            StartWindowMotion(WindowEffect.Restore);
            WindowMinimized();
            Check(iconic && !fade.Enabled && HasAlpha(0), "second minimize cancels a pending reveal");
            WindowRestored();
            WindowRestored();
            Check(!iconic && !fade.Enabled && HasAlpha(255), "duplicate size messages settle once");
            var cancelled = new FormClosingEventArgs(CloseReason.UserClosing, true);
            FadeAcceptedClose(cancelled);
            var shutdown = new FormClosingEventArgs(CloseReason.WindowsShutDown, false);
            FadeAcceptedClose(shutdown);
            Check(cancelled.Cancel && !shutdown.Cancel && !closeAccepted && !fade.Enabled,
                "cancelled close and shutdown do not schedule a second close");
            Check(Handle == original && Bounds == saved && ClientSize == Size && HasAlpha(255),
                "window effect preserves handle, bounds and full client area");
        }

        // The root is deliberately never shown. Control.Visible includes ancestor visibility,
        // so check the row controls' own WS_VISIBLE flags on their hidden test handles.
        static bool RowIsShown(PositionRow row, bool expected)
        {
            foreach (Control c in new Control[] { row.Caption, row.X, row.Y, row.Pick, row.Preview })
                if (((ReadTestWindowStyle(c.Handle, -16) & 0x10000000) != 0) != expected)
                    return false;
            return true;
        }

        void CheckTimeWidths(string state)
        {
            string delay = times[0].Edit.Text, interval = times[1].Edit.Text;
            times[0].Edit.Text = "86400.000";
            times[1].Edit.Text = "86399.999";
            Relayout();
            foreach (var t in times)
            {
                int w;
                using (var g = t.Edit.CreateGraphics())
                    w = TextRenderer.MeasureText(g, t.Edit.Text, t.Edit.Font, Size.Empty,
                        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
                Console.WriteLine("Time field {0}, content {1}, available {2}", state, w, t.Edit.ClientSize.Width);
                Check(t.Edit.ClientSize.Width >= w && t.Edit.Left >= 0 && t.Edit.Right <= t.ClientSize.Width,
                    state + " full time string fits: " + t.Edit.Text);
            }
            times[0].Edit.Text = delay;
            times[1].Edit.Text = interval;
        }

        static void Check(bool v, string name)
        {
            if (!v)
                throw new Exception("FAIL: " + name);
            assertions++;
            Console.WriteLine("PASS " + name);
        }

        static void CreateTree(Control c)
        {
            IntPtr h = c.Handle;
            foreach (Control child in c.Controls)
                CreateTree(child);
            c.PerformLayout();
        }

        void Shot(string state)
        {
            CreateTree(this);
            Relayout();
            Console.WriteLine("{0} {1} client={2}, viewport={3}; {4} {5}", state, Size, ClientSize, scroll.Size, phaseText, detailText);
            using (var bmp = new Bitmap(Width, Height))
            {
                DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
                // A paint exception in WinForms replaces the broken control with
                // a bright-red rectangle and cross, even if no exception escapes.
                if (!same.Checked)
                    foreach (var field in new[] { rows[1].X, rows[1].Y })
                    {
                        var pt = PointToClient(field.PointToScreen(Point.Empty));
                        int red = 0;
                        for (int x = Math.Max(0, pt.X); x < Math.Min(bmp.Width, pt.X + field.Width); x++)
                            if (pt.Y >= 0 && pt.Y < bmp.Height && bmp.GetPixel(x, pt.Y).ToArgb() == Color.Red.ToArgb())
                                red++;
                        if (red > field.Width / 2)
                            throw new Exception("Paint failed in " + state + " " + field.Prefix);
                    }
                bmp.Save(Path.Combine(root, state + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }
        }

        static void Pump(int ms)
        {
            var w = Stopwatch.StartNew();
            while (w.ElapsedMilliseconds < ms)
            {
                Application.DoEvents();
                Thread.Sleep(2);
            }
        }

        void WaitEnd()
        {
            var w = Stopwatch.StartNew();
            while (engine != null && w.ElapsedMilliseconds < 3000)
                Pump(10);
            Check(engine == null, "worker completed");
        }

        void Hot()
        {
            var msg = Message.Create(Handle, Native.WM_HOTKEY, new IntPtr(HotId), IntPtr.Zero);
            WndProc(ref msg);
        }

        bool FitsWithoutBars()
        {
            return !scroll.AutoScroll && scrollLimit == 0 && vertical.Value == 0 &&
                (ReadTestWindowStyle(vertical.Handle, -16) & 0x10000000) == 0 &&
                (ReadTestWindowStyle(scroll.Handle, -16) & 0x00300000) == 0 &&
                formArea.Location == Point.Empty && formArea.Size == scroll.ClientSize &&
                rows[2].Y.Bottom <= scroll.ClientSize.Height;
        }

        void TestLayoutTransitions()
        {
            Check(!MaximizeBox && (ReadTestWindowStyle(Handle, -16) & 0x10000) == 0,
                "maximize button and native style absent");
            var command = Message.Create(Handle, 0x0112, new IntPtr(0xF030), IntPtr.Zero);
            var dbl = Message.Create(Handle, 0x00A3, new IntPtr(2), IntPtr.Zero);
            Check(FrameMessage(ref command) && FrameMessage(ref dbl) && WindowState == FormWindowState.Normal,
                "caption double click and maximize command ignored");
            Size = new Size(2400, 1300);
            Check(Size == new Size(620, 426) && FitsWithoutBars(), "compact window capped at usable size");
            Size = new Size(486, 378);
            ChangeDpi(120, Point.Empty);
            ToggleHistory();
            ChangeDpi(144, Point.Empty);
            ToggleHistory();
            same.Checked = false;
            Check(FitsWithoutBars() && Height == 630, "log open at 125, close and unfold at 150");
            Check(times[0].TabIndex < times[1].TabIndex && times[1].TabIndex < same.TabIndex &&
                  rows[0].Preview.TabIndex < secondRow.TabIndex && secondRow.TabIndex < rows[2].X.TabIndex,
                  "keyboard order follows time fields then the three points");
            same.Checked = true;
            Shot("fold150");
            Check(FitsWithoutBars() && Height == 567, "150 percent refold clears native bars and offsets");
            for (int i = 0; i < 4; i++)
            {
                same.Checked = false;
                ToggleHistory();
                same.Checked = true;
                ToggleHistory();
            }
            Check(Size == new Size(729, 567) && FitsWithoutBars(), "repeat folds do not accumulate pixel drift");
            ChangeDpi(96, Point.Empty);

            // Sample actual intermediate frames without displaying a window. The hidden
            // form normally jumps directly to the end, retaining its start/end geometry.
            same.Checked = false;
            slide.Start();
            AnimateFrame(.20);
            Check(Height > 378 && Height < 420 && secondRow.Height > 0 && secondRow.Height < Z(34)
                && rows[2].Y.Top >= secondRow.Bottom && FitsWithoutBars(), "clipped row opens before the away point");
            Shot("opening");
            same.Checked = true;
            Check(!slide.Enabled && Height == 378 && rowSpace == 0 && FitsWithoutBars(), "rapid reversal settles one transition");
            ToggleHistory();
            slide.Start();
            AnimateFrame(.35);
            Check(logSpace > 0 && logSpace < Z(130) && logSpace == Height - 378 && FitsWithoutBars(),
                "log reveals below the toolbar without squeezing inputs");
            ChangeDpi(144, Point.Empty);
            Check(!slide.Enabled && Height == 762 && FitsWithoutBars(), "DPI switch commits the pending frame before scaling");
            ToggleHistory();
            ChangeDpi(96, Point.Empty);
            var wa = Screen.FromControl(this).WorkingArea;
            Location = new Point(wa.Left, wa.Bottom - Height);
            same.Checked = false;
            Check(Height == 378 && scrollLimit > 0, "no room at desktop edge enables vertical scrolling");
            same.Checked = true;
            Check(Height == 378 && FitsWithoutBars(), "fold only reclaims height actually added");
            Location = Point.Empty;
        }

        void Test(TestDesk d)
        {
            ChangeDpi(96, Point.Empty);
            Shot("empty");
            TestWindowMotion();
            Check(!run.Enabled, "blank job blocked");
            Check(same.Checked && ClientSize == new Size(486, 378), "initial same-point layout 486x378");
            Check(MinimumSize == new Size(450, 320), "minimum size 450x320");
            var initial = new Rectangle(20, 30, 486, 378);
            Check(ResizeEdge(initial, MinimumSize, 13, 100, 100) == new Rectangle(56, 88, 450, 320), "upper-left drag respects minimum and opposite corner");
            Check(ResizeEdge(initial, MinimumSize, 17, 20, 40) == new Rectangle(20, 30, 506, 418), "lower-right drag grows both axes");
            Check(scroll.Left >= Rim && actionArea.Right <= ClientSize.Width - Rim && bottom.Bottom <= ClientSize.Height - Rim, "resize strips remain free of child windows");
            Check((ReadTestWindowStyle(Handle, -16) & 0x00C40000) == 0, "no native caption or thick frame");
            Check((ReadTestWindowStyle(Handle, -20) & 0x00020301) == 0, "no dialog, static, client or window edges");
            rows[0].Value = new Point(840, 512);
            same.Checked = false;
            rows[1].Value = new Point(1024, 588);
            rows[2].Value = new Point(120, 80);
            Shot("ready");
            Check(ClientSize == new Size(486, 420), "independent points layout 486x420");
            Check(RowIsShown(rows[1], true), "independent second row is available");
            int fullAwayTop = rows[2].X.Top;
            Check(rows[0].X.Edit.AccessibilityObject.Name.Contains("第一次"), "distinct accessible labels");
            Check(rows[1].Value.Value.X == 1024, "independent points");
            same.Checked = true;
            rows[0].Value = new Point(640, 480);
            rows[2].Value = new Point(1280, 720);
            times[0].Edit.Text = "5.000";
            times[1].Edit.Text = "10.000";
            Shot("same");
            Check(rows[0].Caption.Text == "点击位置", "same-point caption");
            Check(RowIsShown(rows[1], false), "all redundant second-row controls hidden");
            Check(ClientSize == new Size(486, 378) && rows[2].X.Top == fullAwayTop - 42, "same-point mode reclaims 42 pixels");
            Check(rows[1].Value == rows[0].Value, "mirrored point");
            TestLayoutTransitions();
            ChangeDpi(120, Point.Empty);
            Shot("same125");
            Check(rows[1].X.Font == fonts.Tiny && rows[1].Y.Edit.Font == fonts.Digits, "folded row gets updated DPI fonts");
            Check(FitsWithoutBars(), "125 percent same-point layout fits");
            CheckTimeWidths("120 DPI");
            ChangeDpi(144, Point.Empty);
            Check(Size == new Size(729, 567) && FitsWithoutBars(),
                "125 to 150 percent retains logical dimensions and has no stray scrollbar");
            ToggleHistory();
            ChangeDpi(120, Point.Empty);
            ToggleHistory();
            Check(Size == new Size(608, 472), "collapsing history after a scale change restores the original size");
            ChangeDpi(96, Point.Empty);
            ToggleHistory();
            ChangeDpi(144, Point.Empty);
            ToggleHistory();
            Check(Size == new Size(729, 567), "history opened at 100 percent closes cleanly at 150 percent");
            ToggleHistory();
            ChangeDpi(96, Point.Empty);
            ToggleHistory();
            Check(Size == new Size(486, 378), "history opened at 150 percent closes cleanly at 100 percent");
            same.Checked = false;
            Relayout();
            Check(rows[1].Value == new Point(1024, 588), "second restored");
            Check(rows[0].Value == new Point(640, 480) && rows[2].Value == new Point(1280, 720), "first and away preserved");
            Check(RowIsShown(rows[1], true) && rows[2].X.Top == fullAwayTop && ClientSize == new Size(486, 420), "second row reopens at original height");
            rows[0].Value = new Point(840, 512);
            rows[2].Value = new Point(120, 80);
            times[1].Edit.Text = "0.099";
            Check(!run.Enabled, "interval below 100 ms");
            times[1].Edit.Text = "0.100";
            times[1].Step(1, Keys.None);
            Check(times[1].Edit.Text == "0.200", "interval normal step");
            times[1].Step(-1, Keys.Control);
            Check(times[1].Edit.Text == "0.199", "fine step");
            times[1].Edit.Text = "0.12345";
            Check(!run.Enabled, "extra decimals rejected");
            times[1].Edit.Text = "10.000";
            times[0].Edit.Text = "";
            Check(!run.Enabled, "blank time blocked");
            times[0].Edit.Text = "5.000";
            Shot("ready2");
            CheckTimeWidths("96 DPI");
            ChangeDpi(144, new Point(0, 0));
            Size = new Size(729, 630);
            Shot("dpi144");
            CheckTimeWidths("144 DPI");
            ChangeDpi(192, new Point(0, 0));
            Size = new Size(972, 840);
            Shot("dpi192");
            CheckTimeWidths("192 DPI");
            Check((CreateParams.Style & 0x00C00000) == 0, "one caption only");
            Check(run.Right <= actionArea.Width && run.Left >= 0, "main action fits at double scale");
            ChangeDpi(96, new Point(0, 0));
            Size = new Size(450, 320);
            Shot("tiny");
            Check(ClientSize == new Size(450, 320), "minimum client size honored");
            Check(scrollLimit > 0 && formArea.Right == vertical.Left && vertical.Right == scroll.Width
                && !scroll.HorizontalScroll.Visible, "narrow settings area is vertical only");
            OnSettingsWheel(scroll, new MouseEventArgs(MouseButtons.None, 0, 0, 0, -1200));
            Check(SystemInformation.MouseWheelScrollLines == 0 || vertical.Value == scrollLimit, "wheel reaches last row");
            RevealField(times[0].Edit, EventArgs.Empty);
            Check(vertical.Value < scrollLimit, "focused time input revealed");
            RevealField(rows[2].Y.Edit, EventArgs.Empty);
            Check(rows[2].Y.Top + rows[2].Y.Edit.Bottom <= scroll.Height + vertical.Value, "last coordinate accessible via keyboard");
            CheckTimeWidths("minimum size");
            Check(actionArea.Bottom <= ClientSize.Height && run.Right < actionArea.Width, "short screen keeps stop in view");
            Size = new Size(486, 420);
            Check(FitsWithoutBars(), "growing the form resets the offset");
            Location = new Point(0, 0);
            var a = new Point(2, 2);
            var b = new Point(18, 19);
            var c = new Point(32, 28);
            rows[0].Value = a;
            rows[1].Value = b;
            rows[2].Value = b;
            Check(!run.Enabled, "same away refused");
            settings.KeepPosition = true;
            Edited();
            Check(run.Enabled, "keep option");
            rows[2].Value = c;
            settings.KeepPosition = false;
            Edited();
            d.hot = false;
            StartRun();
            Shot("busy");
            Check(blocked && engine == null && d.count == 0 && WindowState == FormWindowState.Normal, "no start or minimize without hotkey");
            d.hot = true;
            blocked = false;
            Edited();
            Location = new Point(100, 100);
            d.yes = false;
            StartRun();
            Pump(350);
            Check(engine == null && d.open == 0 && d.count == 0 && d.confirms > 0, "unconfirmed target cancelled");
            d.yes = true;
            StartRun();
            Pump(50);
            Shot("timer");
            Hot();
            WaitEnd();
            Check(d.open == 0 && d.count == 0 && phaseText == "已停止", "stop cancels timer");
            times[0].Edit.Text = "0.150";
            times[1].Edit.Text = "0.250";
            d.blocked = true;
            StartRun();
            Pump(300);
            Check(engine == null && d.count == 0 && d.open == 0, "changed target refused");
            d.blocked = false;
            StartRun();
            d.yes = false;
            d.confirming = delegate
            {
                Pump(500);
            };
            var evt = new FormClosingEventArgs(CloseReason.UserClosing, false);
            OnFormClosing(evt);
            Check(evt.Cancel && engine != null && engine.IsPaused && d.count == 0, "confirmation pauses task symmetrically");
            Check(!closeAccepted && !fade.Enabled && HasAlpha(255), "declined exit stays visible and paused");
            Shot("paused");
            Location = Point.Empty;
            ContinueRun();
            Check(engine.IsPaused, "covered target delays resume");
            var again = new FormClosingEventArgs(CloseReason.UserClosing, false);
            OnFormClosing(again);
            Check(again.Cancel && engine != null && engine.IsPaused && d.count == 0 && run.Enabled, "second confirmation invalidates scheduled resume");
            Location = new Point(100, 100);
            d.confirming = null;
            d.yes = true;
            MainAction();
            WaitEnd();
            Shot("done");
            Check(d.count == 2 && d.open == 0, "resume completes two clicks and removes hotkey");
            d.count = 0;
            StartRun();
            d.blocked = true;
            WaitEnd();
            Check(d.count == 0 && warning, "occlusion after start");
            d.blocked = false;
            d.stick = true;
            StartRun();
            WaitEnd();
            Shot("held");
            Check(FitsWithoutBars(), "held hint fits without scrolling in default layout");
            Check(heldPending && d.open == 1 && d.count == 1 && !rows[0].Pick.Enabled, "held recovery locks starts");
            Hot();
            Check(heldPending, "retry failure stays locked");
            d.stick = false;
            Hot();
            Check(!heldPending && d.open == 0, "registered key recovers");
            ToggleHistory();
            Shot("log");
            ToggleHistory();
            times[0].Edit.Text = "86400.000";
            StartRun();
            Pump(15);
            Shot("day");
            Hot();
            WaitEnd();
            Check(d.open == 0, "clean finish");
            times[0].Edit.Text = "0.800";
            StartRun();
            Pump(20);
            const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var epoch = typeof(ActionButton).GetField("pressEpoch", fields);
            epoch.SetValue(run, generation);
            Hot();
            WaitEnd();
            typeof(ActionButton).GetMethod("OnClick", fields).Invoke(run, new object[] { EventArgs.Empty });
            Check(engine == null && d.open == 0, "late button release cannot start a new run");
            epoch.SetValue(run, null);
            StartRun();
            Interrupt("模拟会话锁定");
            WaitEnd();
            Check(detailText.Contains("模拟会话锁定"), "session lock reason retained");
            times[0].Edit.Text = "0.000";
            times[1].Edit.Text = "0.100";
            settings.KeepPosition = true;
            Edited();
            d.count = 0;
            StartRun();
            WaitEnd();
            Check(d.count == 2 && detailText.Contains("未执行额外移动"), "zero delay, 100 ms interval, stay option");
            var repeat = Message.Create(run.Handle, 0x0100, (IntPtr)Keys.Enter, new IntPtr(0x401C0001));
            Check(ProcessCmdKey(ref repeat, Keys.Enter) && engine == null && d.open == 0 && d.count == 2,
                "repeated Enter after completion is consumed before dispatch");
        }

        [STAThread]
        public static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            root = args[0];
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            TestDesk d = new TestDesk();
            using (var f = new MainForm(AppSettings.LoadFrom(root), d))
                f.Test(d);
            Console.WriteLine("Completed {0} assertions (no real inputs).", assertions);
            return 0;
        }
    }
}
