using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ClickTimer
{
    internal static class Theme
    {
        public const string FontName = "Microsoft YaHei UI";
        public static readonly Color Ink=Color.FromArgb(27,34,47), Sub=Color.FromArgb(79,91,109),
            Blue=Color.FromArgb(27,91,208), Red=Color.FromArgb(180,47,43),
            Edge=Color.FromArgb(206,214,224), Line=Color.FromArgb(230,234,239),
            Light=Color.White, Off=Color.FromArgb(245,247,250), Hover=Color.FromArgb(236,241,247);

        const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool SystemParametersInfo(uint action, uint parameter, out int value, uint flags);

        // Cache on the UI thread. Pick up changed preferences without a polling timer.
        static bool? motion;
        static int lastMotionCheck;
        internal static bool MotionEnabled
        {
            get
            {
                int now = Environment.TickCount;
                if (!motion.HasValue || unchecked((uint)(now - lastMotionCheck)) >= 1000)
                {
                    int enabled;
                    try
                    {
                        motion = SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, out enabled, 0) && enabled != 0;
                    }
                    catch (DllNotFoundException) { motion = false; }
                    catch (EntryPointNotFoundException) { motion = false; }
                    lastMotionCheck = now;
                }
                return motion.Value;
            }
        }

        internal static Color Mix(Color from, Color to, float amount)
        {
            if (amount <= 0) return from;
            if (amount >= 1) return to;
            return Color.FromArgb((int)Math.Round(from.R + (to.R - from.R) * amount),
                (int)Math.Round(from.G + (to.G - from.G) * amount),
                (int)Math.Round(from.B + (to.B - from.B) * amount));
        }

        public static void Write(Graphics g,string text,Font font,RectangleF box,Color color,bool center=false,bool wrap=false)
        {
            if(String.IsNullOrEmpty(text)||box.Width<1||box.Height<1)return;
            var state=g.Save();
            g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using(var brush=new SolidBrush(color))
            using(var format=new StringFormat(StringFormat.GenericTypographic))
            {
                format.Alignment=center?StringAlignment.Center:StringAlignment.Near;
                format.LineAlignment=StringAlignment.Center;
                format.Trimming=StringTrimming.EllipsisCharacter;
                if(!wrap)format.FormatFlags|=StringFormatFlags.NoWrap;
                g.DrawString(text,font,brush,box,format);
            }
            g.Restore(state);
        }
        public static float Measure(Graphics g,string text,Font font)
        {
            if(string.IsNullOrEmpty(text))return 0;
            return g.MeasureString(text,font,9999,StringFormat.GenericTypographic).Width;
        }
        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d < 1)
            {
                path.AddRectangle(r);
                return path;
            }

            path.AddArc(r.Left, r.Top, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void Outline(Graphics g, Size size, float scale, Color fill, Color border)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = RoundRect(new RectangleF(.6f, .6f, size.Width - 1.25f, size.Height - 1.25f), 5 * scale))
            using (var brush = new SolidBrush(fill))
            using (var pen = new Pen(border, Math.Max(1, scale)))
            {
                g.FillPath(brush, path);
                g.DrawPath(pen, path);
            }
        }

        public const TextFormatFlags TextFlags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        public static void Glyph(Graphics g, string icon, float cx, float cy, float s, Color color)
        {
            if (string.IsNullOrEmpty(icon))
                return;
            GraphicsState st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(s, s);
            using (var p = new Pen(color, 1.35f))
            using (var b = new SolidBrush(color))
            {
                p.StartCap = p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                switch (icon)
                {
                    case "minus":
                    case "min":
                        g.DrawLine(p, -5, 0, 5, 0);
                        break;
                    case "plus":
                        g.DrawLine(p, -5, 0, 5, 0);
                        g.DrawLine(p, 0, -5, 0, 5);
                        break;
                    case "max":
                        p.Width = 1;
                        g.DrawRectangle(p, -5, -5, 10, 10);
                        break;
                    case "restore":
                        p.Width = 1;
                        g.DrawRectangle(p, -5, -3, 8, 8);
                        g.DrawLines(p, new[] { new Point(-3, -4), new Point(-3, -5), new Point(5, -5), new Point(5, 3), new Point(4, 3) });
                        break;
                    case "close":
                        p.Width = 1.15f;
                        g.DrawLine(p, -5, -5, 5, 5);
                        g.DrawLine(p, 5, -5, -5, 5);
                        break;
                    case "more":
                        for (int x = -5; x <= 5; x += 5)
                            g.FillEllipse(b, x - 1.2f, -1.2f, 2.4f, 2.4f);
                        break;
                    case "pin":
                        g.DrawPolygon(p, new Point[] { new Point(3, -7), new Point(7, -3), new Point(5, -2), new Point(2, 2), new Point(2, 5), new Point(1, 6), new Point(-6, -1), new Point(-5, -2), new Point(-2, -2), new Point(2, -5) });
                        g.DrawLine(p, -2, 2, -7, 7);
                        break;
                    case "pick":
                        g.DrawEllipse(p, -5, -5, 10, 10);
                        g.FillEllipse(b, -1, -1, 2, 2);
                        for (int j = 0; j < 4; j++)
                        {
                            g.DrawLine(p, 0, 4, 0, 7);
                            g.RotateTransform(90);
                        }

                        break;
                    case "eye":
                        using (var shape = new GraphicsPath())
                        {
                            shape.AddBezier(-8, 0, -4, -7, 4, -7, 8, 0);
                            shape.AddBezier(8, 0, 4, 7, -4, 7, -8, 0);
                            g.DrawPath(p, shape);
                        }

                        g.DrawEllipse(p, -2, -2, 4, 4);
                        break;
                    case "all":
                        for (int j = 0; j < 4; j++)
                        {
                            g.DrawLines(p, new[] { new Point(-3, -6), new Point(-7, -6), new Point(-7, -2) });
                            g.RotateTransform(90);
                        }

                        g.DrawEllipse(p, -2, -2, 4, 4);
                        break;
                    case "play":
                        g.FillPolygon(b, new[] { new Point(-4, -6), new Point(6, 0), new Point(-4, 6) });
                        break;
                    case "stop":
                        g.FillRectangle(b, -5, -5, 10, 10);
                        break;
                    case "down":
                    case "next":
                        if (icon == "down")
                            g.RotateTransform(90);
                        g.DrawLines(p, new[] { new Point(-2, -4), new Point(2, 0), new Point(-2, 4) });
                        break;
                    case "warning":
                        g.DrawPolygon(p, new[] { new Point(0, -7), new Point(8, 6), new Point(-8, 6) });
                        g.DrawLine(p, 0, -2, 0, 1);
                        g.FillEllipse(b, -.8f, 3, 1.6f, 1.6f);
                        break;
                    case "folder":
                        g.DrawPolygon(p, new[] { new Point(-7, -5), new Point(-2, -5), new Point(0, -3), new Point(7, -3), new Point(7, 5), new Point(-7, 5) });
                        break;
                }
            }

            g.Restore(st);
        }
    }

    internal sealed class SoftLabel:Label
    {
        public SoftLabel(){DoubleBuffered=true;}
        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Write(e.Graphics,Text,Font,ClientRectangle,ForeColor);
        }
    }
    internal class Surface : Panel
    {
        public Surface()
        {
            DoubleBuffered = true;
            BackColor = Color.White;
            ResizeRedraw = true;
        }
    }

    // Animate only a paint value. Input and command state never wait for a frame.
    internal sealed class ControlTransition
    {
        readonly Control owner;
        Timer timer;
        long started;
        int duration;
        float start, target;
        public float Value { get; private set; }

        public ControlTransition(Control control)
        {
            owner = control;
            owner.VisibleChanged += delegate { if (!owner.Visible) Finish(); };
            owner.EnabledChanged += delegate { if (!owner.Enabled) Finish(); };
            owner.HandleDestroyed += delegate { Finish(); };
            owner.Disposed += delegate { if (timer != null) timer.Dispose(); };
        }

        bool CanAnimate()
        {
            if (owner.IsDisposed || owner.Disposing || !owner.IsHandleCreated || !owner.Visible || !owner.Enabled)
                return false;
            Form form = owner.FindForm();
            return form != null && form.Visible && form.WindowState != FormWindowState.Minimized && Theme.MotionEnabled;
        }

        void Finish()
        {
            if (timer != null) timer.Stop();
            Value = target;
        }

        public void MoveTo(float value, int milliseconds)
        {
            target = value;
            if (milliseconds <= 0 || Value == value || !CanAnimate())
                Finish();
            else
            {
                start = Value;
                started = Stopwatch.GetTimestamp();
                duration = milliseconds;
                if (timer == null)
                {
                    timer = new Timer { Interval = 15 };
                    timer.Tick += Advance;
                }
                timer.Start();
            }
            owner.Invalidate();
        }

        void Advance(object sender, EventArgs e)
        {
            double t = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency / duration;
            if (t >= 1 || !CanAnimate())
                Finish();
            else
                Value = start + (target - start) * (float)(t * (2 - t));
            owner.Invalidate();
        }
    }

    internal sealed class TickBox : CheckBox
    {
        public float Factor = 1;
        readonly ControlTransition mark;
        public TickBox()
        {
            mark = new ControlTransition(this);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Cursor = Cursors.Hand;
        }

        protected override void OnCheckedChanged(EventArgs e)
        {
            mark.MoveTo(Checked ? 1 : 0, 115);
            base.OnCheckedChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float size = 15 * Factor, top = (Height - size) / 2;
            var box = new RectangleF(Factor, top, size - Factor, size - Factor);
            Color ink = Enabled ? Theme.Blue : Theme.Sub;
            float amount = mark.Value;
            using (var path = Theme.RoundRect(box, 2.4f * Factor))
            using (var p = new Pen(Theme.Mix(Enabled ? Theme.Sub : Theme.Edge, ink, amount), Factor))
            using (var fill = new SolidBrush(Theme.Mix(Enabled ? Color.White : Theme.Off, ink, amount)))
            {
                g.FillPath(fill, path);
                g.DrawPath(p, path);
                if (amount > 0)
                using (var check = new Pen(Color.White, Factor * 1.6f))
                {
                    PointF a = new PointF(4 * Factor, top + 7 * Factor);
                    PointF b = new PointF(7 * Factor, top + 10 * Factor);
                    if (amount < .35f)
                        g.DrawLine(check, a.X, a.Y, a.X + 3 * Factor * amount / .35f, a.Y + 3 * Factor * amount / .35f);
                    else
                    {
                        float tail = (amount - .35f) / .65f;
                        g.DrawLines(check, new[] { a, b, new PointF(b.X + 5 * Factor * tail, b.Y - 6 * Factor * tail) });
                    }
                }
            }

            int x = (int)(23 * Factor);
            Theme.Write(g,Text,Font,new Rectangle(x,0,Width-x,Height),ForeColor);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, new Rectangle(x - 2, 1, Width - x, Height - 2));
        }
    }

    internal sealed class ActionButton : Button
    {
        public float Factor = 1;
        public string Icon, Kind;
        public bool SelectedStyle;
        bool over, down;
        readonly ControlTransition feedback;
        float FeedbackTarget { get { return over ? (down ? 2 : 1) : 0; } }
        internal Func<int> ActionEpoch;
        int? pressEpoch;
        protected override void OnClick(EventArgs e)
        {
            if (ActionEpoch != null && pressEpoch.HasValue && pressEpoch.Value != ActionEpoch())
                return;
            base.OnClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (ActionEpoch != null && (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) && !pressEpoch.HasValue)
                pressEpoch = ActionEpoch();
            base.OnKeyDown(e);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            base.OnKeyUp(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
                pressEpoch = null;
        }

        public ActionButton(string title, string icon, string kind)
        {
            feedback = new ControlTransition(this);
            Text = title;
            Icon = icon;
            Kind = kind;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint, true);
        }

        public void Change(string text, string icon, string kind)
        {
            if (Text == text && icon == Icon && Kind == kind)
                return;
            Text = text;
            Icon = icon;
            Kind = kind;
            feedback.MoveTo(FeedbackTarget, 0);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            over = true;
            feedback.MoveTo(FeedbackTarget, 100);
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            over = down = false;
            feedback.MoveTo(0, 110);
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            down = e.Button == MouseButtons.Left;
            if (down && ActionEpoch != null)
                pressEpoch = ActionEpoch();
            feedback.MoveTo(FeedbackTarget, 90);
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            down = false;
            feedback.MoveTo(FeedbackTarget, 100);
            base.OnMouseUp(e);
            pressEpoch = null;
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            over = down = false;
            feedback.MoveTo(0, 0);
            base.OnEnabledChanged(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float s = Factor;
            var bg = Parent is Form && Kind == "plain" && Text.Length == 0 ? Theme.Light : Parent.BackColor;
            g.Clear(bg);
            bool main = Kind == "main" || Kind == "stop";
            Color text = Kind == "link" || SelectedStyle ? Theme.Blue : Kind == "box" ? Theme.Ink : Theme.Sub;
            if (!Enabled)
                text = Color.FromArgb(114, 124, 136);
            Color fill = SelectedStyle ? Color.FromArgb(228, 239, 251) : bg;
            float intensity = Enabled ? feedback.Value : 0;
            if (main)
            {
                fill = !Enabled ? Theme.Line : Kind == "stop" ? Theme.Red : Theme.Blue;
                if (Enabled)
                {
                    text = Color.White;
                    if (intensity > 0)
                    {
                        Color hover = ControlPaint.Dark(fill, .06f);
                        fill = intensity <= 1 ? Theme.Mix(fill, hover, intensity)
                            : Theme.Mix(hover, ControlPaint.Dark(fill, .22f), intensity - 1);
                    }
                }
            }
            else if (Icon == "close")
            {
                fill = intensity <= 1 ? Theme.Mix(fill, Theme.Red, intensity)
                    : Theme.Mix(Theme.Red, ControlPaint.Dark(Theme.Red, .12f), intensity - 1);
                if (intensity >= .7f) text = Color.White;
                else if (intensity > 0) text = Theme.Mix(text, Theme.Ink, intensity / .7f);
            }
            else
                fill = intensity <= 1 ? Theme.Mix(fill, Theme.Hover, intensity)
                    : Theme.Mix(Theme.Hover, Theme.Edge, intensity - 1);

            if (Kind == "box" || main)
                Theme.Outline(g, ClientSize, s, fill, main ? fill : Enabled ? Theme.Edge : Theme.Line);
            else
                g.Clear(fill);

            float tw = Theme.Measure(g, Text, Font);
            float gap = string.IsNullOrEmpty(Icon) ? 0 : 22*s;
            float start=(Width-tw-gap)/2;
            Theme.Glyph(g,Icon,tw==0?Width/2f:start+8*s,Height/2f,s,text);
            if(tw>0)Theme.Write(g,Text,Font,new RectangleF(start+gap,0,tw+3,Height),text);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -4, -4), text, fill);
        }
    }

    // Border and unit stay outside the editor. Time values are accepted in whole milliseconds only.
    internal sealed class Field : Surface
    {
        public readonly TextBox Edit = new TextBox();
        public readonly string Prefix;
        public readonly bool Time;
        public readonly int MinimumMs;
        readonly ActionButton minus, plus;
        float factor = 1;
        public Field(string prefix, string name, bool time, int min)
        {
            Prefix = prefix;
            Time = time;
            MinimumMs = min;
            Edit.BorderStyle = BorderStyle.None;
            Edit.ForeColor=Theme.Ink;
            Edit.BackColor=time?Color.White:Theme.Off;
            Edit.TabIndex=0;
            Cursor=Cursors.IBeam;
            MouseDown+=delegate{if(Enabled){Edit.Focus();Edit.SelectAll();}};

            Edit.TextAlign = time ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            Edit.MaxLength = time ? 15 : 9;
            Edit.AccessibleName = name;
            Controls.Add(Edit);
            Edit.Enter += delegate
            {
                Invalidate();
            };
            Edit.Leave += delegate
            {
                Invalidate();
            };
            Edit.KeyDown += delegate (object o, KeyEventArgs e)
            {
                if (Time && (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down))
                {
                    Step(e.KeyCode == Keys.Up ? 1 : -1, e.Modifiers);
                    e.SuppressKeyPress = true;
                }

                if (Time && e.KeyCode == Keys.Enter)
                {
                    NormalizeTime();
                    e.SuppressKeyPress = true;
                }
            };
            if (time)
            {
                Edit.TextChanged += delegate
                {
                    AlignTime();
                };
                minus = new ActionButton("", "minus", "plain");
                plus = new ActionButton("", "plus", "plain");
                minus.AccessibleName = "减少" + name;
                plus.AccessibleName = "增加" + name;
                minus.Click += delegate
                {
                    Step(-1, ModifierKeys);
                };
                plus.Click += delegate
                {
                    Step(1, ModifierKeys);
                };
                Controls.Add(minus);
                Controls.Add(plus);
                Edit.Leave += delegate
                {
                    NormalizeTime();
                };
            }
        }

        public bool TryMs(out int n)
        {
            n = 0;
            decimal d;
            string v = Edit.Text.Trim().Replace(',', '.');
            if (v.Length == 0 || v.IndexOf('.') >= 0 && v.Length - v.IndexOf('.') > 4 || !decimal.TryParse(v, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out d) || d > 86400m || d < 0)
                return false;
            n = (int)(d * 1000m);
            return n >= MinimumMs;
        }

        public static string FormatMs(int n)
        {
            return (n / 1000m).ToString("0.000", CultureInfo.InvariantCulture);
        }

        public void NormalizeTime()
        {
            int n;
            if (TryMs(out n) && Edit.Text != FormatMs(n))
                Edit.Text = FormatMs(n);
        }

        internal void Step(int dir, Keys modifiers)
        {
            int n;
            if (!TryMs(out n))
                n = MinimumMs;
            int step = (modifiers & Keys.Control) != 0 ? 1 : (modifiers & Keys.Shift) != 0 ? 1000 : 100;
            Edit.Text = FormatMs(Math.Min(86400000, Math.Max(MinimumMs, n + step * dir)));
        }

        bool bad;
        public bool Invalid
        {
            get
            {
                return bad;
            }

            set
            {
                if (bad != value)
                {
                    bad = value;
                    Invalidate();
                }
            }
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            if(Edit!=null)Edit.BackColor=Time?Color.White:Theme.Off;
            Invalidate();
        }
        Font numeric,smaller,smallest;
        int Z(int i)
        {
            return (int)Math.Round(i * factor);
        }

        void AlignTime()
        {
            if(numeric==null||Width<Z(92))return;
            int limit=Width-Z(76);
            Font chosen=numeric;
            int width;
            // The overload without a graphics context includes glyph padding.
            // Creating a control handle here would also force its parent HWND too early.
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
            {
                width = TextRenderer.MeasureText(g, Edit.Text, chosen, Size.Empty, Theme.TextFlags).Width;
                if (width + Z(5) > limit)
                {
                    chosen = smaller;
                    width = TextRenderer.MeasureText(g, Edit.Text, chosen, Size.Empty, Theme.TextFlags).Width;
                }
                if (width + Z(5) > limit)
                {
                    chosen = smallest;
                    width = TextRenderer.MeasureText(g, Edit.Text, chosen, Size.Empty, Theme.TextFlags).Width;
                }
            }
            if(!Object.ReferenceEquals(Edit.Font,chosen))Edit.Font=chosen;
            int ew=Math.Min(Math.Max(Z(16),width+Z(5)),limit);
            Edit.SetBounds(0,(Height-Edit.PreferredHeight)/2,ew,Edit.PreferredHeight);
            Invalidate();
        }
        public void Fit(float scale,Font digits,Font label,Font small=null,Font mini=null)
        {
            factor=scale;
            Font=label;
            Edit.ForeColor=Theme.Ink;
            Edit.BackColor=Time?Color.White:Theme.Off;
            if(Time)
            {
                numeric=digits;smaller=small;smallest=mini;
                minus.Factor=plus.Factor=scale;
                minus.SetBounds(Width-Z(55),(Height-Z(28))/2,Z(26),Z(28));
                plus.SetBounds(Width-Z(26),(Height-Z(28))/2,Z(26),Z(28));
                AlignTime();
            }
            else
            {
                Edit.Font=digits;
                Edit.SetBounds(Z(23),(Height-Edit.PreferredHeight)/2,Math.Max(1,Width-Z(36)),Edit.PreferredHeight);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;g.Clear(Color.White);
            if(Time)
            {
                int unitX=Edit.Right+Z(2);
                Theme.Write(g,Prefix,Font,new Rectangle(unitX,Z(3),Z(19),Height),Theme.Sub);
            }
            else
            {
                bool left=Prefix=="X";
                g.SmoothingMode=SmoothingMode.AntiAlias;
                var b=new RectangleF(left?0:-Z(9),0,Width+Z(9),Height);
                using(var shape=Theme.RoundRect(b,6*factor))
                using(var fill=new SolidBrush(Theme.Off))g.FillPath(fill,shape);
                if(!left)using(var p=new Pen(Color.FromArgb(216,222,231),factor))
                    g.DrawLine(p,0,Z(8),0,Height-Z(8));
                Theme.Write(g,Prefix,Font,new Rectangle(Z(11),0,Z(16),Height),Theme.Sub);
            }
            if(Invalid||ContainsFocus)
                using(var p=new Pen(Invalid?Theme.Red:Theme.Blue,Math.Max(1.4f,factor*1.5f)))
                    g.DrawLine(p,Time?0:Z(5),Height-Z(1),Time?Edit.Right+Z(17):Width-Z(5),Height-Z(1));
        }
    }
}
