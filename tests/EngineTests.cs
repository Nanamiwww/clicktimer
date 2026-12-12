// Console-only checks. Compile with Engine.cs alone, never with Native.cs.
// The replacement Native class performs no Win32 calls, keyboard input or desktop capture.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Reflection;

namespace ClickTimer
{
    internal static class Native
    {
        public static int Starts, Ends;
        public static void BeginRunMode()
        {
            Starts++;
        }

        public static void EndRunMode()
        {
            Ends++;
        }

        public static bool PrimaryIsDown()
        {
            return true;
        }

        public static bool MoveCursor(Point p)
        {
            throw new Exception("Mouse input disabled");
        }

        public static bool GetCursor(out Point p)
        {
            throw new Exception("Mouse input disabled");
        }

        public static bool PrimaryButton(bool down)
        {
            throw new Exception("Mouse input disabled");
        }
    }

    internal sealed class Probe : IMouse
    {
        public int Downs, Ups;
        public bool Held, MovedWhileHeld;
        public Point Pos;
        public Action<Probe> OnDown, OnMove;
        public Func<Probe, bool> OnUp;
        public bool RejectDown, RejectMove, ReadError, RejectAway;
        public readonly List<Point> Moves = new List<Point>();
        public RunResult Result;
        public ClickEngine Engine;
        public readonly List<string> Lines = new List<string>();
        public bool MoveTo(Point p)
        {
            if (Held)
                MovedWhileHeld = true;
            Moves.Add(p);
            if (RejectMove || (RejectAway && p == Suite.Away))
                return false;
            Pos = p;
            if (OnMove != null)
                OnMove(this);
            return true;
        }

        public bool GetPosition(out Point p)
        {
            if (ReadError)
                throw new Exception("read failed");
            p = Pos;
            return true;
        }

        public bool Button(bool down)
        {
            if (down)
            {
                Downs++;
                if (RejectDown)
                    return false;
                Held = true;
                if (OnDown != null)
                    OnDown(this);
                return true;
            }

            Ups++;
            if (OnUp != null && !OnUp(this))
                return false;
            Held = false;
            return true;
        }

        public Probe Start(ClickJob job)
        {
            Engine = new ClickEngine(job, this);
            Engine.Log += (t, s) => Lines.Add(s);
            Engine.Finished += r => Result = r;
            Engine.Start();
            return this;
        }

        public Probe Wait()
        {
            if (!Engine.Join(3000) || Result == null)
                throw new Exception("timeout");
            if (MovedWhileHeld)
                throw new Exception("moved while held");
            if (Engine.IsPaused || Engine.Pause())
                throw new Exception("pause accepted on finished job");
            if (String.Join("", Lines).Contains("F9"))
                throw new Exception("stale hotkey message");
            if (Result.ButtonMayBeHeld != Engine.ButtonIsDown)
                throw new Exception("held state disagrees");
            return this;
        }
    }

    internal static class Suite
    {
        static int count;
        public static readonly Point Away = new Point(20, 30);
        static ClickJob Job(double delay = 0, double interval = 0.14)
        {
            return new ClickJob
            {
                DelaySeconds = delay,
                IntervalSeconds = interval,
                First = new Point(100, 120),
                Second = new Point(200, 210),
                Away = Away
            };
        }

        static void Expect(bool pass, string name)
        {
            if (!pass)
                throw new Exception("FAILED: " + name);
            Console.WriteLine("OK " + name);
            count++;
        }

        static void Invalid(double delay, double interval)
        {
            bool rejected = false;
            try
            {
                new ClickEngine(Job(delay, interval), new Probe());
            }
            catch (ArgumentOutOfRangeException)
            {
                rejected = true;
            }

            Expect(rejected, "range check " + delay + " / " + interval);
        }

        static double Remaining(ClickEngine e)
        {
            Phase phase;
            double remain;
            int sent;
            e.GetStatus(out phase, out remain, out sent);
            return remain;
        }

        static void Main()
        {
            var m = new Probe().Start(Job()).Wait();
            Expect(m.Result.Phase == Phase.Done && m.Result.ClicksSent == 2 && m.Downs == 2 && m.Ups == 2 && m.Result.MovedAway && m.Pos == Away, "normal: 2 completed and away");
            Expect(m.Lines.Count == 3 && m.Lines[0].Contains("延迟") && m.Lines[1].Contains("间隔"), "timing logs");
            var j = Job(0.001, 0.1);
            j.First = j.Second;
            m = new Probe().Start(j).Wait();
            Expect(m.Result.ClicksSent == 2 && m.Result.MovedAway, "same location, minimum interval");
            j = Job();
            j.KeepPosition = true;
            j.Second = j.Away;
            m = new Probe().Start(j).Wait();
            string title, detail;
            int level;
            m.Result.Describe(out title, out detail, out level);
            Expect(!m.Result.MovedAway && !m.Result.AwayAttempted && m.Result.KeptPosition && m.Moves.Count == 2 && level == 0 && !detail.Contains("已移开"), "keep position without false away success");
            j = Job();
            j.Away = j.Second;
            m = new Probe().Start(j).Wait();
            Expect(m.Downs == 0 && m.Moves.Count == 0 && m.Result.Phase == Phase.Failed, "duplicate away location rejected before moving");
            m = new Probe
            {
                RejectMove = true
            }.Start(Job()).Wait();
            Expect(m.Result.Phase == Phase.Failed && m.Downs == 0, "movement denied");
            m = new Probe
            {
                OnMove = x => x.Pos.Offset(1, 0)
            }.Start(Job()).Wait();
            Expect(m.Result.Phase == Phase.Failed && m.Downs == 0, "wrong actual position");
            m = new Probe
            {
                ReadError = true
            }.Start(Job()).Wait();
            Expect(m.Result.Phase == Phase.Failed && m.Downs == 0, "cannot read position");
            m = new Probe
            {
                RejectDown = true
            }.Start(Job()).Wait();
            Expect(m.Result.Phase == Phase.Failed && m.Downs == 1 && m.Ups == 0 && m.Result.ClicksSent == 0, "button-down rejected");
            m = new Probe
            {
                OnUp = x => x.Ups >= 3
            }.Start(Job(0, 0.24)).Wait();
            Expect(m.Result.ClicksSent == 2 && m.Ups == 4, "release succeeds on third try");
            m = new Probe
            {
                OnUp = x => false
            }.Start(Job()).Wait();
            Expect(m.Ups == 3 && m.Downs == 1 && m.Result.ButtonMayBeHeld && m.Result.UncertainClick == 1 && m.Moves.Count == 1, "three rejected releases lock recovery");
            m = new Probe
            {
                OnDown = x => x.Pos.Offset(300, 180)
            }.Start(Job()).Wait();
            Expect(m.Result.Phase == Phase.Failed && m.Result.UncertainClick == 1 && m.Downs == 1 && m.Ups == 1 && m.Moves.Count == 1 && !m.Held, "drift on hold: release only, no second click");
            m = new Probe
            {
                OnUp = x =>
                {
                    if (x.Ups == 1)
                    {
                        x.Pos.Offset(300, 180);
                        return false;
                    }

                    return true;
                }
            }.Start(Job()).Wait();
            Expect(m.Result.Phase == Phase.Failed && m.Result.UncertainClick == 1 && !m.Held && m.Moves.Count == 1 && m.Downs == 1 && m.Ups == 2, "release retry with cursor drift does not count");
            m = new Probe
            {
                OnDown = x => x.ReadError = true
            }.Start(Job()).Wait();
            Expect(!m.Result.ButtonMayBeHeld && m.Result.UncertainClick == 1 && !m.Held && m.Ups == 1, "read failure cannot suppress release");
            m = new Probe
            {
                OnUp = x =>
                {
                    if (x.Ups == 2)
                        x.Pos.Offset(1, 1);
                    return true;
                }
            }.Start(Job()).Wait();
            Expect(m.Result.UncertainClick == 2 && m.Result.ClicksSent == 1 && m.Moves.Count == 2, "drift during second release");
            m = new Probe
            {
                RejectAway = true
            }.Start(Job()).Wait();
            m.Result.Describe(out title, out detail, out level);
            Expect(m.Result.ClicksSent == 2 && m.Result.AwayAttempted && !m.Result.MovedAway && level == 1, "failed away is reported separately");
            m = new Probe
            {
                OnUp = x =>
                {
                    if (x.Ups == 1)
                        Thread.Sleep(250);
                    return true;
                }
            }.Start(Job(0, 0.1)).Wait();
            Expect(m.Result.Phase == Phase.Failed && m.Downs == 1 && m.Result.ClicksSent == 1 && m.Result.Error.Contains("间隔"), "expired second press never catches up");
            j = Job();
            j.CheckTarget = (n, p) => "blocked";
            m = new Probe().Start(j).Wait();
            Expect(m.Moves.Count == 0 && m.Downs == 0 && m.Result.Error == "blocked", "target check before first pre-move");
            int calls = 0;
            j = Job();
            j.CheckTarget = (n, p) => ++calls == 2 ? "covered" : null;
            m = new Probe().Start(j).Wait();
            Expect(m.Downs == 0 && calls == 2 && m.Result.Error == "covered", "target changes just before press");
            j = Job();
            j.CheckTarget = (n, p) => n == 2 ? "second protected" : null;
            m = new Probe().Start(j).Wait();
            Expect(m.Result.Phase == Phase.Failed && m.Downs == 1 && m.Ups == 1 && m.Result.Error == "second protected", "second target protection");
            j = Job();
            j.MaxLateMs = 50;
            j.CheckTarget = (n, p) =>
            {
                Thread.Sleep(120);
                return null;
            };
            m = new Probe().Start(j).Wait();
            Expect(m.Downs == 0 && m.Result.Phase == Phase.Failed && m.Result.Error.Contains("迟到"), "delayed target check hits deadline");
            j = Job();
            m = new Probe();
            j.CheckTarget = (n, p) =>
            {
                typeof(ClickEngine).GetField("startUtc", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(m.Engine, DateTime.UtcNow.AddMinutes(-10));
                return null;
            };
            m.Start(j).Wait();
            Expect(m.Downs == 0 && m.Result.Phase == Phase.Failed && m.Result.Error.Contains("挂起"), "wall clock jump");
            m = new Probe().Start(Job(0.6));
            m.Engine.Stop();
            m.Wait();
            Expect(m.Downs == 0 && m.Result.Phase == Phase.Stopped && m.Moves.Count == 0, "stop before first");
            m = new Probe
            {
                OnDown = x => x.Engine.Stop()
            }.Start(Job()).Wait();
            Expect(m.Downs == 1 && m.Ups == 1 && !m.Held && m.Result.Phase == Phase.Stopped && m.Result.MovedAway, "stop during first release");
            m = new Probe
            {
                OnDown = x =>
                {
                    if (x.Downs == 2)
                        x.Engine.Stop();
                }
            }.Start(Job()).Wait();
            Expect(m.Downs == 2 && m.Ups == 2 && m.Result.Phase == Phase.Done && m.Result.MovedAway, "stop after second still releases");
            m = new Probe().Start(Job(0.2));
            Expect(m.Engine.Pause() && m.Engine.Pause() && m.Engine.IsPaused, "pause accepted and idempotent");
            double remain = Remaining(m.Engine);
            Thread.Sleep(380);
            Expect(Remaining(m.Engine) == remain && m.Downs == 0 && m.Moves.Count == 0, "exit dialog freezes remaining time");
            var w = Stopwatch.StartNew();
            m.Engine.Resume();
            m.Wait();
            Expect(m.Downs == 2 && m.Result.Phase == Phase.Done && w.ElapsedMilliseconds >= 300 && m.Lines[0].Contains("暂停"), "manual resume restarts only remaining time");
            m = new Probe().Start(Job(0.3));
            m.Engine.Pause();
            m.Engine.Stop();
            m.Engine.Resume();
            m.Wait();
            Expect(m.Result.Phase == Phase.Stopped && m.Downs == 0, "stop paused engine");
            using (var up = new ManualResetEvent(false))
            {
                m = new Probe
                {
                    OnUp = x =>
                    {
                        if (x.Ups == 1)
                            up.Set();
                        return true;
                    }
                }.Start(Job(0, 0.25));
                Expect(up.WaitOne(700) && m.Engine.Pause(), "pause in between clicks");
                Thread.Sleep(310);
                Expect(m.Downs == 1 && m.Ups == 1 && m.Engine.IsPaused, "pause blocks an overdue second press");
                m.Engine.Resume();
                m.Wait();
                Expect(m.Result.ClicksSent == 2 && m.Downs == 2 && m.Ups == 2, "resume second without duplicating first");
            }

            using (var reached = new ManualResetEvent(false))
            using (var proceed = new ManualResetEvent(false))
            {
                calls = 0;
                j = Job(0.03, 0.18);
                j.CheckTarget = (n, p) =>
                {
                    if (++calls == 2)
                    {
                        reached.Set();
                        proceed.WaitOne(750);
                        return "obsolete";
                    }

                    return null;
                };
                m = new Probe().Start(j);
                Expect(reached.WaitOne(800) && m.Engine.Pause(), "pause is independent of target checker");
                proceed.Set();
                Thread.Sleep(110);
                Expect(m.Downs == 0 && m.Engine.IsPaused, "in-flight check cannot click while paused");
                m.Engine.Resume();
                m.Wait();
                Expect(m.Result.Phase == Phase.Done && m.Result.ClicksSent == 2 && calls == 6, "resume verifies both locations afresh");
            }

            RunResult final = null;
            var blocked = new ClickEngine(Job(), new WinMouse());
            blocked.Finished += r => final = r;
            blocked.Start();
            Expect(blocked.Join(1000) && final.Error.Contains("主键") && final.ClicksSent == 0, "pre-existing primary down blocks movement");
            Invalid(0, 0.099);
            Invalid(-0.05, 0.1);
            Invalid(Double.NaN, 1.0);
            Invalid(0, Double.PositiveInfinity);
            Expect(Native.Starts == Native.Ends, "timer and power mode cleanup");
            Console.WriteLine("PASS: " + count + " checks, " + Native.Starts + " jobs, no native inputs.");
        }
    }
}
