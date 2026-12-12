using System;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using Timer = System.Windows.Forms.Timer;

namespace ClickTimer
{
    internal sealed class BoundTarget
    {
        internal readonly string Name;
        internal readonly Func<Point, string> Check;
        internal BoundTarget(string name, Func<Point, string> check)
        {
            Name = name;
            Check = check;
        }

        internal static BoundTarget From(TargetWindow target)
        {
            return target == null ? null : new BoundTarget(target.Label, target.Check);
        }
    }

    // Operating-system interactions kept at one boundary so form logic can run with a test mouse.
    internal class DesktopActions
    {
        public virtual IMouse Mouse()
        {
            return new WinMouse();
        }

        public virtual bool Register(IntPtr window, int id, int f)
        {
            return Native.RegisterHotKey(window, id, Native.MOD_NOREPEAT, (uint)(0x6F + f));
        }

        public virtual void Unregister(IntPtr window, int id)
        {
            Native.UnregisterHotKey(window, id);
        }

        public virtual BoundTarget Target(Point point)
        {
            return BoundTarget.From(TargetWindow.Capture(point));
        }

        public virtual string SelfCheck(Point point)
        {
            return Native.CheckNotSelf(point);
        }

        public virtual bool Release()
        {
            return Native.PrimaryButton(false);
        }

        public virtual bool Confirm(Form owner, string text, string caption)
        {
            return MessageBox.Show(owner, text, caption, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }
    }

    internal sealed partial class MainForm : Form
    {
        const string BaseTitle = "鼠标定时点击器";
        const int HotId = 0x4C31;
        readonly DesktopActions desktop;
        readonly AppSettings settings;
        readonly Timer pulse = new Timer
        {
            Interval = 50
        };
        readonly BoundTarget[] binding = new BoundTarget[2];
        volatile ClickEngine engine;
        ClickJob job;
        PickSession pickSession;
        bool filling, picking, preparing, registered, blocked, heldPending, stopping, restoring, quitAfter, confirming, subscribed;
        FormWindowState priorState;
        int generation;
        string spareX = "", spareY = "", stopReason = "";
        bool Busy
        {
            get
            {
                return engine != null || heldPending || picking || preparing;
            }
        }

        string KeyName
        {
            get
            {
                return "F" + settings.Hotkey;
            }
        }

        public MainForm() : this(AppSettings.Load(), new DesktopActions())
        {
        }

        internal MainForm(AppSettings config, DesktopActions host)
        {
            settings = config;
            desktop = host;
            filling = true;
            BuildUi();
            pulse.Tick += delegate
            {
                RefreshStatus();
            };
            LoadFields();
            if (!string.IsNullOrEmpty(settings.LoadWarning))
                Warn(settings.LoadWarning);
        }

        void Subscribe()
        {
            if (subscribed)
                return;
            try
            {
                SystemEvents.SessionSwitch += SessionChanged;
                subscribed = true;
            }
            catch (Exception)
            {
                Log("无法监听会话锁定。每次点击前仍会核验目标。");
            }
        }

        void SessionChanged(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.ConsoleDisconnect || e.Reason == SessionSwitchReason.RemoteDisconnect || e.Reason == SessionSwitchReason.SessionLogoff)
            {
                var running = engine;
                if (running != null)
                    running.Stop();
                Post(delegate
                {
                    Interrupt("Windows 会话已锁定或断开。");
                });
            }
        }

        void LoadFields()
        {
            filling = true;
            binding[0] = binding[1] = null;
            rows[0].Value = settings.First;
            rows[1].Value = settings.Second;
            rows[2].Value = settings.Away;
            spareX = rows[1].X.Edit.Text;
            spareY = rows[1].Y.Edit.Text;
            same.Checked = !settings.UseSecond;
            if (same.Checked)
                Mirror();
            times[0].Edit.Text = settings.Delay.ToString("0.000", CultureInfo.InvariantCulture);
            times[1].Edit.Text = settings.Interval.ToString("0.000", CultureInfo.InvariantCulture);
            TopMost = pin.SelectedStyle = settings.TopMost;
            pin.Invalidate();
            filling = false;
            Edited();
        }

        static Point? SparePoint(string sx, string sy)
        {
            int x, y;
            if (int.TryParse(sx, out x) && int.TryParse(sy, out y))
                return new Point(x, y);
            return null;
        }

        void ReadFields()
        {
            settings.First = rows[0].Value;
            settings.Second = same.Checked ? SparePoint(spareX, spareY) : rows[1].Value;
            settings.UseSecond = !same.Checked;
            settings.Away = rows[2].Value;
            settings.TopMost = TopMost;
            int n;
            if (times[0].TryMs(out n))
                settings.Delay = n / 1000m;
            if (times[1].TryMs(out n))
                settings.Interval = n / 1000m;
        }

        void Save()
        {
            ReadFields();
            string problem = settings.Save();
            if (problem != null)
                Warn(problem);
        }

        void Mirror()
        {
            rows[1].X.Edit.Text = rows[0].X.Edit.Text;
            rows[1].Y.Edit.Text = rows[0].Y.Edit.Text;
        }

        void OnSameChanged()
        {
            if (filling || Busy)
                return;
            filling = true;
            if (same.Checked)
            {
                spareX = rows[1].X.Edit.Text;
                spareY = rows[1].Y.Edit.Text;
                Mirror();
            }
            else
            {
                rows[1].X.Edit.Text = spareX;
                rows[1].Y.Edit.Text = spareY;
            }

            filling = false;
            Edited();
        }

        void CoordinateChanged(int i)
        {
            if (filling || Busy)
                return;
            if (i < 2)
                binding[i] = null;
            if (i == 0 && same.Checked)
            {
                filling = true;
                Mirror();
                filling = false;
            }

            Edited();
        }

        static bool OnScreen(Point? value)
        {
            if (value == null)
                return false;
            foreach (Screen screen in Screen.AllScreens)
                if (screen.Bounds.Contains(value.Value))
                    return true;
            return false;
        }

        static string Pos(Point p)
        {
            return "(" + p.X + ", " + p.Y + ")";
        }

        static string Seconds(int n)
        {
            return (n / 1000m).ToString("0.###", CultureInfo.InvariantCulture);
        }

        static string Duration(int ms)
        {
            if (ms < 60000)
                return Seconds(ms) + " 秒";
            string h = ms >= 3600000 ? ms / 3600000 + " 小时 " : "";
            string m = ms % 3600000 >= 60000 ? ms % 3600000 / 60000 + " 分 " : "";
            return (h + m + (ms % 60000 == 0 ? "" : Seconds(ms % 60000) + " 秒")).Trim();
        }

        bool ValidateJob(out string title, out string info, out bool problem)
        {
            title = "就绪";
            info = "";
            problem = false;
            foreach (var r in rows)
                r.X.Invalid = r.Y.Invalid = false;
            foreach (var t in times)
                t.Invalid = false;
            for (int i = 0; i < 3; i++)
            {
                if ((i == 1 && same.Checked) || (i == 2 && settings.KeepPosition))
                    continue;
                var r = rows[i];
                Point? p = r.Value;
                if (!OnScreen(p))
                {
                    bool missing = r.X.Edit.Text.Trim() == "" && r.Y.Edit.Text.Trim() == "";
                    title = (missing ? "请设置" : "请检查") + (i == 0 && same.Checked ? "点击位置" : r.Name);
                    problem = !missing;
                    r.X.Invalid = r.Y.Invalid = problem;
                    info = missing ? "用「拾取」选点，或直接输入坐标。" : p.HasValue ? "该位置不在当前屏幕上，请重新拾取。" : "X 和 Y 坐标都必须为整数。";
                    return false;
                }
            }

            if (!settings.KeepPosition && rows[2].Value == rows[1].Value)
            {
                rows[2].X.Invalid = rows[2].Y.Invalid = problem = true;
                title = "移开位置与第二次点击重合";
                info = "请更换位置，或在更多设置中选择「完成后保持原位」。";
                return false;
            }

            int delay, interval;
            if (!times[0].TryMs(out delay) || !times[1].TryMs(out interval))
            {
                int temp;
                int i = times[0].TryMs(out temp) ? 1 : 0;
                problem = times[i].Invalid = true;
                title = i == 0 ? "请检查首次延迟" : "请检查两次点击间隔";
                info = "请输入 " + (i == 0 ? "0" : "0.100") + " 至 86400 秒，最多保留三位小数。";
                return false;
            }

            info = delay == 0 ? "立即首次点击，再等 " + Duration(interval) + " 点击第二次。" : delay + interval < 60000 ? "第 " + Seconds(delay) + " 秒和第 " + Seconds(delay + interval) + " 秒各点击一次。" : Duration(delay) + "后首次点击，再等 " + Duration(interval) + " 点击第二次。";
            if (!settings.ProtectTarget)
                info += " 目标窗口保护已关闭。";
            return true;
        }

        void Edited()
        {
            if (filling || Busy || building)
                return;
            string title, info;
            bool problem;
            bool ok = ValidateJob(out title, out info, out problem);
            EnableControls();
            if (blocked)
            {
                run.Enabled = true;
                run.Change("更换快捷键", "", "main");
                Status(KeyName + " 不可用", "无法注册停止快捷键，请更换按键后再开始。", true, "");
            }
            else
            {
                run.Change("开始执行", "play", "main");
                run.Enabled = ok;
                Status(title, info, problem, "");
            }
        }

        void EnableControls()
        {
            bool idle = !Busy;
            same.Enabled = idle;
            all.Enabled = idle;
            for (int i = 0; i < 3; i++)
            {
                bool omit = (i == 2 && settings.KeepPosition);
                rows[i].Lock(!idle || omit || (i == 1 && same.Checked));
                rows[i].Preview.Enabled = idle && !omit;
            }

            SyncPointRows();
            rows[2].Caption.Text = settings.KeepPosition ? "保持原位" : "移开位置";
            times[0].Enabled = times[1].Enabled = idle;
            manage.Enabled = idle;
            hotkey.Enabled = idle;
            more.Enabled = idle;
            pin.Enabled = minimize.Enabled = !heldPending;
            history.Enabled = !heldPending;
            hotkey.Change(blocked ? KeyName + " 不可用" : "停止键    " + KeyName, "", "plain");
            hotkey.AccessibleName = hotkey.Text + "，选择其它按键";
            run.Visible = !heldPending;
            if (!idle && !heldPending)
            {
                run.Change("停止", "stop", "stop");
                run.Enabled = !stopping;
            }
        }

        void PreviewAll()
        {
            if (Busy)
                return;
            Point? a = rows[0].Value, b = rows[1].Value, c = settings.KeepPosition ? null : rows[2].Value;
            if (!OnScreen(a) || !OnScreen(b) || (!settings.KeepPosition && !OnScreen(c)))
            {
                Warn("请先为所有需要的位置设置有效的屏幕坐标。");
                return;
            }

            ShowPoints(a, b, c);
        }

        void ShowPoints(Point? a, Point? b, Point? c)
        {
            try
            {
                MarkerForm.FlashAll(a, b, c, ScaleFactor);
            }
            catch (Exception ex)
            {
                Warn("位置预览失败。" + ex.Message);
            }
        }

        void PreviewPoint(int i)
        {
            if (Busy)
                return;
            Point? p = rows[i].Value;
            if (!OnScreen(p))
            {
                Warn("请先设置有效的" + rows[i].Name + "坐标。");
                return;
            }

            ShowPoints(i == 0 ? p : null, i == 1 ? p : null, i == 2 ? p : null);
        }

        void After(int ms, Action action)
        {
            var t = new Timer
            {
                Interval = ms
            };
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                if (!IsDisposed && !Disposing)
                    action();
            };
            t.Start();
        }

        void BeginPick(int i)
        {
            if (Busy || closeAccepted)
                return;
            CancelWindowMotion();
            FinishSlide();
            MarkerForm.ClearAll();
            picking = true;
            var row = rows[i];
            Point home = Location;
            bool wasMax = WindowState == FormWindowState.Maximized;
            Enabled = false;
            Action back = delegate
            {
                if (!picking)
                    return;
                picking = false;
                pickSession = null;
                if (wasMax)
                    WindowState = FormWindowState.Maximized;
                else
                    Location = home;
                Enabled = true;
                Activate();
            };
            try
            {
                var session = PickSession.Begin(row.Name, Theme.Blue, Cursor.Position, delegate (Point? p, TargetWindow target)
                {
                    back();
                    if (p == null || IsDisposed)
                        return;
                    if (i < 2 && settings.ProtectTarget && target == null)
                    {
                        Warn("选点期间目标被遮挡或变化，请重新拾取。");
                        return;
                    }

                    filling = true;
                    row.Value = p;
                    if (i == 0 && same.Checked)
                        Mirror();
                    filling = false;
                    if (i < 2)
                        binding[i] = BoundTarget.From(target);
                    Edited();
                    Save();
                    Log("已设置" + row.Name + " " + Pos(p.Value));
                    PreviewPoint(i);
                });
                pickSession = session;
                if (wasMax)
                    WindowState = FormWindowState.Minimized;
                else
                {
                    var vs = SystemInformation.VirtualScreen;
                    Location = new Point(vs.Left - Width - 200, vs.Top - Height - 200);
                }

                After(150, delegate
                {
                    if (session.IsFinished)
                        return;
                    try
                    {
                        session.Arm();
                    }
                    catch (Exception ex)
                    {
                        session.Cancel();
                        Warn("无法定格画面。" + ex.Message);
                    }
                });
            }
            catch (Exception ex)
            {
                if (pickSession != null)
                    pickSession.Cancel();
                back();
                Warn("拾取失败。" + ex.Message);
            }
        }

        void ManageProfiles()
        {
            if (Busy)
                return;
            string name, info;
            bool bad;
            bool valid = ValidateJob(out name, out info, out bad);
            ReadFields();
            string loaded = Profiles.Manage(this, settings, valid);
            if (loaded != null)
            {
                LoadFields();
                Log("已载入方案「" + loaded + "」。");
            }
        }

        void TogglePin()
        {
            TopMost = !TopMost;
            pin.SelectedStyle = TopMost;
            pin.Invalidate();
            pin.AccessibleName = TopMost ? "取消置顶" : "窗口置顶";
            tips.SetToolTip(pin, pin.AccessibleName);
            settings.TopMost = TopMost;
        }

        ContextMenuStrip popup;
        void OpenMenu()
        {
            ShowOptions(false);
        }

        void OpenKeys()
        {
            ShowOptions(true);
        }

        void ShowOptions(bool keysOnly)
        {
            if (Busy)
                return;
            if (popup != null)
                popup.Dispose();
            popup = new ContextMenuStrip
            {
                ShowImageMargin = false,
                ShowCheckMargin = true,
                Font = fonts.Caption
            };
            ToolStripItemCollection keyItems = popup.Items;
            if (!keysOnly)
            {
                popup.Items.Add("方案管理…", null, delegate
                {
                    ManageProfiles();
                });
                var k = new ToolStripMenuItem("停止快捷键");
                popup.Items.Add(k);
                keyItems = k.DropDownItems;
                var keep = new ToolStripMenuItem("完成后保持原位")
                {
                    Checked = settings.KeepPosition
                };
                keep.Click += delegate
                {
                    settings.KeepPosition = !settings.KeepPosition;
                    Edited();
                    Save();
                };
                popup.Items.Add(keep);
                var protect = new ToolStripMenuItem("目标窗口保护")
                {
                    Checked = settings.ProtectTarget
                };
                protect.Click += delegate
                {
                    if (settings.ProtectTarget && !desktop.Confirm(this, "关闭保护后，其他窗口盖住坐标时可能发生误点。仍要关闭保护吗？", "目标窗口保护"))
                        return;
                    settings.ProtectTarget = !settings.ProtectTarget;
                    binding[0] = binding[1] = null;
                    Edited();
                    Save();
                };
                popup.Items.Add(protect);
                var late = new ToolStripMenuItem("允许迟到 " + settings.MaxLateMs + " 毫秒");
                popup.Items.Add(late);
                foreach (int n in new[]
                {
                    50,
                    100,
                    250,
                    500,
                    1000,
                    2000
                }

                )
                {
                    int value = n;
                    var item = new ToolStripMenuItem(n + " 毫秒")
                    {
                        Checked = n == settings.MaxLateMs
                    };
                    item.Click += delegate
                    {
                        settings.MaxLateMs = value;
                        Edited();
                        Save();
                    };
                    late.DropDownItems.Add(item);
                }

                popup.Items.Add(new ToolStripSeparator());
                popup.Items.Add("键盘操作", null, delegate
                {
                    MessageBox.Show(this, "停止计时     " + KeyName + "（运行时全局生效）\r\n方案管理     Ctrl + P\r\n全部预览     Ctrl + Shift + P\r\n更多设置     Alt + M\r\n\r\n拾取时方向键微调，Enter 确认，Esc 或右键取消。\r\n时间框按 ↑ 或 ↓ 调整 0.1 秒，按住 Shift 调整 1 秒，按住 Ctrl 微调 1 毫秒。\r\n\r\n主键释放失败时请勿移动鼠标。在本窗口按 Ctrl + Enter 尝试原地松开，可能完成本次点击。", "键盘操作");
                });
                popup.Items.Add("关于…", null, delegate
                {
                    MessageBox.Show(this, "ClickTimer    v1.3.3\r\n\r\n按顺序发出两次点击，随后移开鼠标或保持原位。\r\n窗口保护无法识别同一窗口内的按钮或网页内容变化。点击已发出也不代表目标已处理输入。", "关于鼠标定时点击器");
                });
            }

            for (int i = 6; i <= 9; i++)
            {
                int f = i;
                var item = new ToolStripMenuItem("F" + i)
                {
                    Checked = i == settings.Hotkey && !blocked
                };
                item.Click += delegate
                {
                    settings.Hotkey = f;
                    blocked = !RegisterKey();
                    UnregisterKey();
                    Edited();
                    Save();
                    Log(blocked ? KeyName + " 当前不可用。" : "停止快捷键已改为 " + KeyName + "。");
                };
                keyItems.Add(item);
            }

            if (keysOnly)
                popup.Show(hotkey, new Point(hotkey.Width, 0), ToolStripDropDownDirection.AboveLeft);
            else
                popup.Show(more, new Point(more.Width, more.Height), ToolStripDropDownDirection.BelowLeft);
        }

        bool RegisterKey()
        {
            if (registered)
                return true;
            try
            {
                registered = desktop.Register(Handle, HotId, settings.Hotkey);
            }
            catch (Exception)
            {
                registered = false;
            }

            return registered;
        }

        void UnregisterKey()
        {
            if (registered && IsHandleCreated)
                desktop.Unregister(Handle, HotId);
            registered = false;
        }

        void MainAction()
        {
            if (heldPending || picking || stopping || confirming)
                return;
            if (preparing)
            {
                CancelPreparation();
                return;
            }

            if (engine != null)
            {
                if (engine.IsPaused)
                    ContinueRun();
                else
                    StopRun("");
                return;
            }

            if (blocked)
            {
                OpenKeys();
                return;
            }

            StartRun();
        }

        void StartRun()
        {
            if (Busy || closeAccepted)
                return;
            CancelWindowMotion();
            FinishSlide();
            Edited();
            if (!run.Enabled || blocked)
                return;
            if (!RegisterKey())
            {
                blocked = true;
                Edited();
                Log(KeyName + " 无法注册，未启动任务。");
                return;
            }

            try
            {
                MarkerForm.ClearAll();
                ReadFields();
                string problem = settings.Save();
                if (problem != null)
                    Log("此次设置未保存。" + problem);
                job = new ClickJob
                {
                    First = settings.First.Value,
                    Second = same.Checked ? settings.First.Value : settings.Second.Value,
                    Away = settings.Away.GetValueOrDefault(),
                    DelaySeconds = (double)settings.Delay,
                    IntervalSeconds = (double)settings.Interval,
                    KeepPosition = settings.KeepPosition,
                    MaxLateMs = settings.MaxLateMs
                };
                preparing = true;
                stopping = false;
                stopReason = "";
                quitAfter = false;
                int ticket = ++generation;
                EnableControls();
                Status("正在核对目标", "核对后开始计时。按 " + KeyName + " 可取消。", false, "");
                if (CoversTarget())
                    MinimizeForRun(delegate
                    {
                        CheckStart(ticket);
                    });
                else
                    CheckStart(ticket);
            }
            catch (Exception ex)
            {
                AbortStart(ex.Message);
            }
        }

        bool CoversTarget()
        {
            return WindowState != FormWindowState.Minimized && (Bounds.Contains(job.First) || Bounds.Contains(job.Second));
        }

        void MinimizeForRun(Action next)
        {
            priorState = WindowState;
            restoring = true;
            WindowState = FormWindowState.Minimized;
            After(165, next);
        }

        void RestoreOwnWindow()
        {
            if (!restoring)
                return;
            restoring = false;
            if (WindowState == FormWindowState.Minimized)
            {
                if (priorState == FormWindowState.Maximized)
                    WindowState = FormWindowState.Maximized;
                else if (Visible)
                    Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
                else
                    WindowState = FormWindowState.Normal;
            }
        }

        void CheckStart(int ticket)
        {
            if (ticket != generation || !preparing)
                return;
            try
            {
                if (settings.ProtectTarget)
                {
                    bool ask = binding[0] == null || (!same.Checked && binding[1] == null);
                    var a = binding[0] ?? desktop.Target(job.First);
                    var b = same.Checked ? a : (binding[1] ?? desktop.Target(job.Second));
                    if (a == null || b == null)
                    {
                        AbortStart("无法确认" + (a == null ? "第一次" : "第二次") + "点击的目标窗口，请重新拾取。");
                        return;
                    }

                    string bad = a.Check(job.First) ?? b.Check(job.Second);
                    if (!String.IsNullOrEmpty(bad))
                    {
                        AbortStart(bad);
                        return;
                    }

                    if (ask)
                    {
                        RestoreOwnWindow();
                        string text = "请确认以下位置当前对应的窗口。\r\n\r\n第一次  " + Pos(job.First) + "    " + a.Name + "\r\n第二次  " + Pos(job.Second) + "    " + b.Name + "\r\n\r\n确认后开始倒计时。请先检查窗口内的按钮或页面是否正确。";
                        bool yes = desktop.Confirm(this, text, "确认点击目标");
                        if (ticket != generation || !preparing)
                            return;
                        if (!yes)
                        {
                            CancelPreparation();
                            return;
                        }

                        binding[0] = a;
                        if (!same.Checked)
                            binding[1] = b;
                    }

                    job.CheckTarget = delegate (int index, Point p)
                    {
                        return (index == 1 ? a : b).Check(p);
                    };
                }
                else
                    job.CheckTarget = delegate (int index, Point p)
                    {
                        return desktop.SelfCheck(p);
                    };
                if (CoversTarget())
                    MinimizeForRun(delegate
                    {
                        Launch(ticket);
                    });
                else
                    Launch(ticket);
            }
            catch (Exception ex)
            {
                AbortStart(ex.Message);
            }
        }

        void Launch(int ticket)
        {
            if (ticket != generation || !preparing)
                return;
            try
            {
                string why = job.CheckTarget(1, job.First) ?? job.CheckTarget(2, job.Second);
                if (!string.IsNullOrEmpty(why))
                {
                    AbortStart(why);
                    return;
                }

                ClickEngine worker = new ClickEngine(job, desktop.Mouse());
                worker.Log += delegate (DateTime stamp, string text)
                {
                    Post(delegate
                    {
                        Log(stamp, text);
                    });
                };
                worker.Finished += delegate (RunResult r)
                {
                    Post(delegate
                    {
                        if (engine == worker)
                            Finish(r);
                    });
                };
                Log("开始。首次延迟 " + times[0].Edit.Text + " 秒，间隔 " + times[1].Edit.Text + " 秒。" + Pos(job.First) + " → " + Pos(job.Second) + (job.KeepPosition ? "，保持原位。" : "，移至 " + Pos(job.Away) + "。"));
                engine = worker;
                preparing = false;
                worker.Start();
                pulse.Start();
                RefreshStatus();
            }
            catch (Exception ex)
            {
                AbortStart(ex.Message);
            }
        }

        void AbortStart(string reason)
        {
            if (engine != null)
            {
                engine.Stop();
                engine = null;
            }

            pulse.Stop();
            preparing = false;
            generation++;
            UnregisterKey();
            RestoreOwnWindow();
            Edited();
            Warn(reason);
        }

        void CancelPreparation()
        {
            if (!preparing)
                return;
            generation++;
            preparing = false;
            UnregisterKey();
            RestoreOwnWindow();
            Edited();
            Status("已取消", "没有发出点击。", false, "");
            Log("已取消，未启动计时。");
        }

        void StopRun(string why)
        {
            if (preparing)
            {
                CancelPreparation();
                return;
            }

            ClickEngine worker = engine;
            if (worker == null)
                return;
            if (why.Length > 0)
                stopReason = why;
            generation++;
            stopping = true;
            worker.Stop();
            run.Enabled = false;
            Status("正在停止", "正在确认主键状态。", false, "");
        }

        void Interrupt(string reason)
        {
            if (picking && pickSession != null)
                pickSession.Cancel();
            if (engine != null || preparing)
                StopRun(reason);
        }

        void ContinueRun()
        {
            var worker = engine;
            if (worker == null || !worker.IsPaused || stopping)
                return;
            int ticket = ++generation;
            Action resume = delegate
            {
                if (engine != worker || stopping || ticket != generation || confirming || !worker.IsPaused)
                    return;
                worker.Resume();
                run.Change("停止", "stop", "stop");
                run.Enabled = true;
                RefreshStatus();
                Log("继续剩余倒计时。");
            };
            if (CoversTarget())
            {
                run.Enabled = false;
                MinimizeForRun(resume);
            }
            else
                resume();
        }

        void CloseAfterRelease(ClickEngine worker, int ticket, int attempts)
        {
            if (ticket != generation || engine != worker || !worker.IsPaused || stopping)
                return;
            if (!worker.ButtonIsDown)
            {
                Close();
                return;
            }

            if (attempts == 0)
            {
                StopRun("等待鼠标松开超时，已取消后续任务。");
                return;
            }

            After(40, delegate
            {
                CloseAfterRelease(worker, ticket, attempts - 1);
            });
        }

        static string FormatClock(double seconds)
        {
            long tenths = (long)Math.Ceiling(Math.Max(0, seconds) * 10.0);
            return (tenths >= 36000 ? tenths / 36000 + ":" : "") + (tenths / 600 % 60).ToString("00") + ":" + (tenths / 10 % 60).ToString("00") + "." + (tenths % 10);
        }

        void RefreshStatus()
        {
            if (engine == null || stopping)
                return;
            Phase phase;
            double remain;
            int clicks;
            engine.GetStatus(out phase, out remain, out clicks);
            if (phase != Phase.WaitFirst && phase != Phase.WaitSecond)
                return;
            if (engine.IsPaused)
            {
                run.Change("继续", "play", "main");
                Status("已暂停", "选择继续可恢复倒计时，按 " + KeyName + " 可结束任务。", false, FormatClock(remain));
                return;
            }

            if (clicks >= 2)
            {
                Status("两次输入已发出", "正在完成任务。", false, "");
                return;
            }

            bool first = phase == Phase.WaitFirst;
            string cd = FormatClock(remain);
            string phaseName = first ? "等待第 1 次点击" : "等待第 2 次点击";
            string caption = cd + "   " + phaseName + "  -  " + BaseTitle;
            if (Text != caption)
            {
                Text = caption;
                Invalidate(new Rectangle(0, 0, Width, Z(42)));
            }

            if (engine.ButtonIsDown)
                phaseName = first ? "第 1 次已按下" : "第 2 次已按下";
            Status(phaseName, (first ? "点击位置 " : "第一次输入已发出，下一位置 ") + Pos(first ? job.First : job.Second), false, cd);
        }

        void Finish(RunResult result)
        {
            pulse.Stop();
            generation++;
            engine = null;
            stopping = false;
            preparing = false;
            heldPending = result.ButtonMayBeHeld;
            Text = BaseTitle;
            Invalidate();
            string title, detail;
            int level;
            result.Describe(out title, out detail, out level);
            if (result.Phase == Phase.Failed && !string.IsNullOrEmpty(result.Error))
                detail = result.ClickSummary() + "。" + result.Error;
            else if (result.Phase == Phase.Stopped && stopReason != "")
                detail = stopReason + detail;
            Log(title + "。" + detail);
            RestoreOwnWindow();
            if (heldPending)
            {
                quitAfter = false;
                EnableControls();
                if (WindowState == FormWindowState.Minimized)
                    WindowState = FormWindowState.Normal;
                string hint = (registered ? "按 " + KeyName + " 或在本窗口按 Ctrl + Enter" : "在本窗口按 Ctrl + Enter") + " 原地松开，可能完成本次点击。";
                Status("鼠标主键可能未松开，请勿移动鼠标", hint, true, "");
                Log(hint);
            }
            else
            {
                UnregisterKey();
                Edited();
                if (result.Phase == Phase.Done)
                    run.Change("再次执行", "play", "main");
                Status(title, detail, result.Phase == Phase.Failed || level == 1, "");
                if (quitAfter)
                {
                    quitAfter = false;
                    Post(Close);
                }
            }
        }

        bool TryRelease()
        {
            if (!heldPending)
                return true;
            for (int i = 0; i < 3; i++)
            {
                bool released = false;
                try
                {
                    released = desktop.Release();
                }
                catch (Exception)
                {
                }

                if (released)
                {
                    heldPending = false;
                    UnregisterKey();
                    Edited();
                    Status("已尝试原地松开", "已发出抬起输入，后续点击已取消。", false, "");
                    Log(detailText);
                    return true;
                }

                if (i < 2)
                    Thread.Sleep(20);
            }

            Status("仍未能发出抬起输入", "请勿移动鼠标。可在本窗口按 Ctrl + Enter 重试，松开可能完成本次点击。", true, "");
            Log(phaseText);
            return false;
        }

        void Log(string text)
        {
            Log(DateTime.Now, text);
        }

        void Log(DateTime when, string text)
        {
            if (txtLog.TextLength > 60000)
                txtLog.Clear();
            txtLog.AppendText(when.ToString("HH:mm:ss.fff") + "   " + text + Environment.NewLine);
            txtLog.SelectionStart = txtLog.TextLength;
            txtLog.ScrollToCaret();
        }

        void Warn(string message)
        {
            Status("请检查", message, true, "");
            Log(message);
        }

        void Post(Action a)
        {
            try
            {
                if (!IsDisposed && IsHandleCreated)
                    BeginInvoke(a);
            }
            catch (InvalidOperationException)
            {
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // WinForms can dispatch Enter as a dialog action without OnKeyDown.
            // A held key must not trigger "again" when the running task finishes.
            if (msg.Msg == 0x0100 && (keyData & Keys.KeyCode) == Keys.Enter &&
                (msg.LParam.ToInt64() & 0x40000000L) != 0)
                return true;

            if (heldPending && keyData == (Keys.Control | Keys.Enter))
            {
                TryRelease();
                return true;
            }

            if (!Busy)
            {
                if (keyData == (Keys.Control | Keys.P))
                {
                    ManageProfiles();
                    return true;
                }

                if (keyData == (Keys.Control | Keys.Shift | Keys.P))
                {
                    PreviewAll();
                    return true;
                }

                if (keyData == (Keys.Alt | Keys.M))
                {
                    OpenMenu();
                    return true;
                }
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0005) // WM_SIZE also covers a restore not sent via SC_RESTORE
            {
                if (m.WParam == new IntPtr(1))
                    WindowMinimized();
                base.WndProc(ref m);
                if (m.WParam == IntPtr.Zero || m.WParam == new IntPtr(2))
                    WindowRestored();
                return;
            }
            if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt64() == HotId && registered)
            {
                if (heldPending)
                    TryRelease();
                else
                    StopRun("");
                m.Result = IntPtr.Zero;
                return;
            }

            if (m.Msg == 0x0218 && m.WParam.ToInt64() == 4)
                Interrupt("系统即将挂起。");
            if (m.Msg == 0x007E)
                Interrupt("显示器布局已变化。");
            if (!FrameMessage(ref m))
                base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            bool user = e.CloseReason == CloseReason.UserClosing;
            if (closeAccepted)
            {
                // Only the final timer tick re-enters Close. System shutdown never waits.
                e.Cancel = user && effect == WindowEffect.Close;
                return;
            }
            if (confirming)
            {
                e.Cancel = true;
                return;
            }

            if (picking)
            {
                if (pickSession != null)
                    pickSession.Cancel();
                if (user)
                {
                    e.Cancel = true;
                    return;
                }
            }

            if (preparing)
                CancelPreparation();
            ClickEngine worker = engine;
            if (worker != null && user)
            {
                e.Cancel = true;
                generation++;
                if (!stopping && worker.Pause())
                {
                    RestoreOwnWindow();
                    run.Enabled = true;
                    Text = "已暂停  -  " + BaseTitle;
                    Log("退出确认前暂停倒计时。");
                    RefreshStatus();
                    confirming = true;
                    bool yes = false;
                    try
                    {
                        // Never put a dialog under the pointer before the outstanding release finishes.
                        if (worker.ButtonIsDown)
                        {
                            int ticket = generation;
                            After(60, delegate
                            {
                                CloseAfterRelease(worker, ticket, 25);
                            });
                            return;
                        }

                        yes = desktop.Confirm(this, "倒计时已暂停。确定停止并退出吗？\r\n选择“否”后需手动点击「继续」。", "停止并退出");
                    }
                    finally
                    {
                        confirming = false;
                    }

                    if (!yes)
                        return;
                }

                if (heldPending)
                    return;
                if (engine == worker)
                {
                    quitAfter = true;
                    StopRun("");
                }
                else
                    Post(Close);
                return;
            }

            if (worker != null)
            {
                worker.Stop();
                worker.Join(2000);
                if (worker.ButtonIsDown)
                    heldPending = true;
            }

            if (heldPending && !TryRelease() && user)
            {
                if (!desktop.Confirm(this, "系统未接受松开输入。关闭后将无法再用此程序恢复，确定退出吗？", "主键状态未确认"))
                {
                    e.Cancel = true;
                    return;
                }
            }

            UnregisterKey();
            MarkerForm.ClearAll();
            Save();
            base.OnFormClosing(e);
            FadeAcceptedClose(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (subscribed)
                {
                    SystemEvents.SessionSwitch -= SessionChanged;
                    subscribed = false;
                }

                if (engine != null)
                    engine.Stop();
                UnregisterKey();
                fade.Dispose();
                slide.Dispose();
                pulse.Dispose();
                tips.Dispose();
                if (popup != null)
                    popup.Dispose();
            }

            base.Dispose(disposing);
            if (disposing)
                fonts.Dispose();
        }
    }
}
