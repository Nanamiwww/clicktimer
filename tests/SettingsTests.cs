using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using System.Globalization;
using System.Text;

namespace ClickTimer
{
    internal static class Native
    {
        public static void EnableDpiAwareness()
        {
        }
    }

    internal class MainForm : Form
    {
    }

    internal static class Tests
    {
        static string root;
        static int n;
        static void Assert(bool condition, string what)
        {
            if (!condition)
                throw new Exception(what);
            Console.WriteLine("OK " + what);
            n++;
        }

        static void Prepare(Control c)
        {
            IntPtr h = c.Handle;
            foreach (Control child in c.Controls)
                Prepare(child);
            c.PerformLayout();
        }

        static T Read<T>(object target, string f)
        {
            return (T)target.GetType().GetField(f, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(target);
        }

        static void TestForm(AppSettings s, bool has)
        {
            using (Form f = (Form)Activator.CreateInstance(typeof(Profiles), BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] { s, has }, null))
            {
                Prepare(f);
                typeof(Form).GetMethod("OnShown", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(f, new object[] { EventArgs.Empty });
                var l = Read<ListView>(f, "list");
                var d = Read<Label>(f, "detail");
                Assert(l.Items.Count > 0 == has, "list matches data");
                Assert(Read<Button>(f, "save").Enabled == has, "respect canSave");
                Assert(Read<Button>(f, "load").Enabled == has, "loading valid");
                Assert((d.Text.Length > 0) == has, "detail visibility");
                foreach (Control c in f.Controls)
                    Assert(f.ClientRectangle.Contains(c.Bounds), "in bounds " + c.GetType().Name);
                using (Bitmap b = new Bitmap(f.Width, f.Height))
                    f.DrawToBitmap(b, new Rectangle(Point.Empty, b.Size));
            }
        }

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Thread.CurrentThread.CurrentCulture = new CultureInfo("fr-FR");
            // run.ps1 places this test executable in a fresh, private temp folder.
            root = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            if (!Path.GetFileName(root).StartsWith("ClickTimer-tests-", StringComparison.Ordinal) || !String.Equals(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), Path.GetDirectoryName(root), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Use tests/run.ps1 to isolate settings.");
            string file = Path.Combine(root, "settings-v1.3.ini"), old = Path.Combine(root, "settings.ini");
            var s = AppSettings.LoadFrom(root);
            Assert(s.LoadWarning == null && s.Delay == 5 && s.Hotkey == 9 && s.ProtectTarget && s.MaxLateMs == 500, "defaults");
            TestForm(s, false);
            Assert(s.StorePlan("A", false) != null, "missing coordinates");
            string orig = "First=-880,519\r\nSecond=1800,-1000\r\nAway=5,10\r\nUseSecond=1\r\nTopMost=1\r\nDelay=0.12345\r\nInterval=0.001\r\n";
            File.WriteAllText(old, orig, Encoding.UTF8);
            s = AppSettings.LoadFrom(root);
            Assert(s.First == new Point(-880, 519) && s.Second == new Point(1800, -1000) && s.UseSecond && s.Away.HasValue, "negative legacy coordinates");
            Assert(s.Interval == 0.100m && s.Delay == 0.123m && s.LoadWarning != null, "legacy normalization");
            Assert(s.ProtectTarget && s.TopMost && s.Hotkey == 9, "default legacy");
            s.Delay = 1.005m;
            s.Interval = 5.15m;
            s.Hotkey = 8;
            s.MaxLateMs = 1000;
            Assert(s.StorePlan("A", false) == null, "store");
            Assert(s.StorePlan("a", false) != null, "duplicate");
            s.Delay = 86400m;
            s.KeepPosition = true;
            s.Away = null;
            s.UseSecond = false;
            s.MaxLateMs = 350;
            s.ProtectTarget = false;
            Assert(s.StorePlan("甲 = test [data]", false) == null, "unicode with symbols");
            Assert(s.StorePlan("", false) != null && s.StorePlan("zero\nx", false) != null && s.StorePlan(new string ('山', 65), false) != null, "invalid names");
            Assert(s.RenameOrDelete("甲 = test [data]", "a") != null, "rename conflict");
            Assert(s.RenameOrDelete("甲 = test [data]", "验证名称") == null && s.Has("验证名称"), "rename");
            Assert(s.StorePlan("ABC", false) == null && s.RenameOrDelete("ABC", "abc") == null && s.RenameOrDelete("abc", null) == null && !s.Has("ABC"), "case change and delete");
            s = AppSettings.LoadFrom(root);
            Assert(s.LoadWarning == null && s.Has("A") && s.Has("验证名称") && s.KeepPosition && !s.Away.HasValue && !s.ProtectTarget && s.Delay == 86400, "load settings");
            TestForm(s, true);
            s.Hotkey = 7;
            s.TopMost = false;
            s.ApplyPlan("a");
            Assert(s.Hotkey == 7 && !s.TopMost && s.Delay == 1.005m && s.Interval == 5.15m && s.MaxLateMs == 1000 && s.ProtectTarget, "applying excludes global settings");
            Assert(s.Away == new Point(5, 10) && s.UseSecond, "applying coordinate mode");
            s.Interval = 0.12345m;
            Assert(s.Save() != null, "reject hidden precision");
            s.Interval = 25.620m;
            Assert(s.StorePlan("A", true) == null, "overwrite");
            Assert(AppSettings.LoadFrom(root).Interval == 25.620m, "confirm persisted");
            Assert(File.ReadAllText(old, Encoding.UTF8) == orig, "legacy unchanged");
            Assert(File.Exists(file + ".bak"), "backup");
            using (var block = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert(s.RenameOrDelete("A", null) != null && s.Has("A"), "failed file replace rolls back delete");
                Assert(s.StorePlan("X", false) != null && !s.Has("X"), "failed write rolls back new");
            }

            Assert(Directory.GetFiles(root, "*.tmp").Length == 0, "temp cleanup");
            File.WriteAllText(file, "Version=1.3\nDelay=x\n");
            s = AppSettings.LoadFrom(root);
            Assert(s.LoadWarning != null && s.Has("A"), "fallback backup");
            Assert(s.Save() == null && Directory.GetFiles(root, "*.damaged-*").Length == 1, "keep damaged");
            for (int item = 0; item < 20; item++)
                Assert(s.StorePlan("示例 " + item.ToString("00") + new string ('例', 32), false) == null, "many profiles " + item);
            s = AppSettings.LoadFrom(root);
            TestForm(s, true);
            Assert(Assembly.GetExecutingAssembly().GetName().Version.ToString() == "1.3.3.0", "version");
            Console.WriteLine("PASS " + n);
        }
    }
}
