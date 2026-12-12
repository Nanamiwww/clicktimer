using System;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace ClickTimer
{
    internal class PositionRow
    {
        public string Name;
        public Label Caption;
        public Field X, Y;
        public ActionButton Pick, Preview;
        public Point? Value
        {
            get
            {
                int x, y;
                if (int.TryParse(X.Edit.Text, out x) && int.TryParse(Y.Edit.Text, out y))
                    return new Point(x, y);
                return null;
            }

            set
            {
                X.Edit.Text = value.HasValue ? value.Value.X.ToString() : "";
                Y.Edit.Text = value.HasValue ? value.Value.Y.ToString() : "";
            }
        }

        public void Lock(bool value)
        {
            X.Enabled = Y.Enabled = Pick.Enabled = !value;
            Caption.ForeColor = value ? Theme.Sub : Theme.Ink;
        }
    }

    internal sealed partial class MainForm : Form
    {
        readonly PositionRow[] rows = new PositionRow[3];
        readonly Field[] times = new Field[2];
        readonly Label[] timeLabels = new Label[2];
        readonly ToolTip tips = new ToolTip();
        readonly Surface scroll = new Surface(), formArea = new Surface(), actionArea = new Surface(), bottom = new Surface();
        readonly Surface secondRow = new Surface();
        readonly VScrollBar vertical = new VScrollBar { Visible = false, TabStop = false };
        readonly Timer slide = new Timer { Interval = 15 };
        readonly System.Diagnostics.Stopwatch animationClock = new System.Diagnostics.Stopwatch();
        int rowSpace, logSpace, rowAdded, logAdded, scrollLimit, wheelCarry;
        int startHeight, endHeight, startRow, endRow, startLog, endLog;
        bool inFrame;
        const int SlideMs = 170;
        readonly TextBox txtLog = new TextBox();
        readonly TickBox same = new TickBox();
        FontSet fonts = new FontSet(96);
        ActionButton pin, more, minimize, closeBtn, all, run, history, manage, hotkey;
        bool compact;
        string phaseText = "", detailText = "", clockText = "";
        bool warning, showHistory, building, reflowing;
        int dpi = 96;
        // Use physical pixel fonts, recomputed on a monitor change. All geometric values are 96-DPI units.
        sealed class FontSet : IDisposable
        {
            public readonly int Dpi;
            public Font Caption, Normal, Heading, Tiny, Digits, Time, SmallTime, MiniTime, Clock, Button;
            public FontSet(int dpi)
            {
                Dpi = dpi;
                float k = dpi / 96f;
                Caption = new Font(Theme.FontName, 13 * k, FontStyle.Regular, GraphicsUnit.Pixel);
                Normal = new Font(Theme.FontName, 14 * k, FontStyle.Regular, GraphicsUnit.Pixel);
                Heading = new Font(Theme.FontName, 16 * k, FontStyle.Bold, GraphicsUnit.Pixel);
                Tiny = new Font(Theme.FontName, 12 * k, FontStyle.Regular, GraphicsUnit.Pixel);
                Digits = new Font("Segoe UI Semibold", 16 * k, FontStyle.Regular, GraphicsUnit.Pixel);
                Time = new Font("Segoe UI Semibold", 32 * k, FontStyle.Regular, GraphicsUnit.Pixel);
                SmallTime = new Font("Segoe UI Semibold", 23 * k, FontStyle.Regular, GraphicsUnit.Pixel);
                MiniTime = new Font("Segoe UI Semibold", 18 * k, FontStyle.Regular, GraphicsUnit.Pixel);
                Clock = new Font("Segoe UI Semibold", 28 * k, FontStyle.Regular, GraphicsUnit.Pixel);
                Button = new Font(Theme.FontName, 14 * k, FontStyle.Regular, GraphicsUnit.Pixel);
            }

            public void Dispose()
            {
                foreach (var f in new[]
                {
                    Caption,
                    Normal,
                    Heading,
                    Tiny,
                    Digits,
                    Time,
                    SmallTime,
                    MiniTime,
                    Clock,
                    Button
                }

                )
                    if (f != null)
                        f.Dispose();
            }
        }

        int Z(int value)
        {
            return (int)Math.Round(value * dpi / 96.0);
        }

        float ScaleFactor
        {
            get
            {
                return dpi / 96f;
            }
        }

        [DllImport("user32.dll")]
        static extern uint GetDpiForWindow(IntPtr handle);
        void BuildUi()
        {
            building = true;
            SuspendLayout();
            AutoScaleMode = AutoScaleMode.None;
            AutoScroll = false;
            StartPosition = FormStartPosition.CenterScreen;
            Text = BaseTitle;
            BackColor = Color.White;
            ForeColor = Theme.Ink;
            DoubleBuffered = true;
            ResizeRedraw = true;
            KeyPreview = true;
            FormBorderStyle = FormBorderStyle.None;
            MaximizeBox = false;
            InitWindowMotion();
            slide.Tick += delegate
            {
                AnimateFrame(animationClock.Elapsed.TotalMilliseconds / SlideMs);
            };
            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch (Exception)
            {
            }

            try
            {
                using (var g = Graphics.FromHwnd(IntPtr.Zero))
                    dpi = (int)g.DpiX;
            }
            catch (Exception)
            {
            }

            pin = Make(this, "", "pin", "plain", "窗口置顶", TogglePin);
            more = Make(this, "", "more", "plain", "更多设置 (Alt+M)", OpenMenu);
            minimize = Make(this, "", "min", "plain", "最小化", RequestMinimize);
            closeBtn = Make(this, "", "close", "plain", "关闭", Close);
            Controls.Add(scroll);
            // Never let ScrollableControl create an implicit horizontal scrollbar.
            scroll.AutoScroll = false;
            scroll.Controls.Add(formArea);
            scroll.Controls.Add(vertical);
            vertical.ValueChanged += delegate { formArea.Top = -vertical.Value; };
            scroll.MouseWheel += OnSettingsWheel;
            secondRow.TabIndex = 8;
            formArea.Controls.Add(secondRow);
            same.TabIndex = 2;
            same.Text = "两次点击同一位置";
            same.BackColor = Color.White;
            same.ForeColor = Theme.Ink;
            same.AutoSize = false;
            same.CheckedChanged += delegate
            {
                OnSameChanged();
            };
            formArea.Controls.Add(same);
            all = Make(formArea, "全部预览", "all", "link", "同时预览全部位置", PreviewAll);
            all.TabIndex = 3;
            string[] names =
            {
                "第一次点击",
                "第二次点击",
                "移开位置"
            };
            for (int i = 0; i < 3; i++)
            {
                int k = i;
                var r = new PositionRow();
                rows[i] = r;
                r.Name = names[i];
                Control parent = i == 1 ? secondRow : formArea;
                r.Caption = LabelOn(parent, r.Name);
                r.X = new Field("X", r.Name + " X 坐标", false, 0);
                r.Y = new Field("Y", r.Name + " Y 坐标", false, 0);
                parent.Controls.Add(r.X);
                parent.Controls.Add(r.Y);
                r.X.Edit.TextChanged += delegate
                {
                    CoordinateChanged(k);
                };
                r.Y.Edit.TextChanged += delegate
                {
                    CoordinateChanged(k);
                };
                r.Pick = Make(parent, "拾取", "pick", "plain", "拾取" + r.Name, delegate
                {
                    BeginPick(k);
                });
                r.Preview = Make(parent, "", "eye", "plain", "预览" + r.Name, delegate
                {
                    PreviewPoint(k);
                });
                r.X.TabIndex = 4 + 4 * i;
                r.Y.TabIndex = r.X.TabIndex + 1;
                r.Pick.TabIndex = r.X.TabIndex + 2;
                r.Preview.TabIndex = r.X.TabIndex + 3;
            }

            for (int i = 0; i < 2; i++)
            {
                string name = i == 0 ? "首次延迟" : "两次点击间隔";
                timeLabels[i] = LabelOn(formArea, name);
                Field t = times[i] = new Field("秒", name + "（秒）", true, i == 0 ? 0 : 100);
                t.TabIndex = i;
                formArea.Controls.Add(t);
                t.Edit.TextChanged += delegate
                {
                    Edited();
                };
                foreach (Control c in t.Controls)
                    tips.SetToolTip(c, "每步 0.1 秒，Shift 为 1 秒，Ctrl 为 0.001 秒。" + (i == 1 ? "间隔最短 0.1 秒。" : ""));
            }

            WatchFocus(formArea);
            formArea.Paint += delegate (object o, PaintEventArgs e)
            {
                int middle = formArea.Width / 2;
                Line(e.Graphics, Z(22) - Rim, Z(94), formArea.Width - Z(22) + Rim);
                using (var p = new Pen(Theme.Line))
                    e.Graphics.DrawLine(p, middle, Z(15), middle, Z(72));
            };
            Controls.Add(actionArea);
            actionArea.Paint += PaintStatus;
            actionArea.AccessibleRole = AccessibleRole.StatusBar;
            run = Make(actionArea, "开始执行", "play", "main", "", MainAction);
            run.ActionEpoch = delegate
            {
                return generation;
            };
            Controls.Add(bottom);
            bottom.Paint += delegate (object o, PaintEventArgs e)
            {
                Line(e.Graphics, 0, 0, bottom.Width);
            };
            history = Make(bottom, "运行记录", "next", "plain", "展开运行记录", ToggleHistory);
            manage = Make(bottom, "方案管理", "folder", "plain", "保存或加载常用方案", ManageProfiles);
            hotkey = Make(bottom, "停止快捷键  F9", "", "plain", "更换停止快捷键", OpenKeys);
            txtLog.BackColor = Theme.Light;
            txtLog.ForeColor = Theme.Sub;
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.BorderStyle = BorderStyle.None;
            txtLog.Visible = false;
            txtLog.AccessibleName = "运行记录";
            Controls.Add(txtLog);
            SetDpi(dpi);
            rowAdded = rowSpace = RowHeight;
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Size = new Size(Math.Min(Z(486), area.Width), Math.Min(Z(420), area.Height));
            building = false;
            ResumeLayout(false);
            Relayout();
        }

        ActionButton Make(Control parent, string text, string icon, string kind, string hint, Action handler)
        {
            var b = new ActionButton(text, icon, kind);
            if (hint.Length > 0)
            {
                tips.SetToolTip(b, hint);
                b.AccessibleName = hint;
            }

            b.Click += delegate
            {
                handler();
            };
            parent.Controls.Add(b);
            return b;
        }

        Label LabelOn(Control parent, string text)
        {
            var l = new SoftLabel
            {
                AutoSize = false,
                Text = text,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
            parent.Controls.Add(l);
            return l;
        }

        void SetDpi(int value)
        {
            dpi = Math.Max(72, Math.Min(768, value));
            var previous = fonts;
            if (previous.Dpi != dpi)
                fonts = new FontSet(dpi);
            Font = fonts.Caption;
            if (popup != null && !popup.IsDisposed)
                popup.Font = fonts.Caption;
            same.Factor = ScaleFactor;
            same.Font = fonts.Caption;
            txtLog.Font = fonts.Tiny;
            foreach (var b in new[]
            {
                pin,
                more,
                minimize,
                closeBtn,
                all,
                run,
                history,
                manage,
                hotkey
            }

            )
            {
                b.Factor = ScaleFactor;
                b.Font = fonts.Caption;
            }

            history.Font = manage.Font = hotkey.Font = fonts.Tiny;
            run.Font = fonts.Button;
            for (int i = 0; i < 2; i++)
            {
                timeLabels[i].Font = fonts.Caption;
                timeLabels[i].ForeColor = Theme.Sub;
                times[i].Fit(ScaleFactor, fonts.Time, fonts.Caption, fonts.SmallTime, fonts.MiniTime);
            }
            foreach (PositionRow r in rows)
            {
                r.Caption.Font = fonts.Normal;
                r.Pick.Font = fonts.Caption;
                r.Pick.Factor = r.Preview.Factor = ScaleFactor;
                // A folded row skips Relayout but must stop holding old DPI fonts.
                r.X.Fit(ScaleFactor, fonts.Digits, fonts.Tiny);
                r.Y.Fit(ScaleFactor, fonts.Digits, fonts.Tiny);
            }

            MaximumSize = Size.Empty;
            MinimumSize = new Size(Z(450), Z(320));
            SetLimits(false);
            if (previous != fonts)
                previous.Dispose();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Subscribe();
            try
            {
                int d = (int)GetDpiForWindow(Handle);
                if (d > 0 && d != dpi)
                    ChangeDpi(d, Location);
            }
            catch (EntryPointNotFoundException)
            {
            }

            ActiveControl = pin;
        }

        void ChangeDpi(int d, Point location)
        {
            if (d <= 0 || building || dpi == d || run == null)
                return;
            FinishSlide();
            building = true;
            try
            {
                var wa = Screen.FromPoint(location).WorkingArea;
                // Rescale the logical defaults directly. Rounding 378 at 125%, then
                // scaling that rounded height to 150%, otherwise costs a pixel.
                int baseHeight = compact ? 378 : 420;
                bool defaultWidth = Width == Z(486);
                bool defaultHeight = Height - logAdded == Z(baseHeight);
                int w = (int)Math.Round(Width * (double)d / dpi);
                int h = (int)Math.Round(Height * (double)d / dpi);
                int logHeight = logAdded == Z(130) ? (int)Math.Round(130 * d / 96.0)
                    : (int)Math.Round(logAdded * (double)d / dpi);
                int rowGrowth = rowAdded == RowHeight ? -1 : (int)Math.Round(rowAdded * (double)d / dpi);
                SetDpi(d);
                rowSpace = compact ? 0 : RowHeight;
                rowAdded = rowGrowth < 0 ? RowHeight : Math.Min(RowHeight, rowGrowth);
                logAdded = logHeight;
                if (WindowState == FormWindowState.Normal)
                {
                    w = Math.Min(wa.Width, defaultWidth ? Z(486) : w);
                    h = Math.Min(wa.Height, defaultHeight ? Z(baseHeight) + logAdded : h);
                    if (showHistory)
                        logAdded = Math.Max(0, Math.Min(logAdded, h - MinimumSize.Height));
                    if (!picking)
                        location = new Point(Math.Max(wa.Left, Math.Min(wa.Right - w, location.X)), Math.Max(wa.Top, Math.Min(wa.Bottom - h, location.Y)));
                    SetBounds(location.X, location.Y, w, h);
                    if (!compact)
                        rowAdded = Math.Max(0, Math.Min(rowAdded, Height - logAdded - MinimumSize.Height));
                }
            }
            finally
            {
                building = false;
                Relayout();
                Invalidate(true);
            }
        }

        void Line(Graphics g, int x, int y, int end)
        {
            using (Pen p = new Pen(Theme.Line))
                g.DrawLine(p, x, y, end, y);
        }

        int RowHeight { get { return Z(420) - Z(378); } }

        void SetLimits(bool transitioning)
        {
            // Keep controls grouped even on a large desktop. During a fold the
            // old height remains valid until the final frame.
            int limit = Z(compact ? 426 : 468) + (showHistory ? Z(130) : 0);
            MaximumSize = new Size(Z(620), transitioning ? Math.Max(Height, limit) : limit);
        }

        int AvailableGrowth(int requested)
        {
            int lowerEdge = Screen.FromControl(this).WorkingArea.Bottom;
            return Math.Max(0, Math.Min(requested, lowerEdge - Bottom));
        }

        void SyncPointRows()
        {
            if (compact == same.Checked)
                return;
            FinishSlide();
            compact = same.Checked;
            rows[0].Caption.Text = compact ? "点击位置" : rows[0].Name;
            secondRow.Enabled = !compact;
            int delta = compact ? -rowAdded : AvailableGrowth(RowHeight);
            rowAdded = compact ? 0 : delta;
            SlideTo(Height + delta);
        }

        void ToggleHistory()
        {
            FinishSlide();
            showHistory = !showHistory;
            history.Change("运行记录", showHistory ? "down" : "next", "plain");
            history.AccessibleName = showHistory ? "收起运行记录" : "展开运行记录";
            tips.SetToolTip(history, history.AccessibleName);
            int delta = showHistory ? AvailableGrowth(Z(130)) : -logAdded;
            logAdded = showHistory ? delta : 0;
            SlideTo(Height + delta);
        }

        int LogHeight(int h)
        {
            return showHistory ? Math.Min(Z(130), Math.Max(Z(65), h - Z(compact ? 378 : 420))) : 0;
        }

        void SlideTo(int height)
        {
            startHeight = Height;
            startRow = rowSpace;
            startLog = logSpace;
            endRow = compact ? 0 : RowHeight;
            endHeight = Math.Max(MinimumSize.Height, height);
            endLog = LogHeight(endHeight);
            SetLimits(true);
            if (Visible && !Busy && WindowState == FormWindowState.Normal && Theme.MotionEnabled)
            {
                animationClock.Restart();
                slide.Start();
                AnimateFrame(0);
            }
            else
                AnimateFrame(1);
        }

        static int Blend(int from, int to, double progress)
        {
            return from + (int)Math.Round((to - from) * progress);
        }

        void AnimateFrame(double time)
        {
            bool done = time >= 1;
            if (done)
            {
                slide.Stop();
                animationClock.Reset();
            }
            double t = done ? 1 : 1 - Math.Pow(1 - time, 3);
            inFrame = true;
            try
            {
                rowSpace = Blend(startRow, endRow, t);
                logSpace = Blend(startLog, endLog, t);
                bool showRow = !compact || rowSpace > 0;
                var r = rows[1];
                r.Caption.Visible = r.X.Visible = r.Y.Visible = r.Pick.Visible = r.Preview.Visible = showRow;
                secondRow.Visible = showRow;
                txtLog.Visible = logSpace > Z(10);
                if (WindowState == FormWindowState.Normal)
                    Height = Blend(startHeight, endHeight, t);
                if (done)
                    SetLimits(false);
            }
            finally { inFrame = false; }
            Relayout();
        }

        void FinishSlide()
        {
            if (slide.Enabled)
                AnimateFrame(1);
        }

        // Scroll only the settings. The status line and Stop button never move offscreen.
        void OnSettingsWheel(object sender, MouseEventArgs e)
        {
            if (scrollLimit == 0)
                return;
            wheelCarry += e.Delta;
            int notches = wheelCarry / 120;
            wheelCarry %= 120;
            int lines = SystemInformation.MouseWheelScrollLines;
            int step = lines < 0 ? scroll.Height : Math.Min(scroll.Height, Z(16) * lines);
            vertical.Value = Math.Min(scrollLimit, Math.Max(0, vertical.Value - notches * step));
            var handled = e as HandledMouseEventArgs;
            if (handled != null)
                handled.Handled = true;
        }

        void WatchFocus(Control parent)
        {
            foreach (Control child in parent.Controls)
            {
                child.Enter += RevealField;
                WatchFocus(child);
            }
        }

        void RevealField(object sender, EventArgs args)
        {
            if (scrollLimit == 0)
                return;
            var c = (Control)sender;
            if (c == secondRow)
                return;
            int y = c.Top;
            for (var p = c.Parent; p != null && p != formArea; p = p.Parent)
                y += p.Top;
            if (y < vertical.Value)
                vertical.Value = Math.Max(0, y - Z(4));
            else if (y + c.Height > vertical.Value + scroll.Height)
                vertical.Value = Math.Min(scrollLimit, y + c.Height - scroll.Height + Z(4));
        }

        int FitSettings(int width, int inside)
        {
            int content = Z(180) + rowSpace + Z(34) + Z(6);
            scrollLimit = Math.Max(0, content - inside);
            int barWidth = scrollLimit > 0 ? Z(17) : 0;
            if (scrollLimit == 0)
                wheelCarry = 0;
            vertical.Value = Math.Min(vertical.Value, scrollLimit);
            vertical.Maximum = Math.Max(content, inside) - 1;
            vertical.LargeChange = inside;
            vertical.SmallChange = Z(16);
            vertical.SetBounds(width - barWidth, 0, barWidth, inside);
            vertical.Visible = scrollLimit > 0;
            int available = width - barWidth;
            formArea.SetBounds(0, -vertical.Value, available, Math.Max(inside, content));
            return available;
        }

        // Keep a narrow client strip free of child HWNDs for edge dragging.
        int Rim { get { return WindowState == FormWindowState.Normal ? Z(4) : 0; } }

        void Relayout()
        {
            if (building || inFrame || run == null || reflowing || WindowState == FormWindowState.Minimized || IsDisposed)
                return;
            reflowing = true;
            try
            {
                int w = ClientSize.Width, h = ClientSize.Height;
                int bar = Z(36), foot = Z(38), target = Z(80);
                if (!slide.Enabled)
                    logSpace = LogHeight(h);
                int extra = logSpace;
                if (w < 1 || h < 1)
                    return;
                int textWidth = Math.Max(80, w - Z(heldPending ? 44 : 176));
                int detailHeight = TextRenderer.MeasureText(detailText, fonts.Caption, new Size(textWidth, 9999), TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height;
                target = Math.Max(target, detailHeight + Z(39));
                int inside = Math.Max(10, h - bar - target - foot - extra);
                int rim = Rim;
                closeBtn.SetBounds(w - Z(40) - rim, rim, Z(40), bar - rim * 2);
                minimize.SetBounds(w - Z(80) - rim, rim, Z(40), bar - rim * 2);
                more.SetBounds(w - Z(118) - rim, rim, Z(33), bar - rim * 2);
                pin.SetBounds(w - Z(152) - rim, rim, Z(33), bar - rim * 2);
                int width = w - 2 * rim;
                scroll.SetBounds(rim, bar, width, inside);
                int cw = FitSettings(width, inside);
                int reveal = Math.Max(0, rowSpace - (RowHeight - Z(34)));
                secondRow.SetBounds(0, Z(180), cw, reveal);
                int pad = Z(22) - rim;
                int tw = (cw - pad * 2 - Z(40)) / 2;
                for (int i = 0; i < 2; i++)
                {
                    int x = pad + (tw + Z(40)) * i;
                    timeLabels[i].SetBounds(x, Z(11), tw, Z(21));
                    times[i].SetBounds(x, Z(32), tw, Z(46));
                    times[i].Fit(ScaleFactor, fonts.Time, fonts.Caption, fonts.SmallTime, fonts.MiniTime);
                }

                same.SetBounds(pad, Z(102), Z(160), Z(30));
                all.SetBounds(cw - pad - Z(83), Z(102), Z(88), Z(30));
                int left = Z(108) - rim, pw = Z(74), vw = Z(32);
                int fw = (cw - pad - left - Z(12) - pw - vw) / 2;
                for (int i = 0; i < 3; i++)
                {
                    var r = rows[i];
                    if (i == 1 && compact)
                        continue;
                    int y = i == 0 ? Z(138) : i == 1 ? 0 : Z(180) + rowSpace;
                    r.Caption.SetBounds(pad, y, left - pad, Z(34));
                    r.X.SetBounds(left, y, fw, Z(34));
                    r.Y.SetBounds(left + fw, y, fw, Z(34));
                    r.X.Fit(ScaleFactor, fonts.Digits, fonts.Tiny);
                    r.Y.Fit(ScaleFactor, fonts.Digits, fonts.Tiny);
                    r.Pick.SetBounds(cw - pad - vw - pw, y, pw, Z(34));
                    r.Preview.SetBounds(cw - pad - vw + Z(5), y, vw, Z(34));
                }

                actionArea.SetBounds(rim, bar + inside, width, target);
                run.SetBounds(width - pad - Z(112), (target - Z(40)) / 2, Z(112), Z(40));
                bottom.SetBounds(rim, actionArea.Bottom, width, foot - rim);
                history.SetBounds(Z(12) - rim, Z(4), Z(88), Z(30));
                manage.SetBounds(Z(102) - rim, Z(4), Z(90), Z(30));
                hotkey.SetBounds(width - Z(119) + rim, Z(4), Z(111), Z(30));
                txtLog.SetBounds(Z(22), actionArea.Bottom + foot + Z(4), w - Z(44), Math.Max(1, extra - Z(10)));
                actionArea.Invalidate();
                Invalidate();
            }
            finally
            {
                reflowing = false;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!building && !inFrame && !slide.Enabled && WindowState == FormWindowState.Normal)
            {
                // Only take back the space that actually exists when folding a row
                // or the history after the window has been resized manually.
                int room = Math.Max(0, Height - MinimumSize.Height);
                logAdded = Math.Min(logAdded, room);
                rowAdded = Math.Min(rowAdded, room - logAdded);
            }
            Relayout();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (run == null || fonts.Caption == null)
                return;
            var g = e.Graphics;
            if (Rim > 0)
                using (var pen = new Pen(Theme.Edge))
                    g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            if (Icon != null)
                g.DrawIcon(Icon, new Rectangle(Z(16), Z(10), Z(16), Z(16)));
            Theme.Write(g, BaseTitle, fonts.Caption, new Rectangle(Z(40), 0, Math.Max(1, ClientSize.Width - Z(202)), Z(36)), Theme.Ink);
        }

        void Status(string title, string detail, bool problem, string cd)
        {
            string cc = cd ?? "";
            if (phaseText == title && detailText == detail && warning == problem && clockText == cc)
                return;
            bool sizeChange = detailText != detail;
            phaseText = title;
            detailText = detail;
            warning = problem;
            clockText = cc;
            actionArea.AccessibleName = (cc + " " + title + " " + detail).Trim();
            if (sizeChange)
                Relayout();
            actionArea.Invalidate();
        }

        void PaintStatus(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            int x = Z(22) - Rim, w = ClientSize.Width - Z(heldPending ? 44 : 176);
            Line(g, x, 0, actionArea.Width - x);
            var area = new Rectangle(x, 0, Math.Max(35, w), actionArea.Height);
            var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            int dh = TextRenderer.MeasureText(g, detailText, fonts.Caption, new Size(area.Width, 9999), flags).Height;
            int th = clockText == "" ? Z(23) : Z(34), y = Math.Max(Z(3), (area.Height - th - dh - Z(3)) / 2);
            if (warning)
            {
                Theme.Glyph(g, "warning", x + Z(9), y + th / 2, ScaleFactor, Theme.Red);
                x += Z(26);
            }

            if (clockText != "")
            {
                int cw = (int)Math.Ceiling(Theme.Measure(g, clockText, fonts.Clock));
                Theme.Write(g, clockText, fonts.Clock, new Rectangle(x, y, cw + 3, th), Theme.Ink);
                x += cw + Z(12);
            }
            Theme.Write(g, phaseText, clockText == "" ? fonts.Heading : fonts.Normal,
                new Rectangle(x, y, Math.Max(20, area.Right - x), th), warning ? Theme.Red : Theme.Ink);
            int top = y + th + Z(3);
            Theme.Write(g, detailText, fonts.Caption, new Rectangle(area.Left, top, area.Width,
                Math.Max(dh + Z(3), area.Bottom - top - y + Z(2))), Theme.Sub, false, true);
        }

        // A borderless client owns the caption and the edge hit tests. Do not let
        // Windows draw a second non-client rim when the active window changes.
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style = (cp.Style & ~0x00C50000) | 0x000A0000;
                cp.ExStyle &= ~0x00020301;
                return cp;
            }
        }

        int dragEdge;
        Rectangle dragBounds;
        Point dragOrigin;

        static Point ScreenPoint(IntPtr position)
        {
            long lp = position.ToInt64();
            return new Point(unchecked((short)lp), unchecked((short)(lp >> 16)));
        }

        static Rectangle ResizeEdge(Rectangle original, Size min, int edge, int dx, int dy)
        {
            int left = original.Left, top = original.Top, right = original.Right, bottom = original.Bottom;
            if (edge == 10 || edge == 13 || edge == 16)
                left = Math.Min(right - min.Width, left + dx);
            if (edge == 11 || edge == 14 || edge == 17)
                right = Math.Max(left + min.Width, right + dx);
            if (edge >= 12 && edge <= 14)
                top = Math.Min(bottom - min.Height, top + dy);
            if (edge >= 15 && edge <= 17)
                bottom = Math.Max(top + min.Height, bottom + dy);
            return Rectangle.FromLTRB(left, top, right, bottom);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragEdge == 0 || !Capture)
                return;
            if ((e.Button & MouseButtons.Left) == 0)
            {
                Capture = false;
                return;
            }
            Point current = PointToScreen(e.Location);
            var next = ResizeEdge(dragBounds, MinimumSize, dragEdge,
                current.X - dragOrigin.X, current.Y - dragOrigin.Y);
            if (next.Width > MaximumSize.Width)
            {
                if (next.Left != dragBounds.Left)
                    next.X = dragBounds.Right - MaximumSize.Width;
                next.Width = MaximumSize.Width;
            }
            if (next.Height > MaximumSize.Height)
            {
                if (next.Top != dragBounds.Top)
                    next.Y = dragBounds.Bottom - MaximumSize.Height;
                next.Height = MaximumSize.Height;
            }
            Bounds = next;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragEdge != 0 && e.Button == MouseButtons.Left)
                Capture = false;
            base.OnMouseUp(e);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture)
                dragEdge = 0;
            base.OnMouseCaptureChanged(e);
        }

        bool FrameMessage(ref Message m)
        {
            switch (m.Msg)
            {
                case 0x0085: // WM_NCPAINT
                    m.Result = IntPtr.Zero;
                    return true;
                case 0x0086: // WM_NCACTIVATE
                    m.Result = new IntPtr(1);
                    return true;
                case 0x00A3: // WM_NCLBUTTONDBLCLK
                    if (m.WParam.ToInt32() != 2)
                        break;
                    m.Result = IntPtr.Zero;
                    return true;
                case 0x0112: // WM_SYSCOMMAND
                    int command = m.WParam.ToInt32() & 0xFFF0;
                    if (command == 0xF020) // SC_MINIMIZE, including the taskbar
                    {
                        RequestMinimize();
                        m.Result = IntPtr.Zero;
                        return true;
                    }
                    if (command == 0xF120 && effect == WindowEffect.Minimize)
                        StartWindowMotion(WindowEffect.Restore);
                    if (command != 0xF030) // SC_MAXIMIZE
                        break;
                    m.Result = IntPtr.Zero;
                    return true;
                case 0x00A1: // WS_THICKFRAME is absent, so handle edge dragging directly.
                    int side = m.WParam.ToInt32();
                    if (side < 10 || side > 17 || WindowState != FormWindowState.Normal)
                        break;
                    FinishSlide();
                    dragOrigin = ScreenPoint(m.LParam);
                    dragBounds = Bounds;
                    Capture = true;
                    dragEdge = Capture ? side : 0;
                    m.Result = IntPtr.Zero;
                    return true;
                case 0x0083: // WM_NCCALCSIZE
                    m.Result = IntPtr.Zero;
                    return true;
                case 0x0084: // WM_NCHITTEST
                    Point p = PointToClient(ScreenPoint(m.LParam));
                    int edge = Z(4), x = p.X, y = p.Y;
                    bool l = x < edge, r = x >= ClientSize.Width - edge, t = y < edge, b = y >= ClientSize.Height - edge;
                    int hit = 1;
                    if (WindowState == FormWindowState.Normal && (l || r || t || b))
                        hit = t ? (l ? 13 : r ? 14 : 12) : b ? (l ? 16 : r ? 17 : 15) : l ? 10 : 11;
                    else if (y < Z(36) && x < ClientSize.Width - Z(152) - Rim)
                        hit = x < Z(36) ? 3 : 2;
                    m.Result = new IntPtr(hit);
                    return true;
                case 0x02E0: // WM_DPICHANGED
                    if (m.LParam != IntPtr.Zero)
                        ChangeDpi((int)(m.WParam.ToInt64() & 65535), new Point(Marshal.ReadInt32(m.LParam), Marshal.ReadInt32(m.LParam, 4)));
                    m.Result = IntPtr.Zero;
                    return true;
            }

            return false;
        }
    }
}
