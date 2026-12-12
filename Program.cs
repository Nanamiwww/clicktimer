// ClickTimer v1.3 — 程序入口、设置和命名方案
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("鼠标定时点击器")]
[assembly: AssemblyProduct("鼠标定时点击器")]
[assembly: AssemblyDescription("两次定时点击、目标窗口保护与方案管理")]
[assembly: AssemblyVersion("1.3.3.0")]
[assembly: AssemblyFileVersion("1.3.3.0")]

namespace ClickTimer
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Native.EnableDpiAwareness();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // 同一 Windows 会话中的多个副本会争用同一光标，不能同时运行。
            using (Mutex instance = new Mutex(false, @"Local\ClickTimer.SingleInstance.5049F352"))
            {
                bool acquired;
                try { acquired = instance.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired)
                {
                    MessageBox.Show("点击器已在运行。请切换到原窗口。", "鼠标定时点击器",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                try { Application.Run(new MainForm()); }
                finally { instance.ReleaseMutex(); }
            }
        }
    }

    // 一个方案只包含任务参数。主窗口置顶与停止热键为全局设置。
    internal class ClickPlan
    {
        public Point? First, Second, Away;
        public bool UseSecond, KeepPosition;
        public bool ProtectTarget = true;
        public decimal Delay = 5m, Interval = 10m;
        public int MaxLateMs = 500;

        internal void CopyFrom(ClickPlan p)
        {
            First = p.First; Second = p.Second; Away = p.Away;
            UseSecond = p.UseSecond; KeepPosition = p.KeepPosition;
            Delay = p.Delay; Interval = p.Interval;
            ProtectTarget = p.ProtectTarget; MaxLateMs = p.MaxLateMs;
        }

        internal string Check(bool named)
        {
            if (Delay < 0m || Delay > 86400m || Interval < 0.1m || Interval > 86400m ||
                Math.Round(Delay, 3) != Delay || Math.Round(Interval, 3) != Interval)
                return "请检查时间范围，最多保留三位小数。";
            if (MaxLateMs < 1 || MaxLateMs > 60000) return "超时容限应为 1 至 60000 毫秒。";
            if (named && (!First.HasValue || (UseSecond && !Second.HasValue) || (!KeepPosition && !Away.HasValue)))
                return "请先设置需要的点击位置和移开位置。";
            return null;
        }
    }

    internal sealed class AppSettings : ClickPlan
    {
        public bool TopMost;
        public int Hotkey = 9;
        public string LoadWarning { get; private set; }

        private const string CurrentName = "settings-v1.3.ini";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly string directory;
        private bool keepDamaged;
        private readonly SortedDictionary<string, ClickPlan> plans =
            new SortedDictionary<string, ClickPlan>(StringComparer.OrdinalIgnoreCase);

        public AppSettings() : this(DataDirectory()) { }
        private AppSettings(string root) { directory = root; }
        private static string DataDirectory()
        {
            string path = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return String.IsNullOrEmpty(path) ? null : Path.Combine(path, "ClickTimer");
        }

        internal IEnumerable<KeyValuePair<string, ClickPlan>> Plans { get { return plans; } }
        internal bool Has(string name) { return plans.ContainsKey(name); }

        internal static string CheckName(string name)
        {
            if (String.IsNullOrWhiteSpace(name)) return "请输入方案名称。";
            if (name.Length > 64) return "方案名称最长为 64 个字符。";
            if (name.Trim() != name) return "请去掉名称首尾的空格。";
            foreach (char c in name) if (Char.IsControl(c)) return "名称不能含控制字符。";
            try { Utf8.GetByteCount(name); }
            catch (EncoderFallbackException) { return "名称包含不完整的字符。"; }
            return null;
        }

        internal string StorePlan(string name, bool replace)
        {
            string error = CheckName(name) ?? Check(true);
            if (error != null) return error;
            ClickPlan old;
            if (plans.TryGetValue(name, out old) && !replace) return "该方案已存在。";
            ClickPlan copy = new ClickPlan();
            copy.CopyFrom(this);
            plans[name] = copy;
            error = Save();
            if (error != null)
            {
                if (old == null) plans.Remove(name);
                else plans[name] = old;
            }
            return error;
        }

        internal string RenameOrDelete(string name, string newName)
        {
            ClickPlan old;
            if (!plans.TryGetValue(name, out old)) return "该方案已不存在。";
            if (newName != null)
            {
                string error = CheckName(newName);
                if (error != null) return error;
                if (!String.Equals(name, newName, StringComparison.OrdinalIgnoreCase) && Has(newName))
                    return "已有同名方案，请换个名称。";
            }
            plans.Remove(name);
            if (newName != null) plans.Add(newName, old);
            string problem = Save();
            if (problem != null)
            {
                if (newName != null) plans.Remove(newName);
                plans.Add(name, old);
            }
            return problem;
        }

        internal void ApplyPlan(string name) { CopyFrom(plans[name]); }

        public static AppSettings Load() { return LoadFrom(DataDirectory()); }

        internal static AppSettings LoadFrom(string root)
        {
            AppSettings result = new AppSettings(root);
            if (String.IsNullOrEmpty(root))
            {
                result.LoadWarning = "无法定位用户配置目录，设置暂时无法保存。";
                return result;
            }

            string file = Path.Combine(root, CurrentName);
            string legacy = Path.Combine(root, "settings.ini");
            bool hasCurrent = File.Exists(file);
            bool hasBackup = File.Exists(file + ".bak");
            if (!hasCurrent && !hasBackup && !File.Exists(legacy)) return result;
            try
            {
                if (hasCurrent || !hasBackup)
                {
                    result.ReadFile(hasCurrent ? file : legacy, !hasCurrent);
                    return result;
                }
            }
            catch (Exception)
            {
                // 不采用部分解析的值，防止不同版本混合后改变点击目标。
                result = new AppSettings(root);
            }
            if (hasBackup)
            {
                try
                {
                    result.ReadFile(file + ".bak", false);
                    result.LoadWarning = "上次设置不可读，已恢复上一份备份。请核对坐标和时间。";
                    result.keepDamaged = hasCurrent;
                    return result;
                }
                catch (Exception) { result = new AppSettings(root); }
            }
            result.keepDamaged = hasCurrent;
            result.LoadWarning = "无法读取原设置，已使用默认值。请重新核对点击位置和时间。";
            return result;
        }

        private void ReadFile(string path, bool legacy)
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.Ordinal);
            bool named = false;
            foreach (string raw in File.ReadAllLines(path, Utf8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                if (!legacy && line == "[Profile]")
                {
                    ReadBlock(values, false, named);
                    named = true;
                    values.Clear();
                    continue;
                }
                int i = line.IndexOf('=');
                if (i < 1) throw new FormatException();
                values.Add(line.Substring(0, i).Trim(), line.Substring(i + 1).Trim());
            }
            ReadBlock(values, legacy, named);
        }

        private void ReadBlock(Dictionary<string, string> v, bool legacy, bool named)
        {
            ClickPlan p = named ? new ClickPlan() : this;
            p.First = PointValue(v, "First");
            p.Second = PointValue(v, "Second");
            p.Away = PointValue(v, "Away");
            p.UseSecond = BoolValue(v, "UseSecond", legacy, false);
            p.Delay = Seconds(v, "Delay", 5m, legacy, 0m);
            p.Interval = Seconds(v, "Interval", 10m, legacy, 0.1m);
            p.KeepPosition = BoolValue(v, "KeepPosition", legacy, false);
            p.ProtectTarget = BoolValue(v, "ProtectTarget", legacy, true);
            if (!legacy) p.MaxLateMs = Int32.Parse(v["MaxLateMs"], Inv);
            if (p.Check(named) != null) throw new FormatException();
            if (named)
            {
                string name = v["Name"];
                if (CheckName(name) != null) throw new FormatException();
                plans.Add(name, p);
                return;
            }
            TopMost = BoolValue(v, "TopMost", legacy, false);
            if (!legacy)
            {
                if (v["Version"] != "1.3") throw new FormatException();
                Hotkey = Int32.Parse(v["Hotkey"], Inv);
                if (Hotkey < 6 || Hotkey > 9) throw new FormatException();
            }
        }

        private decimal Seconds(Dictionary<string,string> v, string key, decimal fallback, bool legacy, decimal minimum)
        {
            if (legacy && !v.ContainsKey(key)) return fallback;
            decimal d = decimal.Parse(v[key], NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Inv);
            if (!legacy) return d;
            decimal value = Math.Max(minimum, Math.Min(86400m, Math.Round(d, 3, MidpointRounding.AwayFromZero)));
            if (value != d) LoadWarning = "旧版时间已按三位小数和允许范围调整，请核对。";
            return value;
        }

        private static bool BoolValue(Dictionary<string,string> v, string key, bool legacy, bool fallback)
        {
            if (legacy && !v.ContainsKey(key)) return fallback;
            string text = v[key];
            if (text == "0") return false;
            if (text == "1") return true;
            throw new FormatException();
        }

        private static Point? PointValue(Dictionary<string,string> v, string key)
        {
            string value;
            if (!v.TryGetValue(key, out value) || value.Length == 0) return null;
            string[] parts = value.Split(',');
            if (parts.Length != 2) throw new FormatException();
            return new Point(Int32.Parse(parts[0], Inv), Int32.Parse(parts[1], Inv));
        }

        private static void WritePoint(StringBuilder text, string key, Point? p)
        {
            text.Append(key).Append('=');
            if (p.HasValue) text.AppendFormat(Inv, "{0},{1}", p.Value.X, p.Value.Y);
            text.AppendLine();
        }

        private static void WritePlan(StringBuilder text, ClickPlan p)
        {
            WritePoint(text, "First", p.First);
            WritePoint(text, "Second", p.Second);
            WritePoint(text, "Away", p.Away);
            text.AppendLine("UseSecond=" + (p.UseSecond ? "1" : "0"));
            text.AppendLine("KeepPosition=" + (p.KeepPosition ? "1" : "0"));
            text.AppendLine("ProtectTarget=" + (p.ProtectTarget ? "1" : "0"));
            text.AppendLine("Delay=" + p.Delay.ToString("0.000", Inv));
            text.AppendLine("Interval=" + p.Interval.ToString("0.000", Inv));
            text.AppendLine("MaxLateMs=" + p.MaxLateMs.ToString(Inv));
        }

        public string Save()
        {
            if (String.IsNullOrEmpty(directory)) return "无法定位用户配置目录。";
            if (Hotkey < 6 || Hotkey > 9) return "停止快捷键应为 F6 至 F9。";
            string error = Check(false);
            if (error != null) return error;
            string temp = null;
            bool created = false;
            try
            {
                StringBuilder text = new StringBuilder();
                text.AppendLine("Version=1.3");
                text.AppendLine("TopMost=" + (TopMost ? "1" : "0"));
                text.AppendLine("Hotkey=" + Hotkey.ToString(Inv));
                WritePlan(text, this);
                foreach (KeyValuePair<string, ClickPlan> item in plans)
                {
                    text.AppendLine().AppendLine("[Profile]").Append("Name=").AppendLine(item.Key);
                    WritePlan(text, item.Value);
                }

                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, CurrentName);
                temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                byte[] data = Utf8.GetBytes(text.ToString());
                using (FileStream f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    f.Write(data, 0, data.Length);
                    f.Flush(true);
                }
                // 同目录原子替换。损坏的文件另行保留，不顶掉上一份可用备份。
                if (File.Exists(path))
                {
                    string backup = keepDamaged ? path + ".damaged-" + Guid.NewGuid().ToString("N") : path + ".bak";
                    File.Replace(temp, path, backup);
                }
                else File.Move(temp, path);
                temp = null;
                keepDamaged = false;
                return null;
            }
            catch (Exception ex) { return "设置保存失败。" + ex.Message; }
            finally
            {
                if (created && temp != null) try { File.Delete(temp); } catch (Exception) { }
            }
        }
    }
}
