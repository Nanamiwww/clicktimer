// 鼠标定时点击器 —— 计时与点击引擎
// 以 Stopwatch 计算活动时间。暂停时冻结倒计时，已按下的主键始终优先原地释放。
// 实际误差仍会受线程调度、系统负载等影响，日志里记录每次实测的延迟和间隔。
// 安全原则：光标没确认到位就不点；按下后一定尝试抬起；任何一步失败立即停止并如实报告。
using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime;
using System.Threading;

namespace ClickTimer
{
    internal enum Phase { Idle, WaitFirst, WaitSecond, Done, Stopped, Failed }

    /// <summary>鼠标操作接口；正式运行用 WinMouse，测试时可换成模拟实现。</summary>
    internal interface IMouse
    {
        bool MoveTo(Point p);
        bool GetPosition(out Point p);
        bool Button(bool down);
    }

    internal sealed class WinMouse : IMouse
    {
        public bool MoveTo(Point p) { return Native.MoveCursor(p); }
        public bool GetPosition(out Point p) { return Native.GetCursor(out p); }
        public bool Button(bool down) { return Native.PrimaryButton(down); }
    }

    internal sealed class ClickJob
    {
        public Point First;
        public Point Second;
        public Point Away;
        public double DelaySeconds;
        public double IntervalSeconds;
        public bool KeepPosition;
        public int MaxLateMs = 500;
        // 在工作线程执行。每次预定位前和按下前都要校验，返回空值表示通过。
        public Func<int, Point, string> CheckTarget;
    }

    /// <summary>一次运行的最终结果。</summary>
    internal sealed class RunResult
    {
        public Phase Phase = Phase.Done;   // Done / Stopped / Failed
        public int ClicksSent;             // 按下和抬起都已正常发出的点击次数
        public int UncertainClick;         // 效果不确定的那一次点击（0 表示没有）：可能变成拖拽，或主键可能仍按着
        public bool ButtonMayBeHeld;       // 抬起没能发出，主键可能仍处于按下状态
        public bool AwayAttempted;         // 是否尝试过把鼠标移开
        public bool MovedAway;             // 鼠标是否已确认移到"移开位置"
        public bool KeptPosition;         // 设置为保持原位，未执行额外移动
        public string Error;               // 出错原因（详细内容也写在日志里）

        /// <summary>点击情况摘要，例如"第 1 次已发出，第 2 次未执行"。</summary>
        public string ClickSummary()
        {
            if (UncertainClick == 1) return "第 1 次可能未生效，第 2 次未执行";
            if (UncertainClick == 2) return "第 1 次已发出，第 2 次可能未生效";
            if (ClicksSent == 0) return "没有发出点击";
            if (ClicksSent == 1) return "第 1 次已发出，第 2 次未执行";
            return "两次点击都已发出";
        }

        /// <summary>界面状态文字。level：0 正常完成，1 需要注意，2 停止或出错。</summary>
        public void Describe(out string title, out string detail, out int level)
        {
            string away = AwayAttempted && !MovedAway ? "；鼠标没能移开" : "";
            if (ButtonMayBeHeld)
            {
                title = "出错：" + ClickSummary();
                detail = "主键可能仍按着，请勿移动鼠标，按窗口提示尝试原地松开";
                level = 2;
            }
            else if (Phase == Phase.Done && KeptPosition)
            {
                title = "完成"; detail = "两次点击都已发出，未执行额外移动"; level = 0;
            }
            else if (Phase == Phase.Done && MovedAway)
            {
                title = "完成"; detail = "两次点击都已发出，鼠标已移开"; level = 0;
            }
            else if (Phase == Phase.Done)
            {
                title = "完成，但鼠标没能移开"; detail = "两次点击都已发出；鼠标可能还停在按钮上（见日志）"; level = 1;
            }
            else if (Phase == Phase.Stopped)
            {
                title = "已停止"; detail = ClickSummary() + away; level = 2;
            }
            else
            {
                title = "出错，已停止"; detail = ClickSummary() + away + "（原因见日志）"; level = 2;
            }
        }
    }

    internal sealed class ClickEngine
    {
        public const double MinIntervalSeconds = 0.1;
        private const int PreMoveMs = 30;
        private const int HoldMs = 40;
        private const int SettleMs = 60;
        private const int SpinMs = 15;

        private readonly ClickJob job;
        private readonly IMouse mouse;
        private readonly object gate = new object();
        private readonly Stopwatch clock = new Stopwatch(); // 只记录未暂停的运行时间
        private long startStamp, previousDown;
        private DateTime startUtc;
        private volatile bool stopRequested;
        private volatile bool buttonDown;
        private volatile bool paused;
        private int generation;    // 暂停后，之前的定位或目标校验不能复用
        private Thread thread;
        private Phase phase = Phase.Idle;
        private long targetTicks;
        private int clicksDone;
        private bool secondPressed;
        private Point? lastPosition;

        public event Action<DateTime, string> Log;
        public event Action<RunResult> Finished;

        public ClickEngine(ClickJob job, IMouse mouse)
        {
            if (job == null) throw new ArgumentNullException("job");
            if (mouse == null) throw new ArgumentNullException("mouse");
            if (!(job.DelaySeconds >= 0 && job.DelaySeconds <= 86400))
                throw new ArgumentOutOfRangeException("job", "延迟应为 0 到 86400 秒。");
            if (!(job.IntervalSeconds >= MinIntervalSeconds && job.IntervalSeconds <= 86400))
                throw new ArgumentOutOfRangeException("job", "间隔应为 0.1 到 86400 秒。");
            if (job.MaxLateMs <= 0) throw new ArgumentOutOfRangeException("job", "迟到容限必须大于零。");
            this.job = job;
            this.mouse = mouse;
        }

        public void Start()
        {
            lock (gate)
            {
                if (thread != null) throw new InvalidOperationException("请为每次任务创建独立的引擎。");
                thread = new Thread(Run);
                thread.IsBackground = true;
                thread.Priority = ThreadPriority.AboveNormal;
                thread.Name = "ClickEngine";
                phase = Phase.WaitFirst;
                targetTicks = SecondsToTicks(job.DelaySeconds);
                startUtc = DateTime.UtcNow;
                previousDown = startStamp = Stopwatch.GetTimestamp();
                clock.Start();
                thread.Start();
            }
        }

        // 暂停、停止和真正发出新按下使用同一把锁。已按下的主键仍须在原位释放。
        public bool Pause()
        {
            lock (gate)
            {
                if (stopRequested || secondPressed || (phase != Phase.WaitFirst && phase != Phase.WaitSecond)) return false;
                if (!paused)
                {
                    clock.Stop();
                    paused = true;
                    generation++;
                    Monitor.PulseAll(gate);
                }
                return true;
            }
        }

        public void Resume()
        {
            lock (gate)
            {
                if (!paused || stopRequested) return;
                clock.Start();
                paused = false;
                Monitor.PulseAll(gate);
            }
        }

        public void Stop()
        {
            stopRequested = true;
            lock (gate)
            {
                paused = false;
                Monitor.PulseAll(gate);
            }
        }

        public bool IsPaused { get { return paused; } }
        public bool ButtonIsDown { get { return buttonDown; } }
        public bool Join(int milliseconds) { return thread == null || thread.Join(milliseconds); }

        public void GetStatus(out Phase p, out double remainingSeconds, out int clicks)
        {
            lock (gate)
            {
                p = phase;
                clicks = clicksDone;
                remainingSeconds = (p == Phase.WaitFirst || p == Phase.WaitSecond)
                    ? Math.Max(0.0, TicksToSeconds(targetTicks - clock.ElapsedTicks)) : 0.0;
            }
        }

        private void Run()
        {
            RunResult r = new RunResult();
            Native.BeginRunMode();
            GCLatencyMode oldGc = GCSettings.LatencyMode;
            try { GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency; } catch (Exception) { }
            try
            {
                if (!job.KeepPosition && job.Away == job.Second)
                {
                    Fail(r, "移开位置与第二次点击相同，请更换移开位置或选择保持原位。");
                    return;
                }

                long downAt;
                if (!Click(job.First, 1, targetTicks, r, out downAt)) return;

                // 从第一下按下的实测时刻开始计时。若上次操作已经占用整个间隔，决不紧接着补点。
                lock (gate)
                {
                    phase = Phase.WaitSecond;
                    targetTicks = downAt + SecondsToTicks(job.IntervalSeconds);
                    if (stopRequested) { r.Phase = Phase.Stopped; return; }
                    if (clock.ElapsedTicks >= targetTicks)
                    {
                        Fail(r, "第一次点击耗时超过设定间隔，已取消第二次点击。请适当加长间隔。");
                        return;
                    }
                }
                if (!Click(job.Second, 2, targetTicks, r, out downAt)) return;
                if (job.KeepPosition)
                {
                    r.KeptPosition = true;
                    Emit("已按设置保持原位。");
                }
                else Thread.Sleep(SettleMs);
            }
            catch (Exception ex)
            {
                Fail(r, "任务中止，" + ex.Message);
            }
            finally
            {
                // 日志回调不持有 gate，避免窗口关闭、停止和异常上报互相等待。
                if (r.Error != null) Emit(r.Error);
                // 位置或按键状态不确定时，绝不强行拉回光标。
                if (!job.KeepPosition && lastPosition.HasValue && !r.ButtonMayBeHeld &&
                    r.UncertainClick == 0 && !buttonDown)
                {
                    r.AwayAttempted = true;
                    r.MovedAway = MoveAway(lastPosition.Value);
                }
                Native.EndRunMode();
                try { GCSettings.LatencyMode = oldGc; } catch (Exception) { }
                lock (gate)
                {
                    clock.Stop();
                    phase = r.Phase;
                    paused = false;
                }
                Action<RunResult> h = Finished;
                if (h != null) h(r);
            }
        }

        // 单次按下时间用活动时钟控制；日志另外标注跨暂停的真实耗时。
        private bool Click(Point p, int index, long due, RunResult r, out long downAt)
        {
            downAt = 0;
            long wallAt = 0;
            DateTime stamp = default(DateTime);
            bool sent = false;
            bool certain = true;
            try
            {
                while (!sent)
                {
                    if (!WaitUntil(due - MsToTicks(PreMoveMs))) { r.Phase = Phase.Stopped; return false; }
                    int ticket;
                    lock (gate) { ticket = generation; }

                    // 窗口查询不持有 gate，避免等待界面线程而阻塞暂停或停止。
                    string reason = CheckTarget(index, p);
                    long placedAt;
                    lock (gate)
                    {
                        if (stopRequested) { r.Phase = Phase.Stopped; return false; }
                        if (paused || ticket != generation) continue;
                        if (!string.IsNullOrEmpty(reason)) return Fail(r, reason);
                        if (!Timely(due, index, r)) return false;
                        if (PrimaryHeld()) return Fail(r, "检测到主键仍被按住，已取消移动和点击。");
                        if (stopRequested) { r.Phase = Phase.Stopped; return false; }
                        if (!mouse.MoveTo(p)) return Fail(r, "无法移至第 " + index + " 次点击位置，已取消后续点击。");
                        lastPosition = p;
                        placedAt = clock.ElapsedTicks;
                    }
                    if (!At(p))
                    {
                        lock (gate)
                        {
                            if (stopRequested) { r.Phase = Phase.Stopped; return false; }
                            if (paused || ticket != generation) continue;
                        }
                        return Fail(r, "无法核实第 " + index + " 次点击位置，已取消后续点击。");
                    }
                    // 第二次按下前总要为悬停留出时间，尤其是第一次抬起重试之后。
                    long pressAfter = index == 2 ? Math.Max(due, placedAt + MsToTicks(PreMoveMs)) : due;
                    if (!WaitUntil(pressAfter)) { r.Phase = Phase.Stopped; return false; }
                    reason = CheckTarget(index, p);
                    bool atTarget = At(p);
                    lock (gate)
                    {
                        if (stopRequested) { r.Phase = Phase.Stopped; return false; }
                        if (paused || ticket != generation) continue;
                        if (!string.IsNullOrEmpty(reason)) return Fail(r, reason);
                        if (!atTarget || PrimaryHeld()) return Fail(r, "光标已离开目标或主键被按住，已取消后续点击。");
                        stamp = DateTime.Now;
                        if (!Timely(due, index, r)) return false;
                        if (stopRequested) { r.Phase = Phase.Stopped; return false; }
                        downAt = clock.ElapsedTicks;
                        wallAt = Stopwatch.GetTimestamp();
                        sent = mouse.Button(true);
                        if (!sent) return Fail(r, "系统未接受第 " + index + " 次按下，请检查屏幕和窗口权限。");
                        buttonDown = true;
                        secondPressed = index == 2;
                    }
                }
                // 按住时只观察，不执行任何光标移动。暂停、停止、位移都应尽快转入释放。
                long holdEnd = Stopwatch.GetTimestamp() + MsToTicks(HoldMs);
                while (!stopRequested && !paused && Stopwatch.GetTimestamp() < holdEnd)
                {
                    if (!At(p)) { certain = false; break; }
                    Thread.Sleep(5);
                }
            }
            finally
            {
                if (sent)
                {
                    bool released = Release(p, ref certain);
                    buttonDown = !released;
                    r.ButtonMayBeHeld = !released;
                    if (released && certain)
                    {
                        r.ClicksSent = index;
                        lock (gate) { clicksDone = index; }
                    }
                    else r.UncertainClick = index;
                }
            }
            if (r.ButtonMayBeHeld)
                return Fail(r, "第 " + index + " 次点击三次尝试抬起均失败。主键可能仍按着，请勿移动鼠标。");
            if (!certain)
                return Fail(r, "第 " + index + " 次点击期间光标移动或无法核实位置。已尝试原地抬起，结果不确定，已停止后续操作。");

            double elapsed = TicksToSeconds(wallAt - previousDown);
            previousDown = wallAt;
            double late = TicksToSeconds(downAt - due) * 1000.0;
            Emit(stamp, string.Format("第 {0} 次点击已发出 ({1}, {2})，实测{3} {4:0.000} 秒，计时偏差 {5:+0.0;-0.0;0.0} 毫秒{6}",
                index, p.X, p.Y, index == 1 ? "延迟" : "间隔", elapsed, late,
                generation > 0 ? "（实测含暂停，偏差不含暂停）" : ""));
            return true;
        }

        private bool Timely(long due, int index, RunResult r)
        {
            long late = clock.ElapsedTicks - due;
            if (late > MsToTicks(job.MaxLateMs))
                return Fail(r, string.Format("第 {0} 次点击已迟到 {1:0} 毫秒，超出 {2} 毫秒容限，已取消。",
                    index, TicksToSeconds(late) * 1000, job.MaxLateMs));
            // 部分计时源在挂起时可能停走。墙钟大幅领先时保守取消，不对逾期任务补点。
            if ((DateTime.UtcNow - startUtc).TotalSeconds - TicksToSeconds(Stopwatch.GetTimestamp() - startStamp) > 2)
                return Fail(r, "检测到系统时间跳变或挂起，已取消后续点击。");
            return true;
        }

        private string CheckTarget(int index, Point p)
        {
            return job.CheckTarget == null ? null : job.CheckTarget(index, p);
        }

        private bool PrimaryHeld() { return mouse is WinMouse && Native.PrimaryIsDown(); }

        private bool At(Point expected)
        {
            try
            {
                Point actual;
                return mouse.GetPosition(out actual) && actual == expected;
            }
            catch (Exception) { return false; }
        }

        private bool Release(Point point, ref bool certain)
        {
            for (int i = 0; i < 3; i++)
            {
                if (!At(point)) certain = false;
                try
                {
                    if (mouse.Button(false))
                    {
                        if (!At(point)) certain = false;
                        return true;
                    }
                }
                catch (Exception) { }
                if (i < 2) Thread.Sleep(20);
            }
            return false;
        }

        private bool MoveAway(Point from)
        {
            try
            {
                if (PrimaryHeld() || !At(from))
                {
                    Emit("主键被按住或光标位置发生变化，已跳过自动移开。");
                    return false;
                }
                if (job.Away != from && mouse.MoveTo(job.Away) && At(job.Away))
                {
                    Emit(string.Format("鼠标已移开到 ({0}, {1})", job.Away.X, job.Away.Y));
                    return true;
                }
                Emit("无法确认鼠标已移开，请核对移开位置。");
            }
            catch (Exception ex) { Emit("移开失败，" + ex.Message); }
            return false;
        }

        private bool Fail(RunResult r, string message)
        {
            r.Phase = Phase.Failed;
            r.Error = message;
            return false;
        }

        // 使用同一个监视器等待停止、暂停与恢复，不递增分配事件句柄。
        private bool WaitUntil(long target)
        {
            while (true)
            {
                lock (gate)
                {
                    while (paused && !stopRequested) Monitor.Wait(gate);
                    if (stopRequested) return false;
                    long remain = target - clock.ElapsedTicks;
                    if (remain <= 0) return true;
                    double milliseconds = TicksToSeconds(remain) * 1000.0;
                    if (milliseconds >= SpinMs + 1)
                    {
                        Monitor.Wait(gate, (int)Math.Min(milliseconds - SpinMs, 200));
                        continue;
                    }
                }
                Thread.SpinWait(80);
            }
        }

        private void Emit(string text) { Emit(DateTime.Now, text); }

        private void Emit(DateTime t, string text)
        {
            Action<DateTime, string> h = Log;
            if (h != null)
            {
                try { h(t, text); }
                catch (Exception ex) { Trace.WriteLine("记录失败，" + ex.Message); }
            }
        }

        private static long SecondsToTicks(double s) { return (long)Math.Round(s * Stopwatch.Frequency); }
        private static long MsToTicks(int ms) { return (long)ms * Stopwatch.Frequency / 1000; }
        private static double TicksToSeconds(long t) { return t / (double)Stopwatch.Frequency; }
    }
}
