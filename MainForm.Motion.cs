using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ClickTimer
{
    internal sealed partial class MainForm
    {
        // Keep one composited surface for the entire HWND lifetime. Toggling
        // Form.Opacity back to 1 would tear down WS_EX_LAYERED at every restore.
        [DllImport("user32.dll")]
        static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")]
        static extern bool EnableWindow(IntPtr hwnd, bool enable);
        [DllImport("user32.dll")]
        static extern bool RedrawWindow(IntPtr hwnd, IntPtr rect, IntPtr region, uint flags);

        enum WindowEffect { None, Minimize, Restore, Close }
        const int MinimizeMs = 130, RestoreMs = 145, CloseMs = 115;
        readonly Timer fade = new Timer { Interval = 15 };
        readonly Stopwatch fadeClock = new Stopwatch();
        WindowEffect effect;
        byte alpha = 255, fromAlpha;
        bool iconic, repaintBeforeReveal, closeAccepted;

        void InitWindowMotion()
        {
            AllowTransparency = true;
            fade.Tick += AdvanceWindowMotion;
        }

        bool CanFade
        {
            get
            {
                return AllowTransparency && IsHandleCreated && Visible && !Disposing && !IsDisposed
                    && !Busy && !confirming && Theme.MotionEnabled;
            }
        }

        void SetAlpha(byte value)
        {
            if (alpha == value || !IsHandleCreated || !AllowTransparency)
                return;
            if (SetLayeredWindowAttributes(Handle, 0, value, 2)) // LWA_ALPHA
                alpha = value;
            else
            {
                // Return to a regular opaque window if composition is unavailable.
                alpha = 255;
                AllowTransparency = false;
            }
        }

        void StopWindowMotion()
        {
            fade.Stop();
            fadeClock.Reset();
            effect = WindowEffect.None;
            repaintBeforeReveal = false;
        }

        void StartWindowMotion(WindowEffect next)
        {
            effect = next;
            fromAlpha = alpha;
            repaintBeforeReveal = next == WindowEffect.Restore;
            fadeClock.Restart();
            fade.Start();
        }

        static byte FrameAlpha(WindowEffect direction, byte start, double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            double progress = t * t * (3 - 2 * t);
            int end = direction == WindowEffect.Restore ? 255 : 0;
            return (byte)Math.Round(start + (end - start) * progress);
        }

        void PaintPendingChildren()
        {
            // RDW_ALLCHILDREN | RDW_UPDATENOW. Keep pixels already repainted by
            // the normal WM_PAINT pass, particularly in the native edit fields.
            if (!RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, 0x0180))
                Refresh();
        }

        void AdvanceWindowMotion(object sender, EventArgs e)
        {
            var current = effect;
            if (current == WindowEffect.None)
                return;
            if (repaintBeforeReveal)
            {
                // A restore may deliver two WM_SIZE/erase passes. Drain both,
                // then paint all children while the surface is still invisible.
                repaintBeforeReveal = false;
                PaintPendingChildren();
                if (current != effect)
                    return;
                // A slow first paint must not consume the beginning of the
                // fade and produce a sudden jump in brightness.
                fadeClock.Restart();
            }
            int ms = current == WindowEffect.Restore ? RestoreMs :
                current == WindowEffect.Minimize ? MinimizeMs : CloseMs;
            double t = fadeClock.Elapsed.TotalMilliseconds / ms;
            if (t < 1 && CanFade)
            {
                SetAlpha(FrameAlpha(current, fromAlpha, t));
                return;
            }

            StopWindowMotion();
            if (current == WindowEffect.Close)
            {
                SetAlpha(0);
                Close();
            }
            else if (current == WindowEffect.Minimize && !Busy && !confirming)
                WindowState = FormWindowState.Minimized;
            else if (!iconic)
                SetAlpha(255);
        }

        void RequestMinimize()
        {
            if (closeAccepted || effect == WindowEffect.Minimize || iconic)
                return;
            FinishSlide();
            if (CanFade && WindowState == FormWindowState.Normal && alpha > 0)
                StartWindowMotion(WindowEffect.Minimize);
            else
                WindowState = FormWindowState.Minimized;
        }

        void CancelWindowMotion()
        {
            if (closeAccepted || iconic)
                return;
            StopWindowMotion();
            SetAlpha(255);
        }

        void WindowMinimized()
        {
            if (closeAccepted)
                return;
            StopWindowMotion();
            iconic = true;
            // WM_ERASEBKGND reaches the children BEFORE the first restored
            // WM_SIZE. Mask here, not in the restore handler.
            if (Visible)
                SetAlpha(0);
        }

        void WindowRestored()
        {
            if (!iconic || closeAccepted)
                return;
            iconic = false;
            // With client animation disabled, reveal the complete surface on
            // the first frame too, just without interpolating its opacity.
            if (Visible && !Busy && !confirming && alpha == 0)
                StartWindowMotion(WindowEffect.Restore);
            else
            {
                if (Visible)
                    PaintPendingChildren();
                SetAlpha(255);
            }
        }

        void FadeAcceptedClose(FormClosingEventArgs e)
        {
            // Reached only after pending releases, confirmations, save and
            // all FormClosing subscribers have allowed the close.
            if (e.Cancel || e.CloseReason != CloseReason.UserClosing || !CanFade ||
                iconic || WindowState != FormWindowState.Normal || alpha == 0)
                return;
            closeAccepted = true;
            e.Cancel = true;
            FinishSlide();
            // Block input at the HWND, without greying and repainting every
            // child just as the last fully drawn frame is fading out.
            EnableWindow(Handle, false);
            StartWindowMotion(WindowEffect.Close);
        }
    }
}
