// 鼠标定时点击器 —— 定格拾取坐标（带放大镜）与位置标记
//
// 拾取流程：
//   1. 一点「拾取」就立刻在每块屏幕铺一层全屏遮罩。此时遮罩几乎全透明（肉眼看不见），但能接住所有鼠标点击，
//      这期间的点击一律吞掉，不会落到后面的真实程序上。
//   2. 主窗口再移到屏幕外，稍等后截图，把截图放进遮罩，遮罩变为不透明的"定格画面"，这时才接受选点。
//   3. 双击「拾取」的第二下（系统双击时间内、落在同一位置）会被忽略。
//   4. 任何方式结束（选中、右键、Esc、Alt+F4、窗口被关闭）都只回调一次，所有遮罩一起关闭。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace ClickTimer
{
    internal sealed class PickSession
    {
        private readonly List<PickOverlay> overlays = new List<PickOverlay>();
        private readonly Action<Point?, TargetWindow> done;
        private List<TargetWindow> beforeShot, afterShot;
        private readonly int ignoreUntil;     // 双击过滤截止时刻（Environment.TickCount）
        private readonly Point ignorePoint;   // 触发拾取的那次点击位置
        private readonly Size ignoreHalf;
        private bool finished;
        private bool armed;

        /// <summary>开始拾取：立刻铺上接住点击的遮罩。done 在结束时恰好调用一次：选中返回坐标，取消返回 null。</summary>
        public static PickSession Begin(string what, Color accent, Point triggerPoint, Action<Point?> done)
        {
            return Begin(what, accent, triggerPoint, delegate(Point? point, TargetWindow target) { done(point); });
        }

        public static PickSession Begin(string what, Color accent, Point triggerPoint, Action<Point?, TargetWindow> done)
        {
            return new PickSession(what, accent, triggerPoint, done);
        }

        private PickSession(string what, Color accent, Point triggerPoint, Action<Point?, TargetWindow> done)
        {
            this.done = done;
            ignorePoint = triggerPoint;
            ignoreUntil = unchecked(Environment.TickCount + SystemInformation.DoubleClickTime);
            Size dbl = SystemInformation.DoubleClickSize;
            ignoreHalf = new Size(Math.Max(2, dbl.Width / 2), Math.Max(2, dbl.Height / 2));
            try
            {
                foreach (Screen s in Screen.AllScreens)
                    overlays.Add(new PickOverlay(this, s.Bounds, what, accent));
                foreach (PickOverlay o in overlays) o.Show();
                ActiveOverlay().Activate();   // 让遮罩接收键盘（Esc 随时可取消）
            }
            catch
            {
                finished = true;
                foreach (PickOverlay o in overlays)
                {
                    try { o.Close(); o.Dispose(); }
                    catch (Exception) { }
                }
                throw;
            }
        }

        public bool IsFinished { get { return finished; } }
        public bool IsArmed { get { return armed; } }

        /// <summary>截图并显示定格画面。应在主窗口移开之后调用；失败时抛出异常，由调用方取消。</summary>
        public void Arm()
        {
            if (finished || armed) return;
            Bitmap[] shots = new Bitmap[overlays.Count];
            try
            {
                HashSet<IntPtr> ignored = new HashSet<IntPtr>();
                foreach (PickOverlay o in overlays) ignored.Add(o.Handle);
                // 只忽略本次的拾取遮罩。在截图前后分别保留窗口层次，点击时再与实时命中结果核对。
                beforeShot = TargetWindow.Snapshot(ignored);
                for (int i = 0; i < overlays.Count; i++) shots[i] = Capture(overlays[i].Bounds);
                afterShot = TargetWindow.Snapshot(ignored);
                for (int i = 0; i < overlays.Count; i++)
                {
                    overlays[i].SetShot(shots[i]);
                    shots[i] = null;
                }
            }
            finally
            {
                foreach (Bitmap b in shots) if (b != null) b.Dispose();
            }
            armed = true;
            PickOverlay active = ActiveOverlay();
            active.ShowLensAt(active.PointToClient(Cursor.Position));
        }

        private PickOverlay ActiveOverlay()
        {
            Point c = Cursor.Position;
            foreach (PickOverlay o in overlays) if (o.Bounds.Contains(c)) return o;
            return overlays[0];
        }

        private static Bitmap Capture(Rectangle r)
        {
            Bitmap bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppRgb);
            try
            {
                using (Graphics g = Graphics.FromImage(bmp))
                    g.CopyFromScreen(r.Location, Point.Empty, r.Size, CopyPixelOperation.SourceCopy);
                return bmp;
            }
            catch { bmp.Dispose(); throw; }
        }

        /// <summary>这次按下是否应当忽略：定格画面出现前一律忽略；双击「拾取」的第二下也忽略。</summary>
        internal bool ShouldIgnorePress(Point screenPoint)
        {
            if (!armed) return true;
            bool inTime = unchecked(Environment.TickCount - ignoreUntil) < 0;
            bool near = Math.Abs(screenPoint.X - ignorePoint.X) <= ignoreHalf.Width &&
                        Math.Abs(screenPoint.Y - ignorePoint.Y) <= ignoreHalf.Height;
            return inTime && near;
        }

        /// <summary>取消拾取（等同于按 Esc）。</summary>
        public void Cancel() { Finish(null); }

        internal void Nudge(int dx, int dy)
        {
            if (!armed || finished) return;
            Point p = Cursor.Position;
            Point wanted = new Point(p.X + dx, p.Y + dy);
            foreach (PickOverlay o in overlays)
                if (o.Bounds.Contains(wanted))
                {
                    Cursor.Position = wanted;
                    ShowCursor(Cursor.Position);
                    return;
                }
        }

        private void ShowCursor(Point p)
        {
            foreach (PickOverlay o in overlays)
            {
                if (o.Bounds.Contains(p)) o.ShowLensAt(o.PointToClient(p));
                else o.HideLens();
            }
        }

        private TargetWindow Bind(Point p)
        {
            TargetWindow first = TargetWindow.At(beforeShot, p);
            if (first == null || !first.SameAs(TargetWindow.At(afterShot, p))) return null;
            TargetWindow live = TargetWindow.Capture(p);
            return first.SameAs(live) ? live : null;
        }

        internal void Finish(Point? result)
        {
            if (finished) return;   // 关闭遮罩时会再次进入这里，直接返回
            finished = true;
            try
            {
                foreach (PickOverlay o in overlays.ToArray())
                {
                    try { if (!o.IsClosing && !o.IsDisposed) o.Close(); }
                    catch (Exception) { }
                }
            }
            finally
            {
                // 此时选点遮罩已经关闭，主窗口仍在屏幕外。必须在通知主窗口恢复之前完成命中核对。
                TargetWindow target = null;
                try { if (result.HasValue) target = Bind(result.Value); }
                catch (Exception) { } // 无法可靠确认窗口交给调用方处理，不静默绑定其他窗口
                beforeShot = afterShot = null;
                done(result, target);
            }
        }
    }

    internal sealed class PickOverlay : Form
    {
        private const int LensPixels = 21;   // 放大镜取样 21×21 像素（奇数，正中一个像素就是目标点）
        private readonly int Zoom;
        private const double ShieldOpacity = 0.005;   // 约 1/255：肉眼看不见，但仍能接住鼠标

        private readonly PickSession session;
        private readonly string what;
        private readonly Color accent;
        private readonly Font font;
        private Bitmap shot;
        private Point cursor;
        private bool lensVisible;
        private Rectangle lensRect;
        private bool bannerAtBottom;
        private bool leftAccepted;   // 这次左键按下是在定格画面出现之后、且不是双击的第二下

        public PickOverlay(PickSession session, Rectangle bounds, string what, Color accent)
        {
            this.session = session;
            this.what = what;
            this.accent = accent;
            // 每个屏幕单独量取 DPI。放大镜始终取样原始的 21 × 21 个屏幕像素。
            float scale = Math.Max(1f, Native.ScaleAt(bounds.Location, 1f));
            int available = Math.Min(bounds.Width - 8, bounds.Height - (int)(26 * scale) - 16);
            Zoom = Math.Max(3, Math.Min((int)Math.Round(8 * scale), available / LensPixels));
            font = new Font(Theme.FontName, Math.Max(12, (int)Math.Round(13 * scale)), FontStyle.Bold, GraphicsUnit.Pixel);
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            Cursor = Cursors.Cross;
            BackColor = Color.Black;
            Opacity = ShieldOpacity;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        }

        internal bool IsClosing { get; private set; }

        /// <summary>放入截图：先在不可见状态下画好，再变为不透明，避免闪黑。</summary>
        internal void SetShot(Bitmap bmp)
        {
            shot = bmp;
            Invalidate();
            Update();
            Opacity = 0.999;   // 保持分层窗口，只改透明度，切换时不会重绘闪烁
        }

        public void ShowLensAt(Point clientPoint) { if (shot != null) MoveLens(clientPoint); }

        private string BannerText()
        {
            return what + "     方向键微调    单击或 Enter 确认    右键或 Esc 取消";
        }

        private Rectangle BannerRect()
        {
            Size text = TextRenderer.MeasureText(BannerText(), font);
            int w = Math.Min(ClientSize.Width - 12, text.Width + 40), h = text.Height + 18;
            if (text.Width + 12 > w)
                h = TextRenderer.MeasureText(BannerText(), font, new Size(Math.Max(1, w - 10), 200),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 18;
            int y = bannerAtBottom ? ClientSize.Height - h - 28 : 28;
            return new Rectangle((ClientSize.Width - w) / 2, y, w, h);
        }

        private void MoveLens(Point p)
        {
            if (shot == null) return;
            Rectangle oldLens = lensRect;
            Rectangle oldBanner = BannerRect();
            cursor = p;
            lensVisible = true;

            int size = LensPixels * Zoom;
            int capH = font.Height + 12;
            int x = p.X + 24, y = p.Y + 24;
            if (x + size > ClientSize.Width) x = p.X - 24 - size;
            if (y + size + capH > ClientSize.Height) y = p.Y - 24 - size - capH;
            x = Math.Max(2, Math.Min(x, ClientSize.Width - size - 2));
            y = Math.Max(2, Math.Min(y, ClientSize.Height - size - capH - 2));
            lensRect = new Rectangle(x, y, size, size + capH);

            // 鼠标靠近提示条时，把提示条挪到另一边，免得挡住要点的按钮
            bool wantBottom = p.Y < oldBanner.Height + 90;
            if (wantBottom != bannerAtBottom)
            {
                bannerAtBottom = wantBottom;
                Invalidate(Inflate(oldBanner));
                Invalidate(Inflate(BannerRect()));
            }
            Invalidate(Inflate(oldLens));
            Invalidate(Inflate(lensRect));
        }

        private static Rectangle Inflate(Rectangle r) { r.Inflate(4, 4); return r; }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (shot == null) { g.Clear(Color.Black); return; }   // 准备阶段：几乎透明的"接点击层"

            Rectangle clip = Rectangle.Intersect(e.ClipRectangle, new Rectangle(Point.Empty, shot.Size));
            if (clip.Width > 0 && clip.Height > 0)
                g.DrawImage(shot, clip, clip, GraphicsUnit.Pixel);

            Rectangle b = BannerRect();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = Theme.RoundRect(b, 10))
            {
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(235, 17, 24, 39))) g.FillPath(bg, path);
            }
            g.SmoothingMode = SmoothingMode.None;
            TextRenderer.DrawText(g, BannerText(), font, b, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

            if (lensVisible) DrawLens(g);
        }

        private void DrawLens(Graphics g)
        {
            int size = LensPixels * Zoom, half = LensPixels / 2;
            Rectangle img = new Rectangle(lensRect.X, lensRect.Y, size, size);
            g.FillRectangle(Brushes.Black, img);

            Rectangle src = new Rectangle(cursor.X - half, cursor.Y - half, LensPixels, LensPixels);
            Rectangle part = Rectangle.Intersect(src, new Rectangle(Point.Empty, shot.Size));
            if (part.Width > 0 && part.Height > 0)
            {
                Rectangle dst = new Rectangle(img.X + (part.X - src.X) * Zoom, img.Y + (part.Y - src.Y) * Zoom,
                                              part.Width * Zoom, part.Height * Zoom);
                InterpolationMode im = g.InterpolationMode;
                PixelOffsetMode pm = g.PixelOffsetMode;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(shot, dst, part, GraphicsUnit.Pixel);
                g.InterpolationMode = im;
                g.PixelOffsetMode = pm;
            }

            Rectangle center = new Rectangle(img.X + half * Zoom, img.Y + half * Zoom, Zoom, Zoom);
            using (Pen thin = new Pen(Color.FromArgb(150, accent), 1))
            {
                g.DrawLine(thin, img.X, center.Y + Zoom / 2, center.X - 1, center.Y + Zoom / 2);
                g.DrawLine(thin, center.Right + 1, center.Y + Zoom / 2, img.Right, center.Y + Zoom / 2);
                g.DrawLine(thin, center.X + Zoom / 2, img.Y, center.X + Zoom / 2, center.Y - 1);
                g.DrawLine(thin, center.X + Zoom / 2, center.Bottom + 1, center.X + Zoom / 2, img.Bottom);
            }
            using (Pen bold = new Pen(accent, 2)) g.DrawRectangle(bold, center);

            Rectangle cap = new Rectangle(lensRect.X, img.Bottom, lensRect.Width, lensRect.Height - size);
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(17, 24, 39))) g.FillRectangle(bg, cap);
            Point sp = PointToScreen(cursor);
            TextRenderer.DrawText(g, string.Format("X {0}   Y {1}", sp.X, sp.Y), font, cap, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            using (Pen border = new Pen(accent, 2)) g.DrawRectangle(border, lensRect);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            MoveLens(e.Location);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            HideLens();
        }

        internal void HideLens()
        {
            if (!lensVisible) return;
            lensVisible = false;
            Invalidate(Inflate(lensRect));
        }

        // 按下时判断是否有效；在"抬起"时才确定。按下和抬起都由遮罩接收，不会漏一个抬起事件给下面的程序
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
                leftAccepted = !session.ShouldIgnorePress(PointToScreen(e.Location));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left)
            {
                bool ok = leftAccepted;
                leftAccepted = false;
                if (ok) FinishLater(PointToScreen(e.Location));
            }
            else if (e.Button == MouseButtons.Right)
            {
                FinishLater(null);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Escape: FinishLater(null); return true;
                case Keys.Alt | Keys.F4: FinishLater(null); return true;
                case Keys.Enter:
                    // 按 Enter 打开拾取时，忽略同一按键的自动重复，避免立即确认旧坐标。
                    if (session.IsArmed && !session.IsFinished && MouseButtons == MouseButtons.None &&
                        (msg.LParam.ToInt64() & 0x40000000L) == 0)
                        FinishLater(Cursor.Position);
                    return true;
                case Keys.Left: session.Nudge(-1, 0); return true;
                case Keys.Right: session.Nudge(1, 0); return true;
                case Keys.Up: session.Nudge(0, -1); return true;
                case Keys.Down: session.Nudge(0, 1); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void WndProc(ref Message m)
        {
            // 显示配置变化时不能继续使用旧截图。切换到别的程序也应及时撤走置顶遮罩。
            if (session != null && !session.IsFinished && IsHandleCreated &&
                (m.Msg == 0x007E || (session.IsArmed && (m.Msg == 0x02E0 ||
                 (m.Msg == 0x001C && m.WParam == IntPtr.Zero))))) FinishLater(null);
            base.WndProc(ref m);
        }

        private void FinishLater(Point? result)
        {
            if (!IsClosing && !IsDisposed && IsHandleCreated && !session.IsFinished)
                BeginInvoke(new Action(delegate { session.Finish(result); }));
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            IsClosing = true;
            base.OnFormClosing(e);
        }

        // 遮罩被任何方式关掉（包括 Alt+F4、系统关闭窗口）都当作取消拾取，保证主窗口会回来、其他屏幕的遮罩也一起关掉
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            session.Finish(null);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (shot != null) shot.Dispose();
                font.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>在真实坐标显示准星和编号，不抢焦点，不截获鼠标，倒计时开始前可立即清除。</summary>
    internal sealed class MarkerForm : Form
    {
        private static readonly List<MarkerForm> active = new List<MarkerForm>();
        private readonly Timer timer = new Timer();
        private readonly Point center, origin;
        private readonly Color color;
        private readonly int radius;
        private readonly string label;
        private readonly Rectangle badge;
        private readonly Font badgeFont;

        public static void ClearAll()
        {
            foreach (MarkerForm m in active.ToArray()) m.Dispose();
        }

        public static void Flash(Point screenPoint, Color color, float scale)
        {
            ClearAll();
            ShowMarkers(new Dictionary<Point, string> { { screenPoint, "" } }, color, scale);
        }

        internal static Dictionary<Point, string> Group(Point? first, Point? second, Point? away)
        {
            var marks = new Dictionary<Point, string>();
            Point?[] coords = { first, second, away };
            string[] labels = { "1", "2", "移" };
            for (int i = 0; i < coords.Length; i++)
            {
                if (!coords[i].HasValue) continue;
                Point p = coords[i].Value;
                string existing;
                marks[p] = marks.TryGetValue(p, out existing) ? existing + "·" + labels[i] : labels[i];
            }
            return marks;
        }

        public static void FlashAll(Point? first, Point? second, Point? away, float scale)
        {
            ClearAll();
            ShowMarkers(Group(first, second, away), Color.FromArgb(19, 94, 172), scale);
        }

        private static void ShowMarkers(Dictionary<Point, string> marks, Color color, float scale)
        {
            var taken = new List<Rectangle>();
            try
            {
                foreach (Point p in marks.Keys)
                {
                    int r = Radius(Native.ScaleAt(p, scale));
                    taken.Add(new Rectangle(p.X - r, p.Y - r, r * 2 + 1, r * 2 + 1));
                }
                foreach (var pair in marks)
                {
                    MarkerForm m = new MarkerForm(pair.Key, pair.Value, color, Native.ScaleAt(pair.Key, scale), taken);
                    active.Add(m);
                    m.Show();
                    m.timer.Start();
                }
            }
            catch { ClearAll(); throw; }
        }

        private static int Radius(float scale) { return Math.Max(12, (int)(14 * scale)); }

        // 优先靠近准星，靠屏幕边缘时换边；三个点相邻时避开其他准星和编号。
        internal static Rectangle LabelBounds(Rectangle screen, Point point, int r, Size size, List<Rectangle> taken)
        {
            Rectangle best = Rectangle.Empty;
            int fewest = int.MaxValue;
            for (int ring = 0; ring <= 2; ring++)
            {
                int pad = r + 5 + ring * (size.Height + 3);
                foreach (int sx in new int[] { 1, -1 })
                foreach (int sy in new int[] { -1, 1 })
                {
                    int x = sx > 0 ? point.X + pad : point.X - pad - size.Width;
                    int y = sy > 0 ? point.Y + pad : point.Y - pad - size.Height;
                    x = Math.Max(screen.Left + 2, Math.Min(x, screen.Right - size.Width - 2));
                    y = Math.Max(screen.Top + 2, Math.Min(y, screen.Bottom - size.Height - 2));
                    Rectangle candidate = new Rectangle(x, y, size.Width, size.Height);
                    int count = 0;
                    foreach (Rectangle used in taken)
                        if (Rectangle.Inflate(candidate, 2, 2).IntersectsWith(used)) count++;
                    if (count == 0) return candidate;
                    if (count < fewest) { fewest = count; best = candidate; }
                }
            }
            return best;
        }

        private MarkerForm(Point p, string text, Color c, float scale, List<Rectangle> taken)
        {
            color = c;
            label = text;
            radius = Radius(scale);
            int d = radius + 5;
            Rectangle area = new Rectangle(p.X - d, p.Y - d, d * 2 + 1, d * 2 + 1);
            if (label.Length > 0)
            {
                badgeFont = new Font(Theme.FontName, Math.Max(12, 13 * scale), FontStyle.Bold, GraphicsUnit.Pixel);
                Size sz = TextRenderer.MeasureText(label, badgeFont, Size.Empty, TextFormatFlags.NoPadding);
                sz.Height += (int)(7 * scale);
                sz.Width = Math.Max(sz.Height, sz.Width + (int)(12 * scale));
                Rectangle tag = LabelBounds(Screen.FromPoint(p).Bounds, p, radius, sz, taken);
                taken.Add(tag);
                area = Rectangle.Union(area, Rectangle.Inflate(tag, 2, 2));
                tag.Offset(-area.X, -area.Y);
                badge = tag;
            }
            origin = area.Location;
            center = new Point(p.X - area.X, p.Y - area.Y);
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            Bounds = area;
            BackColor = Color.Magenta;
            TransparencyKey = Color.Magenta;
            timer.Interval = 2600;
            timer.Tick += delegate { Dispose(); };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x00000020 | 0x00000080 | 0x08000000; // TRANSPARENT | TOOLWINDOW | NOACTIVATE
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!IsDisposed) Location = origin;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            int x = center.X, y = center.Y, r = radius;
            // 颜色键窗口使用硬边，避免半透明抗锯齿像素在透明背景上产生粉边。
            using (Pen edge = new Pen(Color.White, Math.Max(4, r / 4 + 2)))
            using (Pen inner = new Pen(color, Math.Max(2, r / 4)))
            {
                foreach (Pen pen in new Pen[] { edge, inner })
                {
                    g.DrawEllipse(pen, x - r, y - r, r * 2, r * 2);
                    g.DrawLine(pen, x - r - 2, y, x - 4, y);
                    g.DrawLine(pen, x + 4, y, x + r + 2, y);
                    g.DrawLine(pen, x, y - r - 2, x, y - 4);
                    g.DrawLine(pen, x, y + 4, x, y + r + 2);
                }
            }
            using (SolidBrush fill = new SolidBrush(color))
            {
                g.FillRectangle(fill, x - 1, y - 1, 3, 3);
                if (label.Length == 0) return;
                using (GraphicsPath path = Theme.RoundRect(badge, 5))
                using (Pen pen = new Pen(Color.White, 2))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(pen, path);
                }
                TextRenderer.DrawText(g, label, badgeFont, badge, Color.White, TextFormatFlags.NoPadding |
                    TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                active.Remove(this);
                timer.Dispose();
                if (badgeFont != null) badgeFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
