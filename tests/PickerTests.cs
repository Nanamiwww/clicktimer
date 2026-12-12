using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows.Forms;

namespace ClickTimer
{
    internal static class Sim
    {
        public static bool Swap, Reject;
        public static int Pressed, Left;
        public static uint Pid = 2020420400, Tid = 33, Dpi = 96;
        public static List<uint> Sent = new List<uint>();
        public static IntPtr A = (IntPtr)11, B = (IntPtr)12, Me = (IntPtr)13, Hidden, Disabled, Minimized, Top = A, Transparent, Cloaked;
        public static IntPtr[] Order =
        {
            A
        };
        public static string ClassName = "Alpha";
        public static Point Position = new Point(36, 95);
        public static void NoShow()
        {
            throw new InvalidOperationException("No desktop actions");
        }

        private static int n;
        private static void Check(bool ok, string s)
        {
            if (!ok)
                throw new InvalidOperationException(s);
            Console.WriteLine((++n) + " PASS " + s);
        }

        private const BindingFlags pr = BindingFlags.Instance | BindingFlags.NonPublic;
        private static void Set(object o, string f, object v)
        {
            o.GetType().GetField(f, pr).SetValue(o, v);
        }

        private static object Call(object o, string method, params object[] args)
        {
            return o.GetType().GetMethod(method, pr).Invoke(o, args);
        }

        private static void Key(PickOverlay overlay, Keys key, bool repeat)
        {
            Message m = Message.Create(overlay.Handle, 0x0100, (IntPtr)key, repeat ? (IntPtr)0x40000000 : IntPtr.Zero);
            Call(overlay, "ProcessCmdKey", m, key);
            Application.DoEvents();
        }

        [STAThread]
        public static void Main()
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Check(Native.PrimaryButton(true) && Sent[0] == 2, "Press left");
            Swap = true;
            Reject = true;
            Check(!Native.PrimaryButton(false) && Sent[1] == 4, "Failed release retained left physical button");
            Reject = false;
            Check(Native.PrimaryButton(false) && Sent[2] == 4, "Retry releases original physical key");
            Check(Native.PrimaryButton(false) && Sent.Count == 3, "No redundant release");
            Pressed = 2;
            Check(Native.PrimaryIsDown() && !Native.PrimaryButton(true) && Sent.Count == 3, "Reject pressed primary on swapped input");
            Pressed = 0;
            Check(Native.PrimaryButton(true) && Sent[3] == 8, "Swapped primary uses right press");
            Swap = false;
            Check(Native.PrimaryButton(false) && Sent[4] == 16, "Swapped press always pairs with right up");
            Point p = new Point(80, 45);
            var t = TargetWindow.Capture(p);
            Check(t != null && t.Check(p) == null && t.Label.Contains("Simulation"), "Normal target");
            Order = new IntPtr[]
            {
                B,
                A
            };
            Top = B;
            Check(t.Check(p) != null, "Cover by another window of same thread");
            Top = A;
            Disabled = B;
            Check(t.Check(p) != null, "Disabled window occludes target");
            Disabled = IntPtr.Zero;
            Cloaked = B;
            Check(t.Check(p) == null, "Cloaked window ignored");
            Cloaked = IntPtr.Zero;
            Transparent = B;
            Check(t.Check(p) == null, "Transparent layered window ignored");
            Transparent = IntPtr.Zero;
            Hidden = B;
            Check(t.Check(p) == null, "Hidden window ignored");
            Hidden = IntPtr.Zero;
            Minimized = B;
            Check(t.Check(p) == null, "Minimized window ignored");
            Minimized = IntPtr.Zero;
            Order = new IntPtr[]
            {
                A
            };
            Left = 2;
            Check(t.Check(p) != null, "Moved target");
            Left = 0;
            Pid++;
            Check(t.Check(p) != null, "Process changed");
            Pid--;
            Tid++;
            Check(t.Check(p) != null, "Thread changed");
            Tid--;
            ClassName = "Beta";
            Check(t.Check(p) != null, "Class changed");
            ClassName = "Alpha";
            Order = new IntPtr[]
            {
                Me,
                A
            };
            Top = Me;
            Check(TargetWindow.Capture(p) == null && Native.CheckNotSelf(p) != null, "Reject own UI with and without guard");
            var frozen = TargetWindow.Snapshot(new HashSet<IntPtr> { Me });
            Check(t.SameAs(TargetWindow.At(frozen, p)), "Skip only picker overlays");
            Order = new IntPtr[]
            {
                A
            };
            Top = A;
            var session = (PickSession)FormatterServices.GetUninitializedObject(typeof(PickSession));
            Set(session, "beforeShot", frozen);
            Set(session, "afterShot", frozen);
            Check(Call(session, "Bind", p) != null, "Same target before, after and at pick");
            Order = new IntPtr[]
            {
                B,
                A
            };
            Top = B;
            Check(Call(session, "Bind", p) == null, "Target changed during freeze");
            Set(session, "afterShot", TargetWindow.Snapshot(new HashSet<IntPtr>()));
            Order = new IntPtr[]
            {
                A
            };
            Top = A;
            Check(Call(session, "Bind", p) == null, "Target changed during capture");
            Set(session, "afterShot", frozen);
            int callbacks = 0;
            Point? chosen = null;
            Action<Point?, TargetWindow> done = delegate (Point? c, TargetWindow w)
            {
                callbacks++;
                chosen = c;
            };
            var overlays = new List<PickOverlay>();
            Set(session, "done", done);
            Set(session, "overlays", overlays);
            using (var o = new PickOverlay(session, new Rectangle(0, 0, 800, 600), "Test", Color.Blue))
            {
                Check((int)typeof(PickOverlay).GetField("Zoom", pr).GetValue(o) == 8, "96 DPI lens size");
                Key(o, Keys.Enter, false);
                Check(!session.IsFinished && callbacks == 0, "Enter ignored while preparing");
                Set(session, "armed", true);
                Key(o, Keys.Enter, true);
                Check(!session.IsFinished && callbacks == 0, "Repeated Enter ignored");
                Key(o, Keys.Enter, false);
                Check(session.IsFinished && callbacks == 1 && chosen == Position, "Enter selects position");
                session.Cancel();
                Check(callbacks == 1, "Callback idempotent");
                Set(session, "finished", false);
                Key(o, Keys.Escape, false);
                Check(session.IsFinished && callbacks == 2 && chosen == null, "Escape cancels");
            }

            Dpi = 192;
            using (var o = new PickOverlay(session, new Rectangle(-1920, 0, 1920, 1080), "Test", Color.Blue))
            {
                Check((int)typeof(PickOverlay).GetField("Zoom", pr).GetValue(o) == 16, "192 DPI lens size");
            }

            var points = MarkerForm.Group(p, p, p);
            Check(points.Count == 1 && points[p] == "1·2·移", "Combined labels for coincident coordinates");
            points = MarkerForm.Group(null, p, null);
            Check(points.Count == 1 && points[p] == "2", "Single preview");
            var screen = new Rectangle(-1920, 0, 1920, 1080);
            Point edge = new Point(-1920, 0);
            var taken = new List<Rectangle>();
            for (int i = 0; i < 3; i++)
            {
                var bounds = MarkerForm.LabelBounds(screen, edge, 15, new Size(35, 24), taken);
                Check(screen.Contains(bounds) && !bounds.Contains(edge) && !taken.Exists(delegate (Rectangle b)
                {
                    return b.IntersectsWith(bounds);
                }), "Edge marker no overlap " + i);
                taken.Add(bounds);
            }

            Console.WriteLine("TESTS " + n + " done. No native input or real desktop overlay.");
        }
    }
}
