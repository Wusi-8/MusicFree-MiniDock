// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Automation;
using System.Windows.Forms;
using Windows.Media.Control;

// MusicFreeMini - Optimized Dock & Real-Time Karaoke Lyrics Companion for MusicFree Mini Window
// Standalone native .NET Framework 4.x WinForms application (zero external Python dependency).
internal sealed class MusicFreeMiniApp : ApplicationContext
{
    private static string PlayerPath;
    private static readonly string ConfigDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MusicFreeFloat");
    private static readonly string PositionFile = Path.Combine(ConfigDir, "position.txt");
    private static readonly string SettingsFile = Path.Combine(ConfigDir, "settings.ini");
    private static readonly string CacheDir = Path.Combine(ConfigDir, "lyrics_cache");

    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    private const int SWP_NOSIZE = 0x0001;
    private const int SWP_NOMOVE = 0x0002;
    private const int SWP_NOACTIVATE = 0x0010;
    private const int SWP_NOZORDER = 0x0004;
    private const int MoveOnly = SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE;
    private const int RaiseOnly = SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE;
    private const uint GA_ROOT = 2;
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;
    private const uint EVENT_SYSTEM_MOVESIZESTART = 0x000A;
    private const uint EVENT_SYSTEM_MOVESIZEEND = 0x000B;
    private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr data);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int pid);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, int flags);
    [DllImport("user32.dll")] private static extern IntPtr BeginDeferWindowPos(int nNumWindows);
    [DllImport("user32.dll")] private static extern IntPtr DeferWindowPos(IntPtr hWinPosInfo, IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, int uFlags);
    [DllImport("user32.dll")] private static extern bool EndDeferWindowPos(IntPtr hWinPosInfo);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hWinEventHook);
    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr mode);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int maxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int maxCount);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point pt);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public int Width { get { return Right - Left; } }
        public int Height { get { return Bottom - Top; } }
    }

    internal enum LyricTheme
    {
        Purple,
        BlueGold,
        PureWhite
    }

    internal sealed class ThemePalette
    {
        public Color Caption;
        public Color Sung;
        public Color Glow;
        public Color Unsung;
        public Color Next;
        public Color PeekAccent;

        private static readonly ThemePalette PurplePalette = new ThemePalette
        {
            Caption = Color.FromArgb(146, 144, 162),
            Sung = Color.FromArgb(244, 240, 255),
            Glow = Color.FromArgb(196, 176, 255),
            Unsung = Color.FromArgb(116, 118, 134),
            Next = Color.FromArgb(142, 144, 158),
            PeekAccent = Color.FromArgb(167, 139, 250)
        };

        private static readonly ThemePalette BlueGoldPalette = new ThemePalette
        {
            Caption = Color.FromArgb(148, 152, 166),
            Sung = Color.FromArgb(120, 186, 255),
            Glow = Color.FromArgb(255, 239, 176),
            Unsung = Color.FromArgb(128, 140, 162),
            Next = Color.FromArgb(156, 162, 176),
            PeekAccent = Color.FromArgb(120, 186, 255)
        };

        private static readonly ThemePalette PureWhitePalette = new ThemePalette
        {
            Caption = Color.FromArgb(146, 148, 156),
            Sung = Color.FromArgb(250, 250, 252),
            Glow = Color.FromArgb(255, 255, 255),
            Unsung = Color.FromArgb(116, 118, 128),
            Next = Color.FromArgb(148, 150, 160),
            PeekAccent = Color.FromArgb(215, 215, 224)
        };

        public static ThemePalette For(LyricTheme theme)
        {
            if (theme == LyricTheme.BlueGold) return BlueGoldPalette;
            if (theme == LyricTheme.PureWhite) return PureWhitePalette;
            return PurplePalette;
        }
    }

    internal sealed class Verse
    {
        public string Text = "";
        public List<double> Starts = new List<double>();
        public List<double> Ends = new List<double>();

        public void Add(string word, double start, double duration)
        {
            if (string.IsNullOrEmpty(word)) return;
            Text += word;
            int coreLen = Math.Max(1, word.TrimEnd().Length);
            double safeDur = Math.Max(0.01, duration);
            for (int i = 0; i < word.Length; i++)
            {
                double s = start + safeDur * Math.Min(i, coreLen - 1) / coreLen;
                double e = start + safeDur * Math.Min(i + 1, coreLen) / coreLen;
                Starts.Add(s);
                Ends.Add(e);
            }
        }

        public bool HasTiming
        {
            get { return Starts.Count == Text.Length && Starts.Count > 0; }
        }

        // Returns continuous character progress in [0, Text.Length] for smooth sub-character karaoke fill.
        public double ProgressAt(double time)
        {
            if (!HasTiming) return Text.Length;
            int n = Text.Length;
            if (time <= Starts[0]) return 0.0;
            if (time >= Ends[n - 1]) return n;

            for (int i = n - 1; i >= 0; i--)
            {
                if (time >= Starts[i])
                {
                    double s = Starts[i];
                    double e = Ends[i];
                    if (time >= e || e <= s + 0.001) return i + 1.0;
                    double frac = (time - s) / (e - s);
                    if (frac < 0.0) frac = 0.0;
                    if (frac > 1.0) frac = 1.0;
                    return i + frac;
                }
            }
            return 0.0;
        }
    }

    internal sealed class SongLyricData
    {
        public SortedList<double, Verse> Lines = new SortedList<double, Verse>();
        public double Duration;
        public double Offset;
        public string RawText = "";
        public bool FromCache;
    }

    internal sealed class Stamp
    {
        public string Key = "";
        public bool Playing;
        public double At;
        public double Seconds;
        public double Speed = 1.0;
        public int Whole;

        public double Now(double time)
        {
            if (!Playing) return Seconds;
            return Seconds + Math.Max(0.0, time - At) * Speed;
        }
    }

    internal sealed class SmtcSnapshot
    {
        public bool Available;
        public bool CanSeek;
        public bool Playing;
        public double PositionSeconds;
        public double DurationSeconds;
        public double Rate;
        public string Title = "";
    }

    // -------------------------------------------------------------------------
    // Native Windows SMTC Bridge (Millisecond Timeline + Native Audio Seek)
    // -------------------------------------------------------------------------
    internal sealed class SmtcBridge
    {
        private GlobalSystemMediaTransportControlsSessionManager manager;
        private volatile GlobalSystemMediaTransportControlsSession session;
        private volatile string cachedTitle = "";
        private volatile bool initialized;
        private volatile bool initializing;
        private long lastSessionScanTicks;
        private long retryInitAt;
        private readonly object sessionLock = new object();
        private int titleVersion;

        private static Task<T> AwaitWinRt<T>(Windows.Foundation.IAsyncOperation<T> op)
        {
            TaskCompletionSource<T> tcs = new TaskCompletionSource<T>();
            op.Completed = delegate(Windows.Foundation.IAsyncOperation<T> asyncInfo, Windows.Foundation.AsyncStatus status)
            {
                try
                {
                    if (status == Windows.Foundation.AsyncStatus.Completed)
                        tcs.TrySetResult(asyncInfo.GetResults());
                    else if (status == Windows.Foundation.AsyncStatus.Canceled)
                        tcs.TrySetCanceled();
                    else
                        tcs.TrySetException(asyncInfo.ErrorCode ?? new Exception("WinRT async failed"));
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            };
            return tcs.Task;
        }

        public void EnsureInit()
        {
            if (initialized || initializing || DateTime.UtcNow.Ticks < Interlocked.Read(ref retryInitAt)) return;
            initializing = true;
            Task.Run(async delegate
            {
                try
                {
                    manager = await AwaitWinRt(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
                    if (manager != null)
                    {
                        manager.SessionsChanged += delegate { RefreshSession(); };
                        RefreshSession();
                    }
                }
                catch { }
                finally
                {
                    initialized = manager != null;
                    if (!initialized) Interlocked.Exchange(ref retryInitAt, DateTime.UtcNow.AddSeconds(5).Ticks);
                    initializing = false;
                }
            });
        }

        private void RefreshSession()
        {
            try
            {
                if (manager == null) return;
                var list = manager.GetSessions();
                GlobalSystemMediaTransportControlsSession found = null;
                for (int i = 0; i < list.Count; i++)
                {
                    var s = list[i];
                    string appId = s.SourceAppUserModelId ?? "";
                    if (appId.IndexOf("MusicFree", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        found = s;
                        break;
                    }
                }

                lock (sessionLock)
                {
                    if (object.ReferenceEquals(found, session)) return;
                    if (session != null)
                    {
                        try { session.MediaPropertiesChanged -= MediaChanged; } catch { }
                    }
                    session = found;
                    cachedTitle = "";
                    if (session != null)
                    {
                        session.MediaPropertiesChanged += MediaChanged;
                        RefreshTitleAsync(session);
                    }
                }
            }
            catch { }
        }

        private void MediaChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
        {
            if (object.ReferenceEquals(sender, session)) RefreshTitleAsync(sender);
        }

        private void RefreshTitleAsync(GlobalSystemMediaTransportControlsSession target)
        {
            if (target == null) return;
            int version = Interlocked.Increment(ref titleVersion);
            Task.Run(async delegate
            {
                try
                {
                    var props = await AwaitWinRt(target.TryGetMediaPropertiesAsync());
                    if (props != null && version == Volatile.Read(ref titleVersion) && object.ReferenceEquals(target, session))
                        cachedTitle = (props.Title ?? "").Trim();
                }
                catch { }
            });
        }

        public bool TryRead(out SmtcSnapshot snap)
        {
            snap = null;
            EnsureInit();
            if (!initialized || manager == null) return false;

            long nowTicks = DateTime.UtcNow.Ticks;
            if (session == null && (nowTicks - lastSessionScanTicks) > TimeSpan.FromSeconds(1.5).Ticks)
            {
                lastSessionScanTicks = nowTicks;
                RefreshSession();
            }

            GlobalSystemMediaTransportControlsSession s = session;
            if (s == null) return false;

            try
            {
                var info = s.GetPlaybackInfo();
                var tl = s.GetTimelineProperties();
                if (info == null || tl == null) return false;

                double endSec = tl.EndTime.TotalSeconds;
                bool playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                double spd = (info.PlaybackRate.HasValue && info.PlaybackRate.Value > 0.1) ? info.PlaybackRate.Value : 1.0;
                double pos = tl.Position.TotalSeconds;
                if (playing && tl.LastUpdatedTime.Year > 2000)
                {
                    double age = Math.Max(0.0, (DateTimeOffset.UtcNow - tl.LastUpdatedTime).TotalSeconds);
                    pos += age * spd;
                }
                if (endSec > 0 && pos > endSec) pos = endSec;
                if (pos < 0) pos = 0;

                snap = new SmtcSnapshot
                {
                    Available = true,
                    CanSeek = info.Controls != null && info.Controls.IsPlaybackPositionEnabled,
                    Playing = playing,
                    PositionSeconds = pos,
                    DurationSeconds = endSec,
                    Rate = spd,
                    Title = cachedTitle
                };
                return true;
            }
            catch
            {
                lock (sessionLock)
                {
                    if (object.ReferenceEquals(s, session))
                    {
                        try { s.MediaPropertiesChanged -= MediaChanged; } catch { }
                        session = null;
                        cachedTitle = "";
                    }
                }
                return false;
            }
        }

        public async Task<bool> TrySeekAsync(double targetSeconds, string title)
        {
            var target = session;
            if (target == null || !MatchesMedia(cachedTitle, title)) return false;
            try
            {
                var info = target.GetPlaybackInfo();
                if (info == null || info.Controls == null || !info.Controls.IsPlaybackPositionEnabled) return false;
                long ticks = TimeSpan.FromSeconds(Math.Max(0, targetSeconds)).Ticks;
                var operation = target.TryChangePlaybackPositionAsync(ticks);
                var result = AwaitWinRt(operation);
                if (await Task.WhenAny(result, Task.Delay(1800)) != result)
                {
                    try { operation.Cancel(); } catch { }
                    return false;
                }
                return await result && object.ReferenceEquals(target, session);
            }
            catch { return false; }
        }
    }

    // A single worker serializes commands. While a request is running only the last
    // destination survives. Completion of an old request cannot reset a newer preview.
    internal sealed class SeekQueue
    {
        private bool busy;
        private int generation;
        private Func<Task<bool>> pending;
        private Action<bool> complete;

        public void Clear()
        {
            generation++;
            pending = null;
            complete = null;
        }

        public async void Submit(Func<Task<bool>> send, Action<bool> done)
        {
            generation++;
            pending = send;
            complete = done;
            if (busy) return;
            busy = true;
            try
            {
                while (pending != null)
                {
                    var request = pending;
                    var callback = complete;
                    pending = null;
                    complete = null;
                    int ticket = generation;
                    bool ok;
                    try { ok = await request(); } catch { ok = false; }
                    if (ticket == generation && callback != null) callback(ok);
                }
            }
            finally { busy = false; }
        }
    }

    private static bool MatchesMedia(string title, string raw)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(raw)) return false;
        return string.Equals(title.Trim(), raw.Trim(), StringComparison.OrdinalIgnoreCase)
            || string.Equals(LyricService.CleanDisplayTitle(title), LyricService.CleanDisplayTitle(raw),
                             StringComparison.OrdinalIgnoreCase);
    }

    // -------------------------------------------------------------------------
    // Interactive Click & Drag Progress Bar Overlay (Zero-Touch Native Seek)
    // -------------------------------------------------------------------------
    internal sealed class SeekBarForm : Form
    {
        private readonly MusicFreeMiniApp app;
        public bool Hovering;
        public bool Dragging;
        public bool RaisedToTop;

        private double currentRatio;
        private double hoverRatio = -1.0;
        private double dragRatio;
        private double lastCommittedRatio = -1.0;
        private double durationSec;
        private Color bgColor = Color.FromArgb(12, 12, 12);
        private Color accentColor = Color.FromArgb(167, 139, 250);
        private long lastLiveSeekMs;
        private long lastHoverEventMs;
        private Font timeFont;
        private int cachedFontHeight;

        public SeekBarForm(MusicFreeMiniApp owner)
        {
            app = owner;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = bgColor;
            Opacity = 0.01;
            Cursor = Cursors.Hand;
            ContextMenuStrip = app.menu;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

            MouseEnter += delegate
            {
                if (app.menu.Visible) return;
                Hovering = true;
                lastHoverEventMs = app.ElapsedMs;
                UpdateVisualMode();
            };

            MouseLeave += delegate
            {
                if (!Dragging)
                {
                    Hovering = false;
                    hoverRatio = -1.0;
                    UpdateVisualMode();
                }
            };

            MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left || !app.CanSeekNow()) return;
                Dragging = true;
                Hovering = true;
                Capture = true;
                dragRatio = RatioFromX(e.X);
                hoverRatio = dragRatio;
                currentRatio = dragRatio;
                lastCommittedRatio = dragRatio;
                lastLiveSeekMs = app.ElapsedMs;
                app.OnSeekPreview(dragRatio, false);
                app.CommitSeek(dragRatio);
                UpdateVisualMode();
            };

            MouseMove += delegate(object s, MouseEventArgs e)
            {
                double r = RatioFromX(e.X);
                hoverRatio = r;
                lastHoverEventMs = app.ElapsedMs;
                if (!Hovering && !app.menu.Visible)
                {
                    Hovering = true;
                    UpdateVisualMode();
                }
                if (Dragging)
                {
                    dragRatio = r;
                    currentRatio = r;
                    app.OnSeekPreview(dragRatio, false);
                    long now = app.ElapsedMs;
                    if (now - lastLiveSeekMs >= 110 && Math.Abs(dragRatio - lastCommittedRatio) >= 0.002)
                    {
                        lastLiveSeekMs = now;
                        lastCommittedRatio = dragRatio;
                        app.CommitSeek(dragRatio);
                    }
                }
                Invalidate();
            };

            MouseUp += delegate(object s, MouseEventArgs e)
            {
                if (!Dragging) return;
                dragRatio = RatioFromX(e.X);
                currentRatio = dragRatio;
                Dragging = false;
                Capture = false;
                app.OnSeekPreview(dragRatio, true);
                if (Math.Abs(dragRatio - lastCommittedRatio) > 0.00001 || (app.ElapsedMs - lastLiveSeekMs) >= 120)
                {
                    lastCommittedRatio = dragRatio;
                    app.CommitSeek(dragRatio);
                }
                Hovering = ClientRectangle.Contains(PointToClient(Cursor.Position));
                if (!Hovering) hoverRatio = -1.0;
                UpdateVisualMode();
            };

            MouseCaptureChanged += delegate
            {
                if (Dragging && !Capture)
                {
                    Dragging = false;
                    app.OnSeekPreview(dragRatio, true);
                    if (Math.Abs(dragRatio - lastCommittedRatio) > 0.00001)
                    {
                        lastCommittedRatio = dragRatio;
                        app.CommitSeek(dragRatio);
                    }
                    Hovering = ClientRectangle.Contains(PointToClient(Cursor.Position));
                    if (!Hovering) hoverRatio = -1.0;
                    UpdateVisualMode();
                }
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return cp;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && timeFont != null)
            {
                timeFont.Dispose();
                timeFont = null;
            }
            base.Dispose(disposing);
        }

        private float TrackLeftPx { get { return Width * (104.7f - 98.0f) / 174.0f; } }
        private float TrackRightPx { get { return Width * (264.7f - 98.0f) / 174.0f; } }

        private double RatioFromX(int x)
        {
            float left = TrackLeftPx;
            float span = Math.Max(1f, TrackRightPx - left);
            double r = (x - left) / span;
            if (r < 0.0) return 0.0;
            if (r > 1.0) return 1.0;
            return r;
        }

        private void UpdateVisualMode()
        {
            bool active = Hovering || Dragging;
            if (active)
            {
                // Paint interactive bar while still transparent so first opaque frame has zero flicker
                Invalidate();
                Update();
                if (Opacity < 0.99) Opacity = 1.0;
                if (!app.menu.Visible)
                    SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            else
            {
                if (Opacity > 0.02) Opacity = 0.01;
                Invalidate();
            }
        }

        public void SetBackdrop(Color c)
        {
            if (c.R < 45 && c.G < 45 && c.B < 52 && Math.Abs(c.R - c.B) < 16)
            {
                if (bgColor != c)
                {
                    bgColor = c;
                    BackColor = c;
                    if (Hovering || Dragging) Invalidate();
                }
            }
        }

        public void SetAccent(Color c)
        {
            if (accentColor != c)
            {
                accentColor = c;
                if (Hovering || Dragging) Invalidate();
            }
        }

        public void UpdateProgress(double posSec, double durSec)
        {
            durationSec = durSec > 1.0 ? durSec : 0.0;
            if (Dragging) return;
            double r = durationSec > 1.0 ? Math.Max(0.0, Math.Min(1.0, posSec / durationSec)) : 0.0;
            if (Math.Abs(r - currentRatio) > 0.002)
            {
                currentRatio = r;
                if (Hovering) Invalidate();
            }
        }

        public void Sync(Rect r)
        {
            RaisedToTop = false;
            if (Dragging) return;
            if (!app.seekEnabled || r.Top < app.monitor.Top || !IsWindowVisible(app.mini))
            {
                if (Visible)
                {
                    Hovering = false;
                    hoverRatio = -1.0;
                    if (Opacity > 0.02) Opacity = 0.01;
                    Hide();
                }
                return;
            }

            if (app.menu.Visible && Hovering)
            {
                Hovering = false;
                hoverRatio = -1.0;
                if (Opacity > 0.02) Opacity = 0.01;
            }
            else if (Hovering && !Dragging && Visible && (app.ElapsedMs - lastHoverEventMs) > 250 && !Bounds.Contains(Cursor.Position))
            {
                Hovering = false;
                hoverRatio = -1.0;
                UpdateVisualMode();
            }

            Rectangle rect = app.CalcSeekRect(r.Left, r.Top);
            if (Bounds != rect)
            {
                SetWindowPos(Handle, IntPtr.Zero, rect.X, rect.Y, rect.Width, rect.Height, SWP_NOZORDER | SWP_NOACTIVATE);
            }
            if (!Visible)
            {
                Show();
                SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                RaisedToTop = true;
            }
            else if (!app.menu.Visible)
            {
                Point mid = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 4);
                if (GetAncestor(WindowFromPoint(mid), GA_ROOT) == app.mini)
                {
                    SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                    RaisedToTop = true;
                }
            }
        }

        private static GraphicsPath RoundedCapsule(float x, float y, float w, float h)
        {
            GraphicsPath gp = new GraphicsPath();
            float d = Math.Min(h, Math.Max(1f, w));
            if (w <= d)
            {
                gp.AddEllipse(x, y, Math.Max(1f, w), Math.Max(1f, h));
                return gp;
            }
            gp.AddArc(x, y, d, h, 90f, 180f);
            gp.AddArc(x + w - d, y, d, h, 270f, 180f);
            gp.CloseFigure();
            return gp;
        }

        private static string FormatTime(double sec)
        {
            if (sec < 0) sec = 0;
            int total = (int)Math.Round(sec);
            return string.Format("{0}:{1:00}", total / 60, total % 60);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(bgColor);
            if (!Hovering && !Dragging) return;
            if (Width < 30 || Height < 12) return;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            float left = TrackLeftPx;
            float right = TrackRightPx;
            float trackW = Math.Max(8f, right - left);
            float centerY = Height * (87.3f - 80.0f) / 30.0f;
            float trackH = Math.Max(4f, Height * (Dragging ? 6.0f : 5.4f) / 30.0f);
            float trackY = centerY - trackH * 0.5f;

            // 1) Base track
            using (GraphicsPath trackPath = RoundedCapsule(left, trackY, trackW, trackH))
            using (SolidBrush trackBr = new SolidBrush(Color.FromArgb(56, 56, 66)))
            {
                g.FillPath(trackBr, trackPath);
            }

            // 2) Hover preview ghost fill (when hovering ahead of current position)
            double activeRatio = Dragging ? dragRatio : currentRatio;
            if (!Dragging && hoverRatio >= 0.0 && hoverRatio > activeRatio)
            {
                float hw = Math.Max(trackH, (float)(trackW * hoverRatio));
                using (GraphicsPath hPath = RoundedCapsule(left, trackY, hw, trackH))
                using (SolidBrush hBr = new SolidBrush(Color.FromArgb(65, accentColor)))
                {
                    g.FillPath(hBr, hPath);
                }
            }

            // 3) Filled progress bar with smooth lavender gradient
            float fillW = Math.Max(trackH, (float)(trackW * activeRatio));
            if (activeRatio <= 0.002) fillW = 0f;
            if (fillW > 0.5f)
            {
                using (GraphicsPath fillPath = RoundedCapsule(left, trackY, fillW, trackH))
                using (LinearGradientBrush fillBr = new LinearGradientBrush(
                    new RectangleF(left, trackY, Math.Max(2f, fillW), trackH),
                    Color.FromArgb(143, 120, 209),
                    accentColor,
                    LinearGradientMode.Horizontal))
                {
                    g.FillPath(fillBr, fillPath);
                }
            }

            // 4) Glowing draggable thumb knob
            float knobX = left + (float)(trackW * activeRatio);
            float knobR = Math.Max(4f, Height * (Dragging ? 4.2f : 3.6f) / 30.0f);
            if (Dragging)
            {
                using (SolidBrush halo = new SolidBrush(Color.FromArgb(72, accentColor)))
                    g.FillEllipse(halo, knobX - knobR * 1.48f, centerY - knobR * 1.48f, knobR * 2.96f, knobR * 2.96f);
            }
            using (SolidBrush knobFill = new SolidBrush(Color.FromArgb(248, 245, 255)))
            using (Pen knobBorder = new Pen(accentColor, Math.Max(1.2f, Height / 22f)))
            {
                g.FillEllipse(knobFill, knobX - knobR, centerY - knobR, knobR * 2f, knobR * 2f);
                g.DrawEllipse(knobBorder, knobX - knobR, centerY - knobR, knobR * 2f, knobR * 2f);
            }

            // 5) Crisp time preview label right below the progress bar
            if (durationSec > 1.0)
            {
                if (timeFont == null || cachedFontHeight != Height)
                {
                    if (timeFont != null) timeFont.Dispose();
                    timeFont = new Font("Segoe UI", Math.Max(9.0f, Height * 9.2f / 30f), FontStyle.Regular, GraphicsUnit.Pixel);
                    cachedFontHeight = Height;
                }
                double showSec = (Dragging ? dragRatio : (hoverRatio >= 0.0 ? hoverRatio : currentRatio)) * durationSec;
                string label = FormatTime(showSec) + " / " + FormatTime(durationSec);
                Color textCol = Dragging ? Color.FromArgb(224, 212, 255) : Color.FromArgb(166, 168, 182);
                int labelTop = (int)Math.Ceiling(centerY + knobR + Height * 1.5f / 30f);
                int labelH = Math.Max(12, Height - labelTop);
                TextFormatFlags tf = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
                TextRenderer.DrawText(g, label, timeFont, new Rectangle(0, labelTop, Width, labelH), textCol, tf);
            }
        }
    }

    // -------------------------------------------------------------------------
    // Native C# Lyrics Fetcher & KRC Decryptor + Local Disk Cache
    // -------------------------------------------------------------------------
    internal static class LyricService
    {
        private static readonly byte[] KrcKey = new byte[]
        {
            0x40, 0x47, 0x61, 0x77, 0x5E, 0x32, 0x74, 0x47,
            0x51, 0x36, 0x31, 0x2D, 0xCE, 0xD2, 0x6E, 0x69
        };

        private static readonly Regex NonAlphaNum = new Regex(@"[^\u4e00-\u9fffa-z0-9]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex BracketSplit = new Regex(@"[(（\[]", RegexOptions.Compiled);
        private static readonly Regex ArtistSplit = new Regex(@"[,、/&]+", RegexOptions.Compiled);
        private static readonly Regex LiveRegex = new Regex(@"live|现场|演唱会|remix", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex BadVersionRegex = new Regex(@"伴奏|翻唱|加速|纯音乐|DJ版|降调|升调|朗诵|铃声", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex KrcTagCountRegex = new Regex(@"<\d+,\d+,\d+>", RegexOptions.Compiled);
        private static readonly Regex KrcLineHeadRegex = new Regex(@"^\[\d+,\d+\]", RegexOptions.Compiled);
        private static readonly Regex KrcWordRegex = new Regex(@"<(\d+),(\d+),\d+>([^<]+)", RegexOptions.Compiled);
        private static readonly Regex LrcMetaLineRegex = new Regex(@"^\s*[\u4e00-\u9fffA-Za-z]{1,6}[:：]\s*$", RegexOptions.Compiled);
        private static readonly Regex VocalPrefixRegex = new Regex(@"^\s*(男|女|合)[:：]\s*", RegexOptions.Compiled);
        private static readonly Regex VocalTokenRegex = new Regex(@"^(男|女|合)([:：]\s*|\s+)$", RegexOptions.Compiled);
        private static readonly Regex BracketStripRegex = new Regex(@"\[[^\]]+\]", RegexOptions.Compiled);
        private static readonly Regex LrcTimeRegex = new Regex(@"\[(\d+):(\d+(?:\.\d+)?)\]", RegexOptions.Compiled);
        private static readonly Regex CreditLineRegex = new Regex(@"^\s*(作词|作曲|编曲|制作人|混音|母带|和声|录音|吉他|贝斯|鼓|弦乐|监制|词|曲|OP|SP)\s*[:：]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex TitleBannerRegex = new Regex(@"^.{1,36}\s[-—–]\s.{1,36}$", RegexOptions.Compiled);
        private static readonly Regex BookTitleRegex = new Regex(@"《([^《》]{1,40})》", RegexOptions.Compiled);
        private static readonly Regex DecorTagRegex = new Regex(@"【[^】]*】|\[[^\]]*\]|（[^）]*）|\([^)]*\)|[“”""'‘’].*?[“”""'‘’]", RegexOptions.Compiled);

        static LyricService()
        {
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            }
            catch { }
        }

        public static string CachePathFor(string songKey)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(songKey.ToLowerInvariant()));
                StringBuilder sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++) sb.Append(hash[i].ToString("x2"));
                return Path.Combine(CacheDir, sb.ToString() + ".lrcache");
            }
        }

        public static SongLyricData TryLoadCache(string songKey)
        {
            try
            {
                string path = CachePathFor(songKey);
                if (!File.Exists(path)) return null;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                if (lines.Length < 2 || !lines[0].StartsWith("#META ")) return null;

                double dur = 0.0;
                double offset = 0.0;
                string[] parts = lines[0].Substring(6).Split(' ');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (parts[i].StartsWith("duration="))
                        double.TryParse(parts[i].Substring(9), NumberStyles.Float, CultureInfo.InvariantCulture, out dur);
                    else if (parts[i].StartsWith("offset="))
                        double.TryParse(parts[i].Substring(7), NumberStyles.Float, CultureInfo.InvariantCulture, out offset);
                }

                StringBuilder raw = new StringBuilder();
                for (int i = 1; i < lines.Length; i++)
                {
                    if (i > 1) raw.Append('\n');
                    raw.Append(lines[i]);
                }

                string rawText = raw.ToString();
                SortedList<double, Verse> parsed = ParseLyrics(rawText);
                if (parsed.Count == 0) return null;

                return new SongLyricData
                {
                    Lines = parsed,
                    Duration = dur,
                    Offset = offset,
                    RawText = rawText,
                    FromCache = true
                };
            }
            catch
            {
                return null;
            }
        }

        public static void SaveCache(string songKey, SongLyricData data)
        {
            try
            {
                if (data == null || string.IsNullOrEmpty(data.RawText)) return;
                Directory.CreateDirectory(CacheDir);
                string path = CachePathFor(songKey);
                string header = string.Format(
                    CultureInfo.InvariantCulture,
                    "#META duration={0:F2} offset={1:F2}",
                    data.Duration,
                    data.Offset);
                File.WriteAllText(path, header + "\n" + data.RawText, Encoding.UTF8);
            }
            catch { }
        }

        public static void DeleteCache(string songKey)
        {
            try
            {
                string path = CachePathFor(songKey);
                if (File.Exists(path)) File.Delete(path);
            }
            catch { }
        }

        public static SongLyricData Fetch(string title, string artist, double knownDurationSec, string qqMid, bool forceRefresh)
        {
            string songKey = title + "|" + artist;
            if (!forceRefresh)
            {
                SongLyricData cached = TryLoadCache(songKey);
                if (cached != null && (knownDurationSec <= 10 || cached.Duration <= 10 ||
                    Math.Abs(knownDurationSec - cached.Duration) <= 5.0)) return cached;
            }

            double foundDuration = knownDurationSec;
            string raw = FetchFromKugou(title, artist, knownDurationSec, out foundDuration);

            if (string.IsNullOrEmpty(raw) && !string.IsNullOrEmpty(qqMid) && Regex.IsMatch(qqMid, "^[A-Za-z0-9]+$"))
            {
                raw = FetchFromQQ(qqMid);
            }

            if (string.IsNullOrEmpty(raw)) return null;

            SortedList<double, Verse> parsed = ParseLyrics(raw);
            if (parsed.Count == 0) return null;

            SongLyricData result = new SongLyricData
            {
                Lines = parsed,
                Duration = foundDuration > 0 ? foundDuration : knownDurationSec,
                Offset = 0.0,
                RawText = raw,
                FromCache = false
            };

            SaveCache(songKey, result);
            return result;
        }

        private static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return NonAlphaNum.Replace(text.ToLowerInvariant(), "");
        }

        // The limit applies after decompression, even without a Content-Length header.
        internal static string ReadLimitedUtf8(Stream input, int limit)
        {
            byte[] buffer = new byte[8192];
            using (var output = new MemoryStream())
            {
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (output.Length + n > limit)
                        throw new InvalidDataException("Lyric response exceeds size limit.");
                    output.Write(buffer, 0, n);
                }
                output.Position = 0;
                using (var reader = new StreamReader(output, Encoding.UTF8))
                    return reader.ReadToEnd();
            }
        }

        private static string HttpGet(string url, string referer)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = 5000;
            req.ReadWriteTimeout = 5000;
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
            if (!string.IsNullOrEmpty(referer)) req.Referer = referer;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;

            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream stream = resp.GetResponseStream())
            {
                return ReadLimitedUtf8(stream, 4 * 1024 * 1024);
            }
        }

        public static string CleanDisplayTitle(string rawTitle)
        {
            if (string.IsNullOrEmpty(rawTitle)) return "";
            Match bm = BookTitleRegex.Match(rawTitle);
            if (bm.Success)
            {
                string inner = bm.Groups[1].Value.Trim();
                if (!string.IsNullOrEmpty(inner)) return inner;
            }
            return rawTitle.Trim();
        }

        private static string FetchFromKugou(string song, string artist, double knownDurationSec, out double matchedDurationSec)
        {
            matchedDurationSec = knownDurationSec;
            string rawSong = (song ?? "").Trim();
            string cleanName = BracketSplit.Split(rawSong)[0].Trim();
            if (string.IsNullOrEmpty(cleanName)) cleanName = rawSong;
            if (string.IsNullOrEmpty(cleanName)) return "";

            List<string> artists = new List<string>();
            if (!string.IsNullOrEmpty(artist))
            {
                string[] parts = ArtistSplit.Split(artist);
                for (int i = 0; i < parts.Length; i++)
                {
                    string a = parts[i].Trim();
                    if (!string.IsNullOrEmpty(a)) artists.Add(a);
                }
            }

            List<string> queries = new List<string>();
            if (artists.Count > 0)
            {
                AddUnique(queries, string.Join(" ", artists.ToArray()) + " - " + cleanName);
                AddUnique(queries, string.Join("、", artists.ToArray()) + " - " + cleanName);
                AddUnique(queries, artists[0] + " - " + cleanName);
            }
            AddUnique(queries, cleanName);

            int durationMs = knownDurationSec > 10.0 ? (int)Math.Round(knownDurationSec * 1000.0) : 0;
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = 8 * 1024 * 1024;

            // Pass 1: Standard exact artist + song KRC search
            for (int q = 0; q < queries.Count; q++)
            {
                try
                {
                    string res = SearchAndDownloadKugou(serializer, queries[q], cleanName, artists, durationMs, true, out matchedDurationSec);
                    if (!string.IsNullOrEmpty(res)) return res;
                }
                catch { }
            }

            // Pass 1.5: Smart fallback for Bilibili / decorated titles like "【Hi-Res】《最长的电影》-周杰伦-..."
            Match book = BookTitleRegex.Match(rawSong);
            string stripped = DecorTagRegex.Replace(rawSong, " ").Trim();
            string smartName = book.Success ? book.Groups[1].Value.Trim() : "";
            List<string> smartArtists = new List<string>();

            if (!string.IsNullOrEmpty(smartName))
            {
                string rest = DecorTagRegex.Replace(rawSong.Replace(book.Value, " "), " ");
                string[] segs = Regex.Split(rest, @"[-—–|/\s]+");
                for (int i = 0; i < segs.Length; i++)
                {
                    string tok = segs[i].Trim();
                    if (tok.Length >= 2 && tok.Length <= 16 && !Regex.IsMatch(tok, @"^(无损|音质|高清|纯享|完整版|歌词|MV|4K|HiRes|Hi-Res|FLAC)$", RegexOptions.IgnoreCase))
                    {
                        smartArtists.Add(tok);
                        break;
                    }
                }
            }
            else if (stripped.IndexOf('-') > 0)
            {
                string[] parts = stripped.Split(new char[] { '-', '—', '–' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    smartName = parts[0].Trim();
                    string maybeArtist = parts[1].Trim();
                    if (maybeArtist.Length >= 2 && maybeArtist.Length <= 16) smartArtists.Add(maybeArtist);
                }
            }

            if (!string.IsNullOrEmpty(smartName))
            {
                List<string> smartQueries = new List<string>();
                if (smartArtists.Count > 0) AddUnique(smartQueries, smartArtists[0] + " - " + smartName);
                AddUnique(smartQueries, smartName);
                for (int q = 0; q < smartQueries.Count; q++)
                {
                    try
                    {
                        List<string> checkArtists = (q == 0 && smartArtists.Count > 0) ? smartArtists : new List<string>();
                        string res = SearchAndDownloadKugou(serializer, smartQueries[q], smartName, checkArtists, durationMs, true, out matchedDurationSec);
                        if (!string.IsNullOrEmpty(res)) return res;
                    }
                    catch { }
                }
            }

            // Pass 2: Fallback to Kugou standard LRC
            for (int q = 0; q < Math.Min(2, queries.Count); q++)
            {
                try
                {
                    string res = SearchAndDownloadKugou(serializer, queries[q], cleanName, artists, durationMs, false, out matchedDurationSec);
                    if (!string.IsNullOrEmpty(res)) return res;
                }
                catch { }
            }

            return "";
        }

        private static void AddUnique(List<string> list, string item)
        {
            if (!string.IsNullOrEmpty(item) && !list.Contains(item)) list.Add(item);
        }

        private static string SearchAndDownloadKugou(
            JavaScriptSerializer serializer,
            string keyword,
            string cleanName,
            List<string> artists,
            int durationMs,
            bool wantKrc,
            out double matchedDurationSec)
        {
            matchedDurationSec = durationMs > 0 ? durationMs / 1000.0 : 0.0;
            string url = "https://lyrics.kugou.com/search?ver=1&man=yes&client=pc&keyword=" + Uri.EscapeDataString(keyword);
            if (durationMs > 0) url += "&duration=" + durationMs;

            string json = HttpGet(url, null);
            Dictionary<string, object> root = serializer.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null || !root.ContainsKey("candidates")) return "";
            object[] rawCands = root["candidates"] as object[];
            if (rawCands == null || rawCands.Length == 0) return "";

            List<Dictionary<string, object>> cands = new List<Dictionary<string, object>>();
            for (int i = 0; i < rawCands.Length; i++)
            {
                Dictionary<string, object> c = rawCands[i] as Dictionary<string, object>;
                if (c != null) cands.Add(c);
            }

            if (durationMs > 0)
            {
                cands.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
                {
                    int da = Math.Abs(ReadInt(a, "duration") - durationMs);
                    int db = Math.Abs(ReadInt(b, "duration") - durationMs);
                    return da.CompareTo(db);
                });
            }
            else
            {
                // Prefer full-length songs (>= 90s) over 30s ringtone/chorus clips!
                bool hasFullTrack = false;
                for (int i = 0; i < cands.Count; i++)
                {
                    if (ReadInt(cands[i], "duration") >= 90000) { hasFullTrack = true; break; }
                }
                cands.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
                {
                    int da = ReadInt(a, "duration");
                    int db = ReadInt(b, "duration");
                    if (hasFullTrack)
                    {
                        bool fa = da >= 90000 && da <= 600000;
                        bool fb = db >= 90000 && db <= 600000;
                        if (fa != fb) return fb.CompareTo(fa);
                    }
                    int sc = ReadInt(b, "score").CompareTo(ReadInt(a, "score"));
                    if (sc != 0) return sc;
                    return db.CompareTo(da);
                });
            }

            string normName = Normalize(cleanName);
            bool songWantsLive = LiveRegex.IsMatch(cleanName);
            bool anyFullInList = false;
            if (durationMs <= 0)
            {
                for (int i = 0; i < cands.Count; i++)
                {
                    if (ReadInt(cands[i], "duration") >= 90000) { anyFullInList = true; break; }
                }
            }

            int tried = 0;
            for (int i = 0; i < cands.Count && tried < 8; i++)
            {
                Dictionary<string, object> entry = cands[i];
                int candDur = ReadInt(entry, "duration");
                if (durationMs > 0 && Math.Abs(candDur - durationMs) > 4500) continue;
                if (durationMs <= 0 && anyFullInList && candDur > 0 && candDur < 75000) continue;

                string candSong = ReadStr(entry, "song");
                string candSinger = ReadStr(entry, "singer");
                string normCandSong = Normalize(candSong);
                string normCandSinger = Normalize(candSinger);

                if (!string.IsNullOrEmpty(normName) && normCandSong.IndexOf(normName, StringComparison.Ordinal) < 0 && normName.IndexOf(normCandSong, StringComparison.Ordinal) < 0)
                    continue;

                if (artists.Count > 0)
                {
                    bool anyArtistMatched = false;
                    bool allArtistMatched = true;
                    for (int a = 0; a < artists.Count; a++)
                    {
                        string na = Normalize(artists[a]);
                        if (string.IsNullOrEmpty(na)) continue;
                        if (normCandSinger.IndexOf(na, StringComparison.Ordinal) >= 0) anyArtistMatched = true;
                        else allArtistMatched = false;
                    }
                    if (artists.Count <= 2 && !allArtistMatched && !anyArtistMatched) continue;
                    if (!anyArtistMatched) continue;
                }

                if (LiveRegex.IsMatch(candSong) && !songWantsLive) continue;
                if (BadVersionRegex.IsMatch(candSong)) continue;

                string id = ReadStr(entry, "id");
                string accessKey = ReadStr(entry, "accesskey");
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(accessKey)) continue;

                tried++;
                string fmt = wantKrc ? "krc" : "lrc";
                string dlUrl = "https://lyrics.kugou.com/download?ver=1&client=pc&id=" + Uri.EscapeDataString(id)
                    + "&accesskey=" + Uri.EscapeDataString(accessKey) + "&fmt=" + fmt + "&charset=utf8";
                string dlJson = HttpGet(dlUrl, null);
                Dictionary<string, object> dlRoot = serializer.DeserializeObject(dlJson) as Dictionary<string, object>;
                if (dlRoot == null) continue;
                string contentB64 = ReadStr(dlRoot, "content");
                if (string.IsNullOrEmpty(contentB64)) continue;

                byte[] rawBytes = Convert.FromBase64String(contentB64);
                if (wantKrc)
                {
                    string krc = DecodeKrc(rawBytes);
                    if (string.IsNullOrEmpty(krc)) continue;
                    if (!songWantsLive && FirstLyricLooksLive(krc)) continue;
                    if (KrcTagCountRegex.Matches(krc).Count <= 10) continue;

                    StringBuilder kept = new StringBuilder();
                    string[] rows = krc.Split('\n');
                    int keptRows = 0;
                    for (int r = 0; r < rows.Length; r++)
                    {
                        string row = rows[r].TrimEnd('\r');
                        if (KrcLineHeadRegex.IsMatch(row))
                        {
                            if (kept.Length > 0) kept.Append('\n');
                            kept.Append(row);
                            keptRows++;
                        }
                    }
                    if (durationMs <= 0 && anyFullInList && keptRows < 10) continue;
                    if (kept.Length > 0)
                    {
                        if (candDur > 10000) matchedDurationSec = candDur / 1000.0;
                        return kept.ToString();
                    }
                }
                else
                {
                    string lrc = Encoding.UTF8.GetString(rawBytes);
                    if (LrcTimeRegex.Matches(lrc).Count > 5)
                    {
                        if (candDur > 10000) matchedDurationSec = candDur / 1000.0;
                        return lrc;
                    }
                }
            }

            return "";
        }

        private static bool FirstLyricLooksLive(string krc)
        {
            string[] rows = krc.Split('\n');
            for (int i = 0; i < rows.Length; i++)
            {
                if (KrcLineHeadRegex.IsMatch(rows[i]))
                {
                    string plain = Regex.Replace(rows[i], @"<[^>]+>", "");
                    return Regex.IsMatch(plain, @"\(Live\)|（Live）|现场版", RegexOptions.IgnoreCase);
                }
            }
            return false;
        }

        private static string DecodeKrc(byte[] raw)
        {
            if (raw == null || raw.Length < 10) return "";
            if (raw[0] != (byte)'k' || raw[1] != (byte)'r' || raw[2] != (byte)'c' || raw[3] != (byte)'1')
                return "";

            int len = raw.Length - 4;
            byte[] xored = new byte[len];
            for (int i = 0; i < len; i++)
                xored[i] = (byte)(raw[i + 4] ^ KrcKey[i & 15]);

            // Zlib stream: 2-byte header (optionally +4 bytes if FDICT bit 0x20 set)
            int offset = 2;
            if ((xored[1] & 0x20) != 0) offset = 6;
            if (len <= offset) return "";

            using (MemoryStream input = new MemoryStream(xored, offset, len - offset))
            using (DeflateStream deflate = new DeflateStream(input, CompressionMode.Decompress))
            {
                return ReadLimitedUtf8(deflate, 2 * 1024 * 1024);
            }
        }

        private static string FetchFromQQ(string songMid)
        {
            try
            {
                string url = "https://c.y.qq.com/lyric/fcgi-bin/fcg_query_lyric_new.fcg?format=json&songmid=" + Uri.EscapeDataString(songMid);
                string json = HttpGet(url, "https://y.qq.com/");
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> root = serializer.DeserializeObject(json) as Dictionary<string, object>;
                if (root == null) return "";
                string lyricB64 = ReadStr(root, "lyric");
                if (string.IsNullOrEmpty(lyricB64)) return "";
                return Encoding.UTF8.GetString(Convert.FromBase64String(lyricB64));
            }
            catch
            {
                return "";
            }
        }

        private static int ReadInt(Dictionary<string, object> dict, string key)
        {
            object val;
            if (!dict.TryGetValue(key, out val) || val == null) return 0;
            int n;
            if (val is int) return (int)val;
            if (val is long) return (int)(long)val;
            return int.TryParse(val.ToString(), out n) ? n : 0;
        }

        private static string ReadStr(Dictionary<string, object> dict, string key)
        {
            object val;
            return (dict.TryGetValue(key, out val) && val != null) ? val.ToString() : "";
        }

        public static SortedList<double, Verse> ParseLyrics(string text)
        {
            SortedList<double, Verse> rawList = new SortedList<double, Verse>();
            if (string.IsNullOrEmpty(text)) return rawList;

            string[] lines = text.Split('\n');
            for (int li = 0; li < lines.Length; li++)
            {
                string line = lines[li];
                Match krcHead = Regex.Match(line, @"^\[(\d+),(\d+)\]");
                if (krcHead.Success)
                {
                    double lineStart = double.Parse(krcHead.Groups[1].Value, CultureInfo.InvariantCulture) / 1000.0;
                    Verse v = new Verse();
                    MatchCollection words = KrcWordRegex.Matches(line);
                    foreach (Match wm in words)
                    {
                        string w = WebUtility.HtmlDecode(wm.Groups[3].Value.TrimEnd('\r'));
                        if (v.Text.Length == 0 && VocalTokenRegex.IsMatch(w)) continue;
                        double wStart = lineStart + double.Parse(wm.Groups[1].Value, CultureInfo.InvariantCulture) / 1000.0;
                        double wDur = double.Parse(wm.Groups[2].Value, CultureInfo.InvariantCulture) / 1000.0;
                        v.Add(w, wStart, wDur);
                    }

                    if (LrcMetaLineRegex.IsMatch(v.Text) || CreditLineRegex.IsMatch(v.Text)) continue;
                    if (lineStart < 3.0 && TitleBannerRegex.IsMatch(v.Text.Trim())) continue;
                    if (v.Text.Length > 0)
                    {
                        int prefixLen = VocalPrefixRegex.Match(v.Text).Length;
                        if (prefixLen > 0)
                        {
                            v.Text = v.Text.Substring(prefixLen);
                            v.Starts.RemoveRange(0, prefixLen);
                            v.Ends.RemoveRange(0, prefixLen);
                        }
                        if (v.Text.Length == 0) continue;

                        for (int idx = v.Text.Length - 1; idx > 0; idx--)
                        {
                            char c = v.Text[idx];
                            if (char.IsWhiteSpace(c) || char.IsPunctuation(c))
                                v.Starts[idx] = v.Starts[idx - 1];
                        }

                        rawList[v.Starts[0]] = v;
                    }
                }
                else
                {
                    string plain = WebUtility.HtmlDecode(BracketStripRegex.Replace(line, "").Trim());
                    if (CreditLineRegex.IsMatch(plain)) continue;
                    MatchCollection stamps = LrcTimeRegex.Matches(line);
                    foreach (Match sm in stamps)
                    {
                        double sec = int.Parse(sm.Groups[1].Value, CultureInfo.InvariantCulture) * 60.0
                            + double.Parse(sm.Groups[2].Value, CultureInfo.InvariantCulture);
                        if (sec < 3.0 && TitleBannerRegex.IsMatch(plain)) continue;
                        Verse v = new Verse { Text = plain };
                        rawList[sec] = v;
                    }
                }
            }

            // Smart splitting of long timed lines for clean mini-window readability
            SortedList<double, Verse> splitList = new SortedList<double, Verse>();
            foreach (KeyValuePair<double, Verse> kv in rawList)
            {
                Verse v = kv.Value;
                if (v.Text.Length <= 14 || !v.HasTiming)
                {
                    splitList[kv.Key] = v;
                    continue;
                }

                int start = 0;
                while (start < v.Text.Length)
                {
                    int end = v.Text.Length;
                    if (end - start > 14)
                    {
                        int target = start + Math.Min(12, (end - start + 1) / 2);
                        double bestScore = double.MinValue;
                        int limit = Math.Min(start + 14, v.Text.Length - 4);
                        for (int i = start + 5; i <= limit; i++)
                        {
                            double gap = v.Starts[i] - v.Ends[i - 1];
                            double score = Math.Min(0.4, gap) - 0.035 * Math.Abs(i - target);
                            if (char.IsWhiteSpace(v.Text[i]) || char.IsWhiteSpace(v.Text[i - 1]) || char.IsPunctuation(v.Text[i - 1]))
                                score += 0.65;
                            if (char.IsLetter(v.Text[i]) && v.Text[i] < 128 && char.IsLetter(v.Text[i - 1]) && v.Text[i - 1] < 128)
                                score -= 1.0;
                            if (score > bestScore)
                            {
                                bestScore = score;
                                end = i;
                            }
                        }
                    }

                    int s = start;
                    int e = end;
                    while (s < e && char.IsWhiteSpace(v.Text[s])) s++;
                    while (e > s && char.IsWhiteSpace(v.Text[e - 1])) e--;
                    if (e > s)
                    {
                        Verse part = new Verse
                        {
                            Text = v.Text.Substring(s, e - s),
                            Starts = v.Starts.GetRange(s, e - s),
                            Ends = v.Ends.GetRange(s, e - s)
                        };
                        double key = (start == 0) ? kv.Key : part.Starts[0];
                        splitList[key] = part;
                    }
                    start = end;
                }
            }

            // Avoid premature line cut while previous last character is still ringing
            SortedList<double, Verse> finalList = new SortedList<double, Verse>();
            double prevLastStart = -1.0;
            foreach (KeyValuePair<double, Verse> kv in splitList)
            {
                Verse v = kv.Value;
                double key = kv.Key;
                if (v.HasTiming)
                {
                    double lastStart = v.Starts[v.Starts.Count - 1];
                    if (prevLastStart + 0.08 > key && prevLastStart + 0.08 - key < 0.45 && lastStart > prevLastStart + 0.08)
                        key = prevLastStart + 0.08;
                    prevLastStart = lastStart;
                }
                finalList[key] = v;
            }

            return finalList;
        }
    }

    // -------------------------------------------------------------------------
    // Transition Placeholder Card (matches MusicFree mini window #111111)
    // -------------------------------------------------------------------------
    internal sealed class WelcomeForm : Form
    {
        public string SongTitle = "";
        public string Artist = "";
        public bool Live;
        public double Elapsed;
        public double Duration;

        public WelcomeForm()
        {
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(17, 17, 17);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return cp;
            }
        }

        public void SetTime(double seconds, double length)
        {
            bool changed = !Live || (int)(Elapsed * 4.0) != (int)(seconds * 4.0);
            Elapsed = seconds;
            Duration = length;
            Live = true;
            if (changed) Invalidate();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Height < 20 || Width < 40) return;
            using (GraphicsPath path = new GraphicsPath())
            {
                int d = Height / 3;
                path.AddArc(0, 0, d, d, 180f, 90f);
                path.AddArc(Width - d, 0, d, d, 270f, 90f);
                path.AddArc(Width - d, Height - d, d, d, 0f, 90f);
                path.AddArc(0, Height - d, d, d, 90f, 90f);
                path.CloseFigure();
                Region old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Height / 120f;

            using (SolidBrush circle = new SolidBrush(Color.FromArgb(34, 30, 48)))
            using (Pen accent = new Pen(Color.FromArgb(167, 139, 250), 4f * s))
            {
                g.FillEllipse(circle, 17f * s, 24f * s, 72f * s, 72f * s);
                accent.StartCap = LineCap.Round;
                accent.EndCap = LineCap.Round;
                int[] bars = new int[] { 7, 14, 21, 14, 7 };
                for (int i = 0; i < bars.Length; i++)
                {
                    float x = (37 + i * 8) * s;
                    g.DrawLine(accent, x, (60 - bars[i]) * s, x, (60 + bars[i]) * s);
                }

                if (Live && Duration > 0)
                {
                    using (Pen track = new Pen(Color.FromArgb(46, 46, 46), 5f * s))
                    {
                        track.StartCap = LineCap.Round;
                        track.EndCap = LineCap.Round;
                        g.DrawLine(track, 106f * s, 87f * s, 262f * s, 87f * s);
                    }
                    double ratio = Math.Max(0.0, Math.Min(1.0, Elapsed / Duration));
                    g.DrawLine(accent, 106f * s, 87f * s, (106f + 156f * (float)ratio) * s, 87f * s);

                    using (Font fBig = new Font("Segoe UI", 17f * s, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (Font fSmall = new Font("Segoe UI", 12f * s, GraphicsUnit.Pixel))
                    {
                        TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
                        TextRenderer.DrawText(g, TimeSpan.FromSeconds(Math.Max(0, Elapsed)).ToString(@"m\:ss"),
                            fBig, new Rectangle((int)(289 * s), (int)(26 * s), (int)(103 * s), (int)(31 * s)),
                            Color.FromArgb(199, 185, 255), flags);
                        TextRenderer.DrawText(g, TimeSpan.FromSeconds(Math.Max(0, Duration)).ToString(@"m\:ss"),
                            fSmall, new Rectangle((int)(289 * s), (int)(57 * s), (int)(103 * s), (int)(23 * s)),
                            Color.FromArgb(156, 158, 170), flags);
                    }
                    return;
                }
            }

            TextFormatFlags tf = TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            using (Font ft = new Font("Microsoft YaHei UI", 15f * s, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font fa = new Font("Microsoft YaHei UI", 12f * s, GraphicsUnit.Pixel))
            {
                TextRenderer.DrawText(g, SongTitle, ft,
                    new Rectangle((int)(102 * s), (int)(27 * s), (int)(292 * s), (int)(26 * s)), Color.White, tf);
                TextRenderer.DrawText(g, Artist, fa,
                    new Rectangle((int)(102 * s), (int)(53 * s), (int)(292 * s), (int)(22 * s)), Color.FromArgb(165, 165, 178), tf);
            }
        }
    }

    // -------------------------------------------------------------------------
    // Subtle Top-Edge Peek Pill Indicator (when docked & auto-hidden)
    // -------------------------------------------------------------------------
    internal sealed class PeekBarForm : Form
    {
        private Color accent = Color.FromArgb(167, 139, 250);
        private bool hovered;

        public PeekBarForm()
        {
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(17, 17, 17);
            Opacity = 0.72;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x080000A0; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT
                return cp;
            }
        }

        public void SetStyle(Color color, bool isHovering)
        {
            if (accent != color || hovered != isHovering)
            {
                accent = color;
                hovered = isHovering;
                Opacity = hovered ? 0.96 : 0.68;
                Invalidate();
            }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (Width < 8 || Height < 2) return;
            using (GraphicsPath path = new GraphicsPath())
            {
                int r = Math.Max(2, Height);
                path.AddArc(0, -r / 2, r, r, 90, 90);
                path.AddLine(0, 0, Width, 0);
                path.AddArc(Width - r, -r / 2, r, r, 0, 90);
                path.CloseFigure();
                Region old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (LinearGradientBrush br = new LinearGradientBrush(
                new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)),
                Color.FromArgb(140, accent),
                hovered ? Color.FromArgb(255, 238, 232, 255) : accent,
                LinearGradientMode.Horizontal))
            {
                ColorBlend cb = new ColorBlend(3);
                cb.Positions = new float[] { 0f, 0.5f, 1f };
                Color mid = hovered ? Color.FromArgb(245, 236, 255) : accent;
                Color edge = Color.FromArgb(110, accent.R, accent.G, accent.B);
                cb.Colors = new Color[] { edge, mid, edge };
                br.InterpolationColors = cb;
                g.FillRectangle(br, ClientRectangle);
            }
        }
    }

    // -------------------------------------------------------------------------
    // Transparent Drag / ContextMenu Grip over Lyric Region
    // -------------------------------------------------------------------------
    internal sealed class GripForm : Form
    {
        private readonly MusicFreeMiniApp app;
        private Point dragOffset;
        public bool Held;

        public GripForm(MusicFreeMiniApp owner)
        {
            app = owner;
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = true;
            BackColor = Color.FromArgb(17, 17, 17);
            Opacity = 0.01;
            Cursor = Cursors.SizeAll;
            ContextMenuStrip = app.menu;

            MouseDoubleClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    Held = false;
                    Capture = false;
                    app.MinimizeMini();
                }
            };

            MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && !app.locked)
                {
                    Point cur = Cursor.Position;
                    Rect r;
                    if (GetWindowRect(app.mini, out r))
                    {
                        dragOffset = new Point(cur.X - r.Left, cur.Y - r.Top);
                        Held = true;
                        Capture = true;
                    }
                }
            };

            MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (Held) Follow(false);
            };

            MouseUp += delegate(object s, MouseEventArgs e)
            {
                if (Held) Follow(true);
            };

            MouseCaptureChanged += delegate(object s, EventArgs e)
            {
                if (Held && !Capture) Follow(true);
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return cp;
            }
        }

        private void Follow(bool done)
        {
            Point cur = Cursor.Position;
            Point target = new Point(cur.X - dragOffset.X, cur.Y - dragOffset.Y);
            Rectangle wa = Screen.FromPoint(cur).WorkingArea;

            if (done)
            {
                Held = false;
                Capture = false;
                bool snapTop = target.Y <= wa.Top + 10;
                app.Place(target, snapTop);
                return;
            }

            SetWindowPos(app.mini, IntPtr.Zero, target.X, target.Y, 0, 0, MoveOnly);
            app.SyncOverlayImmediate(target.X, target.Y, true);
        }

        public bool RaisedToTop;

        public void Sync(Rect r)
        {
            RaisedToTop = false;
            if (Held) return;
            if (r.Top < app.monitor.Top || !IsWindowVisible(app.mini))
            {
                if (Visible) Hide();
                return;
            }

            Rectangle rect = app.CalcGripRect(r.Left, r.Top);
            if (Bounds != rect)
            {
                SetWindowPos(Handle, IntPtr.Zero, rect.X, rect.Y, rect.Width, rect.Height, SWP_NOZORDER | SWP_NOACTIVATE);
            }
            Cursor = app.locked ? Cursors.Default : Cursors.SizeAll;
            if (!Visible) Show();

            if (!app.menu.Visible)
            {
                Point mid = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
                if (GetAncestor(WindowFromPoint(mid), GA_ROOT) == app.mini)
                {
                    SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                    RaisedToTop = true;
                }
            }
        }
    }

    // -------------------------------------------------------------------------
    // High-DPI Smooth Karaoke Lyrics Overlay (GDI+ Sub-Character Sweep)
    // -------------------------------------------------------------------------
    internal sealed class LineForm : Form
    {
        private Verse verse;
        private string nextText = "";
        private string prevText = "";
        private string captionText = "";
        private double progressChars;
        private Color bgColor = Color.FromArgb(12, 12, 12);
        private ThemePalette palette = ThemePalette.For(LyricTheme.Purple);

        private readonly Stopwatch transitionWatch = new Stopwatch();
        private readonly System.Windows.Forms.Timer animTimer = new System.Windows.Forms.Timer { Interval = 16 };
        private const double TransitionMs = 220.0;

        // Cached typography and glyph measurements (recomputed only when text or size changes)
        private Font captionFont;
        private Font primaryFont;
        private Font secondaryFont;
        private float primaryFontSize;
        private int measuredWidth;
        private int measuredHeight;
        private string measuredPrimaryText = "";
        private float[] charX = new float[0];
        private float totalPrimaryWidth;
        private float smoothScrollX;
        private bool smoothScrollInit;

        public LineForm()
        {
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            TopMost = true;
            DoubleBuffered = true;
            BackColor = bgColor;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

            animTimer.Tick += delegate
            {
                if (transitionWatch.ElapsedMilliseconds >= TransitionMs)
                    animTimer.Stop();
                Invalidate();
            };
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x080000A0; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT
                return cp;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                animTimer.Dispose();
                DisposeFonts();
            }
            base.Dispose(disposing);
        }

        private void DisposeFonts()
        {
            if (captionFont != null) { captionFont.Dispose(); captionFont = null; }
            if (primaryFont != null) { primaryFont.Dispose(); primaryFont = null; }
            if (secondaryFont != null) { secondaryFont.Dispose(); secondaryFont = null; }
        }

        public void SetTheme(LyricTheme theme)
        {
            palette = ThemePalette.For(theme);
            Invalidate();
        }

        public void SetBackdrop(Color c)
        {
            // Only adopt plausible dark surface colors to prevent accidental flashes
            if (c.R < 45 && c.G < 45 && c.B < 52 && Math.Abs(c.R - c.B) < 16)
            {
                if (Math.Abs(c.R - bgColor.R) + Math.Abs(c.G - bgColor.G) + Math.Abs(c.B - bgColor.B) >= 2)
                {
                    bgColor = c;
                    BackColor = bgColor;
                    Invalidate();
                }
            }
        }

        public void UpdateText(Verse value, string preview, double time, string title)
        {
            if (value == null) return;
            double nextProgress = value.ProgressAt(time);
            bool sameVerse = object.ReferenceEquals(value, verse);
            bool progressMoved = Math.Abs(nextProgress - progressChars) > 0.015;
            bool metaChanged = (preview ?? "") != nextText || (title ?? "") != captionText;

            if (sameVerse && !progressMoved && !metaChanged && !animTimer.Enabled)
                return;

            if (!sameVerse)
            {
                animTimer.Stop();
                if (Visible && verse != null && captionText == (title ?? "") && nextText == value.Text)
                {
                    prevText = verse.Text;
                    transitionWatch.Restart();
                    animTimer.Start();
                }
                else
                {
                    prevText = "";
                }
                smoothScrollInit = false;
            }

            captionText = title ?? "";
            verse = value;
            nextText = preview ?? "";
            progressChars = nextProgress;
            Invalidate();
        }

        private void EnsureMetrics(Graphics g, string primary)
        {
            if (Height <= 10 || Width <= 20) return;

            bool sizeChanged = (Width != measuredWidth || Height != measuredHeight);
            if (sizeChanged || captionFont == null || secondaryFont == null)
            {
                DisposeFonts();
                float scale = Height / 71f;
                captionFont = new Font("Microsoft YaHei UI", Math.Max(9f, 10.8f * scale), FontStyle.Regular, GraphicsUnit.Pixel);
                secondaryFont = new Font("Microsoft YaHei UI", Math.Max(9.5f, 12.2f * scale), FontStyle.Regular, GraphicsUnit.Pixel);
                measuredWidth = Width;
                measuredHeight = Height;
                measuredPrimaryText = null; // force primary recalc
            }

            if (primary == measuredPrimaryText && primaryFont != null) return;

            if (primaryFont != null) { primaryFont.Dispose(); primaryFont = null; }
            measuredPrimaryText = primary ?? "";

            float scale2 = Height / 71f;
            float maxSize = 16.0f * scale2;
            float minSize = 12.6f * scale2;
            float size = maxSize;
            float padW = Math.Max(8f, Width - 12f);

            using (StringFormat fmt = StringFormat.GenericTypographic)
            {
                fmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
                while (true)
                {
                    Font candidate = new Font("Microsoft YaHei UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
                    float w = MeasureStringWidth(g, measuredPrimaryText, candidate, fmt);
                    if (w <= padW || size <= minSize + 0.05f)
                    {
                        primaryFont = candidate;
                        primaryFontSize = size;
                        totalPrimaryWidth = w;
                        ComputeCharPositions(g, measuredPrimaryText, candidate, fmt);
                        break;
                    }
                    candidate.Dispose();
                    size = Math.Max(minSize, size - 0.6f);
                }
            }
        }

        private static float MeasureStringWidth(Graphics g, string text, Font font, StringFormat fmt)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            return g.MeasureString(text, font, 10000, fmt).Width;
        }

        private void ComputeCharPositions(Graphics g, string text, Font font, StringFormat fmt)
        {
            int n = text.Length;
            charX = new float[n + 1];
            charX[0] = 0f;
            if (n == 0) return;

            // Prefix measurement preserves true kerning & spacing between Latin/CJK characters
            for (int i = 1; i <= n; i++)
            {
                charX[i] = g.MeasureString(text.Substring(0, i), font, 10000, fmt).Width;
            }
            totalPrimaryWidth = charX[n];
        }

        private float SweepXForProgress(double prog)
        {
            if (charX.Length <= 1) return 0f;
            int n = charX.Length - 1;
            if (prog <= 0.0) return 0f;
            if (prog >= n) return charX[n];
            int idx = (int)Math.Floor(prog);
            if (idx < 0) idx = 0;
            if (idx >= n) return charX[n];
            double frac = prog - idx;
            return (float)(charX[idx] + (charX[idx + 1] - charX[idx]) * frac);
        }

        private static Color BlendColor(Color a, Color b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            return Color.FromArgb(
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(bgColor);
            if (verse == null || Height < 20 || Width < 40) return;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            EnsureMetrics(g, verse.Text);

            // Refined vertical layout with clean breathing space top & bottom
            int topPad = Math.Max(1, Height * 3 / 100);
            int capH = Math.Max(12, Height * 22 / 100);
            int lyricTop = topPad + capH + Math.Max(1, Height * 2 / 100);
            int bottomPad = Math.Max(2, Height * 4 / 100);
            int lyricAreaH = Math.Max(20, Height - lyricTop - bottomPad);
            int primaryH = lyricAreaH * 56 / 100;
            int secondaryH = lyricAreaH - primaryH;

            // 1) Top Song Title Caption
            if (!string.IsNullOrEmpty(captionText) && captionFont != null)
            {
                TextFormatFlags capFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
                TextRenderer.DrawText(g, captionText, captionFont,
                    new Rectangle(4, topPad, Width - 8, capH), palette.Caption, capFlags);
            }

            // 2) Smooth Cubic Ease-Out transition offset
            double easeT = 1.0;
            if (animTimer.Enabled)
            {
                double rawT = Math.Max(0.0, Math.Min(1.0, transitionWatch.ElapsedMilliseconds / TransitionMs));
                double inv = 1.0 - rawT;
                easeT = 1.0 - inv * inv * inv;
            }
            float shiftY = (float)((1.0 - easeT) * primaryH);

            GraphicsState savedState = g.Save();
            g.SetClip(new Rectangle(0, lyricTop, Width, lyricAreaH));

            // Outgoing previous lyric line fading upward
            if (shiftY > 0.5f && !string.IsNullOrEmpty(prevText))
            {
                Color fadeColor = BlendColor(palette.Next, bgColor, (float)easeT);
                DrawSecondaryRow(g, prevText, lyricTop - primaryH + shiftY, primaryH, fadeColor);
            }

            // Current primary karaoke line
            DrawPrimaryKaraokeRow(g, verse.Text, lyricTop + shiftY, primaryH, (float)easeT);

            // Upcoming next line preview
            if (!string.IsNullOrEmpty(nextText))
            {
                Color nextCol = animTimer.Enabled
                    ? BlendColor(bgColor, palette.Next, (float)Math.Min(1.0, easeT * 1.15))
                    : palette.Next;
                DrawSecondaryRow(g, nextText, lyricTop + primaryH + shiftY, secondaryH, nextCol);
            }

            // Soft horizontal edge fade masks for overflow scrolling
            DrawEdgeFade(g, lyricTop, lyricAreaH);

            g.Restore(savedState);
        }

        private void DrawPrimaryKaraokeRow(Graphics g, string text, float y, float h, float appearT)
        {
            if (string.IsNullOrEmpty(text) || primaryFont == null) return;

            float sweepPx = verse.HasTiming ? SweepXForProgress(progressChars) : totalPrimaryWidth;
            float pad = 6f;
            float startX;
            if (totalPrimaryWidth <= Width - pad * 2f)
            {
                startX = (Width - totalPrimaryWidth) * 0.5f;
                smoothScrollX = startX;
                smoothScrollInit = true;
            }
            else
            {
                float targetX = Math.Max(Width - totalPrimaryWidth - pad, Math.Min(pad, Width * 0.45f - sweepPx));
                if (!smoothScrollInit)
                {
                    smoothScrollX = targetX;
                    smoothScrollInit = true;
                }
                else
                {
                    smoothScrollX += (targetX - smoothScrollX) * 0.24f;
                }
                startX = smoothScrollX;
            }

            using (StringFormat fmt = StringFormat.GenericTypographic)
            {
                fmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
                float textH = primaryFont.GetHeight(g);
                float drawY = y + (h - textH) * 0.5f;

                Color sungCol = appearT < 0.99f ? BlendColor(palette.Next, palette.Sung, appearT) : palette.Sung;
                Color unsungCol = appearT < 0.99f ? BlendColor(palette.Next, palette.Unsung, appearT) : palette.Unsung;

                if (!verse.HasTiming)
                {
                    using (SolidBrush br = new SolidBrush(sungCol))
                        g.DrawString(text, primaryFont, br, startX, drawY, fmt);
                    return;
                }

                float splitX = startX + sweepPx;

                // Unsung base pass
                using (SolidBrush brUnsung = new SolidBrush(unsungCol))
                    g.DrawString(text, primaryFont, brUnsung, startX, drawY, fmt);

                // Sung smooth-clipped pass with subtle glowing sweep frontier
                if (sweepPx > 0.5f)
                {
                    GraphicsState clipState = g.Save();
                    g.SetClip(new RectangleF(0f, y - 2f, Math.Max(0f, splitX), h + 4f), CombineMode.Intersect);
                    float glowW = Math.Max(14f, primaryFontSize * 0.9f);
                    RectangleF gradRect = new RectangleF(splitX - glowW, y, glowW + 2f, h);

                    if (splitX > startX + glowW)
                    {
                        using (SolidBrush brSung = new SolidBrush(sungCol))
                            g.DrawString(text, primaryFont, brSung, startX, drawY, fmt);
                        g.SetClip(new RectangleF(splitX - glowW, y - 2f, glowW + 2f, h + 4f), CombineMode.Intersect);
                    }

                    if (gradRect.Width > 1f && gradRect.Height > 1f)
                    {
                        using (LinearGradientBrush lgb = new LinearGradientBrush(gradRect, sungCol, palette.Glow, LinearGradientMode.Horizontal))
                        {
                            lgb.WrapMode = WrapMode.TileFlipXY;
                            g.DrawString(text, primaryFont, lgb, startX, drawY, fmt);
                        }
                    }
                    g.Restore(clipState);
                }
            }
        }

        private void DrawSecondaryRow(Graphics g, string text, float y, float h, Color color)
        {
            if (string.IsNullOrEmpty(text) || secondaryFont == null) return;
            using (StringFormat fmt = StringFormat.GenericTypographic)
            {
                fmt.FormatFlags |= StringFormatFlags.NoWrap;
                float w = g.MeasureString(text, secondaryFont, 10000, fmt).Width;
                float textH = secondaryFont.GetHeight(g);
                float drawY = y + (h - textH) * 0.5f;
                float drawX = (w <= Width - 10f) ? (Width - w) * 0.5f : 5f;
                using (SolidBrush br = new SolidBrush(color))
                {
                    g.DrawString(text, secondaryFont, br, drawX, drawY, fmt);
                }
            }
        }

        private void DrawEdgeFade(Graphics g, int top, int height)
        {
            int fadeW = Math.Max(8, Math.Min(16, Width / 14));
            if (Width <= fadeW * 3 || height <= 2) return;

            Rectangle leftRect = new Rectangle(0, top, fadeW, height);
            using (LinearGradientBrush lb = new LinearGradientBrush(leftRect, bgColor, Color.FromArgb(0, bgColor), LinearGradientMode.Horizontal))
                g.FillRectangle(lb, leftRect);

            Rectangle rightRect = new Rectangle(Width - fadeW, top, fadeW, height);
            using (LinearGradientBrush rb = new LinearGradientBrush(rightRect, Color.FromArgb(0, bgColor), bgColor, LinearGradientMode.Horizontal))
                g.FillRectangle(rb, rightRect);
        }
    }

    // -------------------------------------------------------------------------
    // Main Controller Fields
    // -------------------------------------------------------------------------
    private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
    private readonly NotifyIcon tray = new NotifyIcon();
    internal readonly ContextMenuStrip menu = new ContextMenuStrip();
    private readonly ToolStripMenuItem pinItem = new ToolStripMenuItem("锁定当前位置");
    private readonly ToolStripMenuItem lyricsItem = new ToolStripMenuItem("小窗实时歌词");
    private readonly ToolStripMenuItem resetOffsetItem = new ToolStripMenuItem("重置歌词偏移 (0.0s)");
    private readonly ToolStripMenuItem peekBarItem = new ToolStripMenuItem("显示顶边微光指示条");
    private readonly ToolStripMenuItem fullscreenHideItem = new ToolStripMenuItem("全屏游戏/视频时自动静默隐藏");
    private ToolStripMenuItem themePurpleItem;
    private ToolStripMenuItem themeBlueGoldItem;
    private ToolStripMenuItem themeWhiteItem;
    private ToolStripMenuItem hover0Item;
    private ToolStripMenuItem hover140Item;
    private ToolStripMenuItem hover280Item;
    private ToolStripItem minimizeItem;
    private ToolStripItem refreshLyricsItem;

    private Process owner;
    internal IntPtr mini;
    private IntPtr main;
    private IntPtr minimized;

    private int countdown;
    private int missingOwnerChecks;
    private int dragWait;
    private int expectedY;

    internal bool locked;
    internal bool docked = true;
    private bool configured;
    private bool dragging;
    private bool rightWasDown;
    private bool firstRun = true;
    private bool minHandled;
    private volatile bool invoking;
    private volatile bool switchPending;
    private volatile bool observing;
    private volatile InvokePattern preparedMiniInvoke;

    private Point anchor;
    internal Rectangle monitor;
    internal int width;
    internal int height;
    private bool mainWasOpen;
    private long switchDeadlineMs;
    private bool songConfirmed;
    private long lastClearMs;
    private long nextWarmMs;
    private long lastObservationMs;

    // Auto-hide smooth animation & anti-accidental hover
    internal bool dockExpanded = true;
    private long holdUntilMs;
    private long hoverEnterMs;
    private bool hoverArming;
    private bool showPeekBar = true;
    private bool hideInFullscreen = true;
    private int hoverRevealMs = 140;
    private int autoHideDelayMs = 650;
    private LyricTheme currentTheme = LyricTheme.Purple;

    private readonly WelcomeForm welcome = new WelcomeForm();
    private readonly PeekBarForm peekBar = new PeekBarForm();
    private readonly LineForm line = new LineForm();
    private readonly SmtcBridge smtc = new SmtcBridge();
    private GripForm grip;
    private SeekBarForm seekBar;
    private long seekLockUntilMs;
    private double seekTargetSec;
    private double smtcDurationSec;
    private string rawSongTitle = "";
    private string lastSmtcTitle = "";
    private long songSwitchedAtMs;

    internal long ElapsedMs { get { return clock.ElapsedMilliseconds; } }

    private long waitUntilMs;
    private bool miniTextReady;
    private int paintedFrames;
    private string mainKey = "";

    // Track database & lyrics cache
    private readonly Dictionary<string, string> tsvIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> tsvDurations = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SongLyricData> memCache = new Dictionary<string, SongLyricData>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> loadingKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private bool showLyrics = true;
    private bool readingSong;
    private string currentSongKey = "";
    private string songTitle = "";
    private string currentArtist = "";
    private double adjust;
    private long nextReadTicks;

    // Timing & PLL
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private double lastSampleClock;
    private double playTime;
    private int lastPixel = -1;
    private bool running;
    private bool inferredPlaying;
    private bool wasPlayButton;
    private double lastMotionClock;
    private int motionCount;
    private double rate = 1.0;

    private string observedTitle = "";
    private double observedLength;
    private volatile Stamp stamp;
    private Verse placeholderVerse;
    private long handoffUntilMs;
    private double settleStartClock;
    private int matchingSamples;
    private Stamp bridgeStamp;
    private double bridgeReadAt;

    // Reusable single-capture bitmap buffer (zero per-frame Bitmap/byte[] allocation)
    private Bitmap captureBuf;
    private byte[] captureBytes;
    private int captureBufW;
    private int captureBufH;
    private bool fullscreenActive;
    private long nextFullscreenCheckMs;
    private long nextPeekRaiseMs;

    // Zero-lag WinEventHook tracking for native window drags
    private WinEventDelegate winEventCallback;
    private IntPtr locEventHook;
    private IntPtr moveEventHook;
    private int hookedPid;
    private bool inNativeMoveSize;
    private Point lastSyncedMiniPos = new Point(int.MinValue, int.MinValue);
    private int cachedBarLeft = -1;
    private int cachedBarWidth = -1;
    private int cachedBarForWinW = -1;
    private double lastPixelSampleClock = -1.0;
    private int lastBgSampleTick = 99;

    private MusicFreeMiniApp()
    {
        winEventCallback = new WinEventDelegate(OnMiniWinEvent);
        LoadTsvSongs();
        LoadPosition();
        LoadSettings();

        line.SetTheme(currentTheme);
        peekBar.SetStyle(ThemePalette.For(currentTheme).PeekAccent, false);
        grip = new GripForm(this);
        seekBar = new SeekBarForm(this);
        seekBar.SetAccent(ThemePalette.For(currentTheme).PeekAccent);
        smtc.EnsureInit();

        if (configured)
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
            {
                width = (int)(420f * g.DpiX / 96f);
                height = (int)(120f * g.DpiY / 96f);
            }
        }

        BuildTrayAndMenu();

        timer.Interval = 20;
        timer.Tick += Tick;
        timer.Start();
    }

    private void BuildTrayAndMenu()
    {
        try
        {
            if (File.Exists(PlayerPath))
                tray.Icon = Icon.ExtractAssociatedIcon(PlayerPath);
            else
                tray.Icon = SystemIcons.Application;
        }
        catch
        {
            tray.Icon = SystemIcons.Application;
        }
        tray.Text = "MusicFree 贴顶小窗 · 右键设置";

        menu.Items.Add("显示迷你播放器", null, delegate { RequestMini(); });
        minimizeItem = menu.Items.Add("最小化到托盘", null, delegate { MinimizeMini(); });
        menu.Items.Add(new ToolStripSeparator());

        lyricsItem.Checked = showLyrics;
        lyricsItem.CheckOnClick = true;
        lyricsItem.CheckedChanged += delegate
        {
            showLyrics = lyricsItem.Checked;
            if (!showLyrics) line.Hide(); else WarmLyrics(currentSongKey, false);
            SaveSettings();
        };
        menu.Items.Add(lyricsItem);

        ToolStripMenuItem themeMenu = new ToolStripMenuItem("歌词配色");
        themePurpleItem = new ToolStripMenuItem("紫韵柔白（默认）", null, delegate { SetTheme(LyricTheme.Purple); });
        themeBlueGoldItem = new ToolStripMenuItem("清蓝暖金（经典）", null, delegate { SetTheme(LyricTheme.BlueGold); });
        themeWhiteItem = new ToolStripMenuItem("极简纯白", null, delegate { SetTheme(LyricTheme.PureWhite); });
        themeMenu.DropDownItems.AddRange(new ToolStripItem[] { themePurpleItem, themeBlueGoldItem, themeWhiteItem });
        menu.Items.Add(themeMenu);

        menu.Items.Add("歌词提前 0.2 秒", null, delegate { NudgeOffset(0.2); });
        menu.Items.Add("歌词延后 0.2 秒", null, delegate { NudgeOffset(-0.2); });
        resetOffsetItem.Click += delegate { SetOffset(0.0); };
        menu.Items.Add(resetOffsetItem);

        refreshLyricsItem = menu.Items.Add("重新匹配当前歌词", null, delegate { RefreshCurrentLyrics(); });
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add("贴到顶部并自动隐藏", null, delegate { CenterTop(); });
        menu.Items.Add("自由移动并保持显示", null, delegate
        {
            locked = false;
            docked = false;
            dockExpanded = true;
            peekBar.Hide();
            if (mini != IntPtr.Zero)
                Place(new Point(anchor.X, Math.Max(monitor.Top + 32, anchor.Y)), false);
            else
            {
                SavePosition();
                RequestMini();
            }
        });

        pinItem.Click += delegate
        {
            locked = !locked;
            if (locked)
            {
                docked = false;
                dockExpanded = true;
                peekBar.Hide();
            }
            Place(anchor, docked);
        };
        menu.Items.Add(pinItem);

        ToolStripMenuItem dockOptMenu = new ToolStripMenuItem("贴顶体验设置");
        peekBarItem.CheckOnClick = true;
        peekBarItem.Checked = showPeekBar;
        peekBarItem.CheckedChanged += delegate
        {
            showPeekBar = peekBarItem.Checked;
            if (!showPeekBar) peekBar.Hide();
            SaveSettings();
        };
        fullscreenHideItem.CheckOnClick = true;
        fullscreenHideItem.Checked = hideInFullscreen;
        fullscreenHideItem.CheckedChanged += delegate
        {
            hideInFullscreen = fullscreenHideItem.Checked;
            if (!hideInFullscreen) fullscreenActive = false;
            SaveSettings();
        };
        hover0Item = new ToolStripMenuItem("呼出灵敏度：即时 (0ms)", null, delegate { hoverRevealMs = 0; SaveSettings(); });
        hover140Item = new ToolStripMenuItem("呼出灵敏度：防误触 (140ms · 推荐)", null, delegate { hoverRevealMs = 140; SaveSettings(); });
        hover280Item = new ToolStripMenuItem("呼出灵敏度：稳重 (280ms)", null, delegate { hoverRevealMs = 280; SaveSettings(); });
        dockOptMenu.DropDownItems.Add(peekBarItem);
        dockOptMenu.DropDownItems.Add(fullscreenHideItem);
        dockOptMenu.DropDownItems.Add(new ToolStripSeparator());
        dockOptMenu.DropDownItems.Add(hover0Item);
        dockOptMenu.DropDownItems.Add(hover140Item);
        dockOptMenu.DropDownItems.Add(hover280Item);
        menu.Items.Add(dockOptMenu);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出贴顶小窗", null, delegate { ExitThread(); });

        menu.Opening += delegate
        {
            bool hasMini = mini != IntPtr.Zero;
            minimizeItem.Enabled = hasMini;
            pinItem.Enabled = hasMini;
            pinItem.Checked = locked;
            lyricsItem.Checked = showLyrics;
            refreshLyricsItem.Enabled = showLyrics && !string.IsNullOrEmpty(currentSongKey) && !loadingKeys.Contains(currentSongKey);

            string sign = adjust > 0.001 ? "+" : "";
            resetOffsetItem.Text = string.Format(CultureInfo.InvariantCulture, "重置歌词偏移 (当前 {0}{1:0.0}s)", sign, adjust);
            resetOffsetItem.Enabled = Math.Abs(adjust) > 0.001;

            themePurpleItem.Checked = (currentTheme == LyricTheme.Purple);
            themeBlueGoldItem.Checked = (currentTheme == LyricTheme.BlueGold);
            themeWhiteItem.Checked = (currentTheme == LyricTheme.PureWhite);

            peekBarItem.Checked = showPeekBar;
            fullscreenHideItem.Checked = hideInFullscreen;
            hover0Item.Checked = (hoverRevealMs == 0);
            hover140Item.Checked = (hoverRevealMs == 140);
            hover280Item.Checked = (hoverRevealMs >= 200);
        };

        tray.ContextMenuStrip = menu;
        tray.DoubleClick += delegate { RequestMini(); };
        tray.Visible = true;
    }

    private void SetTheme(LyricTheme theme)
    {
        currentTheme = theme;
        line.SetTheme(theme);
        Color acc = ThemePalette.For(theme).PeekAccent;
        peekBar.SetStyle(acc, hoverArming);
        if (seekBar != null) seekBar.SetAccent(acc);
        SaveSettings();
    }

    private void NudgeOffset(double delta)
    {
        SetOffset(Math.Round((adjust + delta) * 10.0) / 10.0);
    }

    private void SetOffset(double value)
    {
        adjust = value;
        SongLyricData data;
        if (!string.IsNullOrEmpty(currentSongKey) && memCache.TryGetValue(currentSongKey, out data))
        {
            data.Offset = adjust;
            LyricService.SaveCache(currentSongKey, data);
        }
    }

    private void RefreshCurrentLyrics()
    {
        if (!showLyrics || string.IsNullOrEmpty(currentSongKey) || loadingKeys.Contains(currentSongKey)) return;
        string key = currentSongKey;
        memCache.Remove(key);
        loadingKeys.Remove(key);
        LyricService.DeleteCache(key);
        line.Hide();
        WarmLyrics(key, true);
    }

    // -------------------------------------------------------------------------
    // Persistence (Compatible with original position.txt + extended settings.ini)
    // -------------------------------------------------------------------------
    private void SavePosition()
    {
        try
        {
            Directory.CreateDirectory(ConfigDir);
            File.WriteAllLines(PositionFile, new string[]
            {
                anchor.X.ToString(CultureInfo.InvariantCulture),
                anchor.Y.ToString(CultureInfo.InvariantCulture),
                docked.ToString(),
                locked.ToString()
            });
        }
        catch { }
    }

    private void LoadPosition()
    {
        try
        {
            if (!File.Exists(PositionFile)) return;
            string[] lines = File.ReadAllLines(PositionFile);
            int x, y;
            bool d, l;
            if (lines.Length >= 4
                && int.TryParse(lines[0], out x)
                && int.TryParse(lines[1], out y)
                && bool.TryParse(lines[2], out d)
                && bool.TryParse(lines[3], out l))
            {
                anchor = new Point(x, y);
                docked = d;
                locked = l;
                configured = true;
            }
        }
        catch { }
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(ConfigDir);
            File.WriteAllLines(SettingsFile, new string[]
            {
                "ShowLyrics=" + showLyrics,
                "Theme=" + currentTheme,
                "ShowPeekBar=" + showPeekBar,
                "HideInFullscreen=" + hideInFullscreen,
                "HoverRevealMs=" + hoverRevealMs,
                "AutoHideDelayMs=" + autoHideDelayMs
            }, Encoding.UTF8);
        }
        catch { }
    }

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsFile)) return;
            string[] lines = File.ReadAllLines(SettingsFile, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                int eq = lines[i].IndexOf('=');
                if (eq <= 0) continue;
                string k = lines[i].Substring(0, eq).Trim();
                string v = lines[i].Substring(eq + 1).Trim();
                bool b;
                int n;
                if (k == "ShowLyrics" && bool.TryParse(v, out b)) showLyrics = b;
                else if (k == "ShowPeekBar" && bool.TryParse(v, out b)) showPeekBar = b;
                else if (k == "HideInFullscreen" && bool.TryParse(v, out b)) hideInFullscreen = b;
                else if (k == "HoverRevealMs" && int.TryParse(v, out n)) hoverRevealMs = Clamp(n, 0, 600);
                else if (k == "AutoHideDelayMs" && int.TryParse(v, out n)) autoHideDelayMs = Clamp(n, 250, 2000);
                else if (k == "Theme")
                {
                    if (v == "BlueGold") currentTheme = LyricTheme.BlueGold;
                    else if (v == "PureWhite") currentTheme = LyricTheme.PureWhite;
                    else currentTheme = LyricTheme.Purple;
                }
            }
        }
        catch { }
    }

    private void LoadTsvSongs()
    {
        try
        {
            string tsv = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MusicFreeTracks.tsv");
            if (!File.Exists(tsv))
                tsv = Path.Combine(Path.GetDirectoryName(PlayerPath), "resources", "MusicFreeTracks.tsv");
            if (!File.Exists(tsv)) return;
            string[] lines = File.ReadAllLines(tsv, Encoding.UTF8);
            for (int i = 0; i < lines.Length; i++)
            {
                string[] cols = lines[i].Split('\t');
                if (cols.Length < 4) continue;
                string key = cols[0].Trim() + "|" + cols[1].Trim();
                string mid = cols[2].Trim();
                double sec;
                if (!string.IsNullOrEmpty(mid)) tsvIds[key] = mid;
                if (double.TryParse(cols[3], NumberStyles.Float, CultureInfo.InvariantCulture, out sec) && sec > 0)
                    tsvDurations[key] = sec;
            }
        }
        catch { }
    }

    // -------------------------------------------------------------------------
    // Window Placement & Smooth Top Docking
    // -------------------------------------------------------------------------
    private static int Clamp(int n, int lo, int hi)
    {
        if (hi < lo) return lo;
        return Math.Max(lo, Math.Min(hi, n));
    }

    private static bool IsPlayerWindow(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return false;
        int pid;
        GetWindowThreadProcessId(hWnd, out pid);
        if (pid <= 0) return false;
        try
        {
            using (Process p = Process.GetProcessById(pid))
            {
                return string.Equals(p.ProcessName, "MusicFree", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch
        {
            return false;
        }
    }

    internal void Place(Point pt, bool edge)
    {
        Point center = new Point(pt.X + width / 2, pt.Y + height / 2);
        monitor = Screen.FromPoint(center).WorkingArea;
        docked = edge;
        anchor = new Point(
            Clamp(pt.X, monitor.Left, monitor.Right - width),
            edge ? monitor.Top : Clamp(pt.Y, monitor.Top, monitor.Bottom - height));
        configured = true;
        dockExpanded = true;
        hoverArming = false;
        holdUntilMs = clock.ElapsedMilliseconds + 1100;
        // Finish the visual move before writing settings. Do not raise the
        // underlying Electron window when committing a drag at its current point.
        MoveMiniY(anchor.Y);
        peekBar.Hide();
        SavePosition();
    }

    private void InstallMiniHooks(IntPtr targetMini)
    {
        if (targetMini == IntPtr.Zero) return;
        int pid;
        GetWindowThreadProcessId(targetMini, out pid);
        if (pid <= 0 || (pid == hookedPid && locEventHook != IntPtr.Zero)) return;

        RemoveMiniHooks();
        hookedPid = pid;
        locEventHook = SetWinEventHook(
            EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE,
            IntPtr.Zero, winEventCallback, (uint)pid, 0, WINEVENT_OUTOFCONTEXT);
        moveEventHook = SetWinEventHook(
            EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND,
            IntPtr.Zero, winEventCallback, (uint)pid, 0, WINEVENT_OUTOFCONTEXT);
    }

    private void RemoveMiniHooks()
    {
        if (locEventHook != IntPtr.Zero) { UnhookWinEvent(locEventHook); locEventHook = IntPtr.Zero; }
        if (moveEventHook != IntPtr.Zero) { UnhookWinEvent(moveEventHook); moveEventHook = IntPtr.Zero; }
        hookedPid = 0;
        inNativeMoveSize = false;
    }

    private void OnMiniWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
    {
        if (mini == IntPtr.Zero || hwnd != mini) return;

        if (eventType == EVENT_SYSTEM_MOVESIZESTART)
        {
            inNativeMoveSize = true;
            dragging = true;
            SetTimerInterval(16);
            return;
        }

        if (eventType == EVENT_SYSTEM_MOVESIZEEND)
        {
            inNativeMoveSize = false;
            Rect endRect;
            if (GetWindowRect(mini, out endRect))
            {
                if (locked)
                {
                    dragging = false;
                    MoveMiniY(expectedY);
                }
                else
                {
                    width = endRect.Width;
                    height = endRect.Height;
                    dragging = false;
                    Rectangle wa = Screen.FromHandle(mini).WorkingArea;
                    Place(new Point(endRect.Left, endRect.Top), endRect.Top <= wa.Top + 10);
                }
            }
            return;
        }

        if (eventType == EVENT_OBJECT_LOCATIONCHANGE && idObject == 0 && idChild == 0)
        {
            Rect r;
            if (!GetWindowRect(mini, out r)) return;
            if (r.Left == lastSyncedMiniPos.X && r.Top == lastSyncedMiniPos.Y) return;

            if (r.Width > 0 && r.Height > 0 && (r.Width != width || r.Height != height))
            {
                width = r.Width;
                height = r.Height;
            }

            if (GetAsyncKeyState(0x01) < 0 && !grip.Held && !locked)
            {
                dragging = true;
                dragWait = 2;
                SetTimerInterval(16);
            }

            // Instantly snap LineForm + GripForm in lockstep with zero polling lag
            SyncOverlayImmediate(r.Left, r.Top, true);
        }
    }

    internal static bool MoveIfNeeded(IntPtr window, int x, int y)
    {
        Rect r;
        if (!GetWindowRect(window, out r)) return false;
        if (r.Left == x && r.Top == y) return true;
        return SetWindowPos(window, IntPtr.Zero, x, y, 0, 0, MoveOnly);
    }

    private void MoveMiniY(int y)
    {
        expectedY = y;
        if (mini == IntPtr.Zero || !MoveIfNeeded(mini, anchor.X, y)) return;
        SyncOverlayImmediate(anchor.X, y, !grip.Held);
    }

    // Recovery after explicit activation/occlusion only. The native player,
    // input surfaces and lyric surface must never be raised in separate ticks.
    private void RaisePlayerGroup()
    {
        if (mini == IntPtr.Zero || welcome.Visible) return;
        IntPtr[] layers = {
            mini,
            grip.Visible ? grip.Handle : IntPtr.Zero,
            seekBar != null && seekBar.Visible ? seekBar.Handle : IntPtr.Zero,
            line.Visible ? line.Handle : IntPtr.Zero
        };
        IntPtr batch = BeginDeferWindowPos(layers.Length);
        foreach (IntPtr handle in layers)
        {
            if (batch == IntPtr.Zero) break;
            if (handle != IntPtr.Zero)
                batch = DeferWindowPos(batch, handle, HWND_TOPMOST, 0, 0, 0, 0, RaiseOnly);
        }
        if (batch != IntPtr.Zero && EndDeferWindowPos(batch)) return;
        // A failed batch must not lift the player alone over the lyrics.
        if (line.Visible) SetWindowPos(line.Handle, HWND_TOPMOST, 0, 0, 0, 0, RaiseOnly);
    }

    internal void SyncOverlayImmediate(int miniLeft, int miniTop, bool includeGrip)
    {
        lastSyncedMiniPos = new Point(miniLeft, miniTop);
        if (width <= 0 || height <= 0) return;

        int hiddenY = monitor.Top - height + 4;
        bool tuckedAway = docked && !dockExpanded && miniTop <= hiddenY;
        if (tuckedAway)
        {
            if (line.Visible) line.Hide();
            if (grip.Visible && !grip.Held) grip.Hide();
            if (seekBar != null && seekBar.Visible && !seekBar.Dragging) seekBar.Hide();
            return;
        }

        Rectangle lr = CalcLineRect(miniLeft, miniTop);
        Rectangle gr = CalcGripRect(miniLeft, miniTop);
        Rectangle sr = CalcSeekRect(miniLeft, miniTop);

        bool moveLine = line.Visible;
        bool moveGrip = includeGrip && grip.Visible;
        bool moveSeek = seekBar != null && seekBar.Visible && !seekBar.Dragging;
        bool keepTop = dragging || inNativeMoveSize || grip.Held;

        int moveCount = (moveLine ? 1 : 0) + (moveGrip ? 1 : 0) + (moveSeek ? 1 : 0);
        if (moveCount >= 2)
        {
            IntPtr hdwp = BeginDeferWindowPos(moveCount);
            if (hdwp != IntPtr.Zero)
            {
                if (moveLine && hdwp != IntPtr.Zero)
                {
                    int lFlags = SWP_NOACTIVATE | (keepTop ? 0 : SWP_NOZORDER) | (line.Width == lr.Width && line.Height == lr.Height ? SWP_NOSIZE : 0);
                    hdwp = DeferWindowPos(hdwp, line.Handle, keepTop ? HWND_TOPMOST : IntPtr.Zero, lr.X, lr.Y, lr.Width, lr.Height, lFlags);
                }
                if (moveGrip && hdwp != IntPtr.Zero)
                {
                    int gFlags = SWP_NOACTIVATE | SWP_NOZORDER | (grip.Width == gr.Width && grip.Height == gr.Height ? SWP_NOSIZE : 0);
                    hdwp = DeferWindowPos(hdwp, grip.Handle, IntPtr.Zero, gr.X, gr.Y, gr.Width, gr.Height, gFlags);
                }
                if (moveSeek && hdwp != IntPtr.Zero)
                {
                    int sFlags = SWP_NOACTIVATE | SWP_NOZORDER | (seekBar.Width == sr.Width && seekBar.Height == sr.Height ? SWP_NOSIZE : 0);
                    hdwp = DeferWindowPos(hdwp, seekBar.Handle, IntPtr.Zero, sr.X, sr.Y, sr.Width, sr.Height, sFlags);
                }
                if (hdwp != IntPtr.Zero && EndDeferWindowPos(hdwp))
                    return;
            }
        }

        if (moveLine)
        {
            int lFlags = SWP_NOACTIVATE | (keepTop ? 0 : SWP_NOZORDER) | (line.Width == lr.Width && line.Height == lr.Height ? SWP_NOSIZE : 0);
            SetWindowPos(line.Handle, keepTop ? HWND_TOPMOST : IntPtr.Zero, lr.X, lr.Y, lr.Width, lr.Height, lFlags);
        }
        if (moveGrip)
        {
            int gFlags = SWP_NOACTIVATE | SWP_NOZORDER | (grip.Width == gr.Width && grip.Height == gr.Height ? SWP_NOSIZE : 0);
            SetWindowPos(grip.Handle, IntPtr.Zero, gr.X, gr.Y, gr.Width, gr.Height, gFlags);
        }
        if (moveSeek)
        {
            int sFlags = SWP_NOACTIVATE | SWP_NOZORDER | (seekBar.Width == sr.Width && seekBar.Height == sr.Height ? SWP_NOSIZE : 0);
            SetWindowPos(seekBar.Handle, IntPtr.Zero, sr.X, sr.Y, sr.Width, sr.Height, sFlags);
        }
    }

    internal Rectangle CalcSeekRect(int miniLeft, int miniTop)
    {
        // Covers native progress bar (logic x: 104.7..264.7, y: 84.7..90) + clean time label zone below
        int x = miniLeft + width * 98 / 420;
        int y = miniTop + height * 80 / 120;
        int w = width * 174 / 420;
        int h = height * 30 / 120;
        return new Rectangle(x, y, Math.Max(40, w), Math.Max(20, h));
    }

    private readonly SeekQueue seeks = new SeekQueue();
    private bool seekEnabled;
    private bool CanSeekNow()
    {
        SmtcSnapshot snap;
        return seekEnabled && smtc.TryRead(out snap) && snap.CanSeek && snap.DurationSeconds > 10
            && MatchesMedia(snap.Title, rawSongTitle);
    }

    private void RestoreActualPosition()
    {
        seekLockUntilMs = 0;
        lastPixel = -1;
        SmtcSnapshot snap;
        if (!smtc.TryRead(out snap) || !MatchesMedia(snap.Title, rawSongTitle)) return;
        playTime = snap.PositionSeconds;
        lastSampleClock = clock.Elapsed.TotalSeconds;
        if (seekBar != null && !seekBar.Dragging)
            seekBar.UpdateProgress(playTime, snap.DurationSeconds);
    }

    internal void OnSeekPreview(double ratio, bool finished)
    {
        double dur = ResolveDuration();
        double targetSec = Math.Max(0.0, Math.Min(Math.Max(0.0, dur - 0.2), ratio * dur));
        playTime = targetSec;
        lastSampleClock = clock.Elapsed.TotalSeconds;
        lastMotionClock = lastSampleClock;
        lastPixel = -1;
        rate = 1.0;
        seekTargetSec = targetSec;
        seekLockUntilMs = clock.ElapsedMilliseconds + (finished ? 550 : 900);
        holdUntilMs = clock.ElapsedMilliseconds + 1200;

        if (mini != IntPtr.Zero && showLyrics && songConfirmed)
        {
            SongLyricData data;
            Rect r;
            if (memCache.TryGetValue(currentSongKey, out data) && data.Lines.Count > 0 && GetWindowRect(mini, out r))
                DrawLyrics(r, data.Lines, targetSec + adjust);
        }
    }

    internal void CommitSeek(double ratio)
    {
        if (!CanSeekNow())
        {
            RestoreActualPosition();
            return;
        }
        double dur = ResolveDuration();
        double targetSec = Math.Max(0.0, Math.Min(dur - 0.2, ratio * dur));
        string key = currentSongKey, raw = rawSongTitle;
        seekTargetSec = targetSec;
        seekLockUntilMs = clock.ElapsedMilliseconds + 900;
        seeks.Submit(
            () => smtc.TrySeekAsync(targetSec, raw),
            ok =>
            {
                if (key != currentSongKey) return;
                if (!ok) RestoreActualPosition();
                else seekLockUntilMs = clock.ElapsedMilliseconds + 550;
            });
    }

    internal Rectangle CalcGripRect(int miniLeft, int miniTop)
    {
        return new Rectangle(
            miniLeft + width * 225 / 1000,
            miniTop,
            width * 445 / 1000,
            height * 665 / 1000);
    }

    private Rectangle CalcLineRect(int miniLeft, int miniTop)
    {
        // Logic space 420x120: Cover ends at x=89, Prev button starts at x=284, Seek bar starts at y=80
        int x = miniLeft + width * 96 / 420;
        int y = miniTop + height * 10 / 120;
        int w = width * 180 / 420;
        int h = height * 70 / 120;
        return new Rectangle(x, y, Math.Max(40, w), Math.Max(24, h));
    }

    private void CenterTop()
    {
        locked = false;
        Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        if (mini == IntPtr.Zero)
        {
            configured = false;
            docked = true;
            RequestMini();
            return;
        }
        Place(new Point(wa.Left + (wa.Width - width) / 2, wa.Top), true);
    }

    // -------------------------------------------------------------------------
    // Song Selection & Async Native Lyrics Warmup
    // -------------------------------------------------------------------------
    private readonly Dictionary<string, long> retryAfter = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
    private async void WarmLyrics(string songKey, bool forceRefresh)
    {
        if (string.IsNullOrEmpty(songKey)) return;
        if (!showLyrics || (!forceRefresh && memCache.ContainsKey(songKey))) return;
        long retry;
        if (!forceRefresh && retryAfter.TryGetValue(songKey, out retry) && clock.ElapsedMilliseconds < retry) return;
        if (!loadingKeys.Add(songKey)) return;

        string[] parts = songKey.Split('|');
        string title = parts.Length > 0 ? parts[0].Trim() : "";
        string artist = parts.Length > 1 ? parts[1].Trim() : "";

        double knownDur = 0.0;
        if (observedTitle == (title + " - " + artist) && observedLength > 10.0)
            knownDur = observedLength;
        else if (tsvDurations.ContainsKey(songKey))
            knownDur = tsvDurations[songKey];

        string mid = null;
        tsvIds.TryGetValue(songKey, out mid);

        try
        {
            SongLyricData data = await Task.Run(delegate
            {
                return LyricService.Fetch(title, artist, knownDur, mid, forceRefresh);
            });

            if (data != null && data.Lines.Count > 0)
            {
                retryAfter.Remove(songKey);
                memCache[songKey] = data;
                if (songKey == currentSongKey)
                    adjust = data.Offset;
            }
            else
            {
                // Remember empty miss briefly so we don't hammer network every 450ms
                retryAfter[songKey] = clock.ElapsedMilliseconds + 5000;
            }
        }
        catch
        {
            retryAfter[songKey] = clock.ElapsedMilliseconds + 3000;
        }
        finally
        {
            loadingKeys.Remove(songKey);
        }
    }

    private void SelectSong(string songKey)
    {
        if (string.IsNullOrEmpty(songKey)) return;
        if (!string.Equals(songKey, currentSongKey, StringComparison.Ordinal))
        {
            int sep = songKey.IndexOf('|');
            string rawTitle = sep >= 0 ? songKey.Substring(0, sep).Trim() : songKey.Trim();
            rawSongTitle = rawTitle;
            songTitle = LyricService.CleanDisplayTitle(rawTitle);
            currentArtist = sep >= 0 ? songKey.Substring(sep + 1).Trim() : "";
            seeks.Clear();
            seekEnabled = false;
            currentSongKey = songKey;
            songSwitchedAtMs = clock.ElapsedMilliseconds;
            smtcDurationSec = 0;
            seekLockUntilMs = 0;
            lastPixel = -1;
            handoffUntilMs = 0;
            bridgeStamp = null;

            SongLyricData existing;
            if (memCache.TryGetValue(songKey, out existing))
            {
                adjust = existing.Offset;
            }
            else
            {
                adjust = 0.0;
                line.Hide();
            }
        }
        songConfirmed = true;
        if (showLyrics) WarmLyrics(songKey, false);
    }

    private static string MainSongKey(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return "";
        int dash = title.LastIndexOf(" - ", StringComparison.Ordinal);
        if (dash <= 0) return "";
        return title.Substring(0, dash).Trim() + "|" + title.Substring(dash + 3).Trim();
    }

    private void PrepareSongFromMain()
    {
        if (!showLyrics || main == IntPtr.Zero) return;
        StringBuilder sb = new StringBuilder(512);
        GetWindowText(main, sb, sb.Capacity);
        string key = MainSongKey(sb.ToString().Trim());
        if (key.Length == 0) { mainKey = ""; return; }
        if (key != mainKey || DateTime.UtcNow.Ticks >= nextReadTicks)
        {
            mainKey = key;
            WarmLyrics(key, false);
        }
    }

    private void ShowPendingCard()
    {
        if (!configured || width <= 0 || height <= 0) return;
        string[] parts = mainKey.Split('|');
        welcome.SongTitle = parts.Length == 2 ? parts[0] : "MusicFree";
        welcome.Artist = parts.Length == 2 ? parts[1] : "迷你播放器";
        welcome.Bounds = new Rectangle(anchor.X, anchor.Y, width, height);
        waitUntilMs = clock.ElapsedMilliseconds + 8500;
        paintedFrames = 0;
        welcome.Live = false;

        songConfirmed = false;
        if (!string.IsNullOrEmpty(mainKey)) SelectSong(mainKey);
        else if (showLyrics)
        {
            SmtcSnapshot snap;
            if (smtc.TryRead(out snap) && !string.IsNullOrEmpty(snap.Title) && MatchesMedia(snap.Title, rawSongTitle))
                mainKey = currentSongKey;
            if (!string.IsNullOrEmpty(mainKey)) SelectSong(mainKey);
        }
        if (!welcome.Visible) welcome.Show();
        welcome.Invalidate();
        SetWindowPos(welcome.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        DrawImmediateOnWelcome();
    }

    // -------------------------------------------------------------------------
    // Window Discovery & Main/Mini Transitions
    // -------------------------------------------------------------------------
    private void Locate()
    {
        IntPtr foundMini = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr unused)
        {
            if (!IsWindowVisible(h) || h == minimized) return true;
            StringBuilder cls = new StringBuilder(128);
            GetClassName(h, cls, 128);
            if (!cls.ToString().StartsWith("Chrome_WidgetWin", StringComparison.Ordinal) || !IsPlayerWindow(h))
                return true;

            Rect r;
            if (!GetWindowRect(h, out r)) return true;
            double scale = Math.Max(1u, GetDpiForWindow(h)) / 96.0;
            double lw = r.Width / scale;
            double lh = r.Height / scale;

            if (!IsIconic(h) && Math.Abs(lw - 420.0) < 8.0 && Math.Abs(lh - 120.0) < 8.0)
            {
                foundMini = h;
            }
            else if ((lw > 600.0 && lh > 350.0) || IsIconic(h))
            {
                main = h;
            }
            return true;
        }, IntPtr.Zero);

        IntPtr refHwnd = foundMini != IntPtr.Zero ? foundMini : main;
        if (owner == null && refHwnd != IntPtr.Zero)
        {
            int pid;
            GetWindowThreadProcessId(refHwnd, out pid);
            try { owner = Process.GetProcessById(pid); } catch { }
        }

        if (foundMini != IntPtr.Zero && foundMini != mini)
        {
            mini = foundMini;
            miniTextReady = false;
            InstallMiniHooks(mini);
            mainWasOpen = false;
            switchPending = false;
            switchDeadlineMs = 0;
            songConfirmed = false;
            nextReadTicks = 0;
            lastPixel = -1;
            cachedBarForWinW = -1;
            preparedMiniInvoke = null;

            if (!string.IsNullOrEmpty(mainKey))
            {
                SelectSong(mainKey);
                nextReadTicks = DateTime.UtcNow.Ticks + TimeSpan.FromMilliseconds(500).Ticks;
            }
            mainKey = "";
            firstRun = false;
            dragging = false;
            dragWait = 0;

            Rect r;
            GetWindowRect(mini, out r);
            width = r.Width;
            height = r.Height;

            Rectangle wa = Screen.FromHandle(mini).WorkingArea;
            Point targetPt = configured ? anchor : new Point(wa.Left + (wa.Width - width) / 2, wa.Top);
            Place(targetPt, docked);
            holdUntilMs = clock.ElapsedMilliseconds + 2600;
        }

        if (foundMini != IntPtr.Zero) return;
        if (main == IntPtr.Zero || !IsPlayerWindow(main)) return;

        bool mainVisible = IsWindowVisible(main) && !IsIconic(main);
        if (mainVisible)
        {
            mainWasOpen = true;
            if (!invoking && !switchPending)
            {
                minHandled = false;
                handoffUntilMs = 0;
                bridgeStamp = null;
            }
        }

        if (!invoking && !switchPending && (firstRun || (!mainVisible && !minHandled && (mainWasOpen || IsIconic(main)))))
        {
            firstRun = false;
            minHandled = true;
            mainWasOpen = false;
            RequestMini();
        }
    }

    private static InvokePattern FindMiniButton(IntPtr target)
    {
        AutomationElement root = AutomationElement.FromHandle(target);
        Condition cond = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button),
            new PropertyCondition(AutomationElement.NameProperty, "迷你模式"));
        AutomationElement btn = root.FindFirst(TreeScope.Descendants, cond);
        object pat;
        if (btn != null && btn.TryGetCurrentPattern(InvokePattern.Pattern, out pat))
            return (InvokePattern)pat;
        return null;
    }

    private void RequestMini()
    {
        if (minimized != IntPtr.Zero)
        {
            IntPtr h = minimized;
            minimized = IntPtr.Zero;
            if (IsPlayerWindow(h))
            {
                ShowWindowAsync(h, SW_RESTORE);
                countdown = 0;
                return;
            }
        }

        if (mini != IntPtr.Zero)
        {
            dockExpanded = true;
            holdUntilMs = clock.ElapsedMilliseconds + 2600;
            peekBar.Hide();
            return;
        }

        if (invoking || main == IntPtr.Zero || !IsPlayerWindow(main)) return;

        PrepareSongFromMain();
        if (IsIconic(main) || !IsWindowVisible(main))
            ShowPendingCard();

        invoking = true;
        switchPending = true;
        switchDeadlineMs = clock.ElapsedMilliseconds + 8500;

        InvokePattern cached = preparedMiniInvoke;
        preparedMiniInvoke = null;
        IntPtr target = main;

        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                for (int i = 0; i < 18 && switchPending && IsPlayerWindow(target); i++)
                {
                    InvokePattern pat = null;
                    try { pat = (i == 0 && cached != null) ? cached : FindMiniButton(target); }
                    catch { }

                    if (pat != null)
                    {
                        if (!switchPending) return;
                        try
                        {
                            pat.Invoke();
                            return;
                        }
                        catch (ElementNotAvailableException) { }
                    }
                    Thread.Sleep(90);
                }
                switchPending = false;
            }
            catch
            {
                switchPending = false;
            }
            finally
            {
                invoking = false;
            }
        });
    }

    private void WatchMain()
    {
        if (main == IntPtr.Zero || !mainWasOpen || switchPending || minimized != IntPtr.Zero) return;
        if (!IsWindowVisible(main) || IsIconic(main))
        {
            Locate();
            return;
        }

        long nowMs = clock.ElapsedMilliseconds;
        if (nowMs >= nextWarmMs)
        {
            nextWarmMs = nowMs + 400;
            PrepareSongFromMain();
        }

        if (observing || (lastObservationMs > 0 && nowMs - lastObservationMs <= 260)) return;
        lastObservationMs = nowMs;
        observing = true;
        IntPtr target = main;

        ThreadPool.QueueUserWorkItem(delegate
        {
            try
            {
                InvokePattern pat = preparedMiniInvoke ?? FindMiniButton(target);
                if (IsWindowVisible(target) && !IsIconic(target))
                    preparedMiniInvoke = pat;
                ObserveMainPlayback(AutomationElement.FromHandle(target));
            }
            catch { }
            finally
            {
                observing = false;
            }
        });
    }

    internal void MinimizeMini()
    {
        if (mini == IntPtr.Zero) return;
        mainWasOpen = false;
        minimized = mini;
        RemoveMiniHooks();
        line.Hide();
        grip.Hide();
        if (seekBar != null) seekBar.Hide();
        peekBar.Hide();
        mini = IntPtr.Zero;
        ShowWindowAsync(minimized, SW_MINIMIZE);
    }

    // -------------------------------------------------------------------------
    // UIA Observation & Single-Buffer Pixel Sampling + PLL Sync
    // -------------------------------------------------------------------------
    private static int SecondsOf(string val)
    {
        Match m = Regex.Match((val ?? "").Trim(), @"^(\d+):(\d\d)$");
        if (!m.Success) return -1;
        return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 60
            + int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
    }

    private void ObserveMainPlayback(AutomationElement root)
    {
        string title = root.Current.Name;
        AutomationElement slider = root.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.NameProperty, "播放进度"));
        AutomationElement scope = (slider != null ? TreeWalker.ControlViewWalker.GetParent(slider) : root) ?? root;

        Condition cond = new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
        AutomationElementCollection items = scope.FindAll(TreeScope.Descendants, cond);

        int curSec = -1;
        int totalSec = -1;
        bool? playing = null;
        double speed = 1.0;

        for (int i = items.Count - 1; i >= 0; i--)
        {
            string name = items[i].Current.Name.Trim();
            if (name == "暂停") playing = true;
            else if (name == "播放") playing = false;

            Match sm = Regex.Match(name, @"^倍速\s*([\d.]+)x$");
            double spd;
            if (sm.Success && double.TryParse(sm.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out spd) && spd > 0)
                speed = spd;

            int sec = SecondsOf(name);
            if (sec >= 0)
            {
                if (totalSec < 0) totalSec = sec;
                else { curSec = sec; break; }
            }
        }

        if (curSec < 0 || totalSec <= 0 || curSec > totalSec || title != root.Current.Name) return;

        observedLength = totalSec;
        observedTitle = title;

        double now = clock.Elapsed.TotalSeconds;
        Stamp prev = stamp;
        bool sameTrack = prev != null && prev.Key == title;
        bool isPlaying = playing.HasValue ? playing.Value : (sameTrack && prev.Playing);
        double estSec = curSec + (isPlaying ? 0.35 : 0.0);

        if (sameTrack)
        {
            double pred = prev.Now(now);
            if (pred >= curSec && pred < curSec + 1) estSec = pred;
            if (curSec == prev.Whole + 1 && isPlaying && prev.Playing && (now - prev.At) < 0.55)
                estSec = curSec + Math.Min(0.24, (now - prev.At) * 0.5 * speed);
        }

        stamp = new Stamp
        {
            Key = title,
            Seconds = estSec,
            At = now,
            Playing = isPlaying,
            Whole = curSec,
            Speed = speed
        };
    }

    private bool CanContinueStamp(Stamp info)
    {
        return info != null
            && info.Key == (rawSongTitle + " - " + currentArtist)
            && (clock.Elapsed.TotalSeconds - info.At) < 12.0;
    }

    private void DrawImmediateOnWelcome()
    {
        if (!welcome.Visible || !songConfirmed || !showLyrics) return;
        Stamp s = stamp;
        if (string.IsNullOrEmpty(currentSongKey)) return;
        if (!CanContinueStamp(s))
        {
            // Give fast close/reopen a second source if UI Automation has not sampled yet.
            SmtcSnapshot snap;
            if (!smtc.TryRead(out snap) || !MatchesMedia(snap.Title, rawSongTitle) || snap.DurationSeconds <= 10) return;
            smtcDurationSec = snap.DurationSeconds;
            stamp = s = new Stamp { Key = rawSongTitle + " - " + currentArtist,
                Seconds = snap.PositionSeconds, At = clock.Elapsed.TotalSeconds,
                Whole = (int)snap.PositionSeconds, Playing = snap.Playing, Speed = snap.Rate };
        }

        double nowSec = s.Now(clock.Elapsed.TotalSeconds);
        double dur = ResolveDuration();
        welcome.SetTime(nowSec, dur);

        Rect wr = new Rect { Left = welcome.Left, Top = welcome.Top, Right = welcome.Right, Bottom = welcome.Bottom };
        SongLyricData data;
        if (memCache.TryGetValue(currentSongKey, out data) && data.Lines.Count > 0)
        {
            DrawLyrics(wr, data.Lines, nowSec + adjust);
        }
        else
        {
            if (placeholderVerse == null) placeholderVerse = new Verse { Text = "同步歌词中…" };
            PutLine(wr, placeholderVerse, currentArtist, 0.0);
        }
    }

    private void BeginHandoff()
    {
        bridgeStamp = stamp;
        settleStartClock = clock.Elapsed.TotalSeconds;
        handoffUntilMs = clock.ElapsedMilliseconds + 2600;
        bridgeReadAt = 0.0;
        matchingSamples = 0;
    }

    private async void ReadSongFromMini()
    {
        if (readingSong || mini == IntPtr.Zero) return;
        readingSong = true;
        IntPtr target = mini;

        try
        {
            string key = await Task.Run(delegate
            {
                AutomationElement root = AutomationElement.FromHandle(target);
                AutomationElementCollection texts = root.FindAll(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text));
                if (texts.Count < 2) return "";
                string t = texts[0].Current.Name.Trim();
                string a = texts[1].Current.Name.Split('·')[0].Trim();
                return t + "|" + a;
            });

            if (target != mini) return;
            if (string.IsNullOrEmpty(key) || key.StartsWith("|", StringComparison.Ordinal))
            {
                nextReadTicks = DateTime.UtcNow.Ticks + TimeSpan.FromMilliseconds(60).Ticks;
                return;
            }
            miniTextReady = true;
            SelectSong(key);
        }
        catch
        {
            nextReadTicks = DateTime.UtcNow.Ticks + TimeSpan.FromSeconds(2).Ticks;
        }
        finally
        {
            readingSong = false;
        }
    }

    private double ResolveDuration()
    {
        if (smtcDurationSec > 10.0)
            return smtcDurationSec;

        double dur = 0.0;
        SongLyricData data;
        if (!string.IsNullOrEmpty(currentSongKey) && memCache.TryGetValue(currentSongKey, out data) && data.Duration > 10.0)
            dur = data.Duration;

        if (dur <= 10.0 && tsvDurations.ContainsKey(currentSongKey))
            dur = tsvDurations[currentSongKey];

        if (observedTitle == (rawSongTitle + " - " + currentArtist) && observedLength > 10.0)
        {
            if (dur <= 10.0 || Math.Abs(observedLength - dur) < 12.0)
                dur = observedLength;
        }

        return dur > 10.0 ? dur : 240.0;
    }

    private void EnsureCaptureBuffer(int w, int h)
    {
        if (captureBuf != null && captureBufW == w && captureBufH == h) return;
        if (captureBuf != null) captureBuf.Dispose();
        captureBuf = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        captureBufW = w;
        captureBufH = h;
    }

    private bool CheckMiniPainted(Rect r)
    {
        if (!welcome.Visible) return true;
        // Electron creates a transparent top-level window before rendering. The timeout
        // is only a last resort for themes with a non-purple play button.
        if (clock.ElapsedMilliseconds >= waitUntilMs) return true;

        int bx = r.Left + width * 342 / 420;
        int by = r.Top + height * 29 / 120;
        if (GetAncestor(WindowFromPoint(new Point(bx, by)), GA_ROOT) != mini)
        {
            SetWindowPos(mini, HWND_TOPMOST, 0, 0, 0, 0, RaiseOnly);
            if (line.Visible) SetWindowPos(line.Handle, HWND_TOPMOST, 0, 0, 0, 0, RaiseOnly);
            return false;
        }

        using (Bitmap probe = new Bitmap(3, 1, PixelFormat.Format32bppArgb))
        using (Graphics g = Graphics.FromImage(probe))
        {
            g.CopyFromScreen(bx, by, 0, 0, probe.Size);
            Color c = probe.GetPixel(1, 0);
            bool accent = c.B > 130 && c.B > c.R + 16 && c.B > c.G + 20;
            if (accent || (miniTextReady && c.GetBrightness() > 0.24f)) paintedFrames++;
            else paintedFrames = 0;
        }
        return paintedFrames >= 2;
    }

    private void RenderLyrics(Rect r)
    {
        if (seekBar != null && seekBar.Dragging)
        {
            return;
        }

        // Fast-path: read exact millisecond playback position & duration from Windows SMTC when available
        SmtcSnapshot smtcSnap;
        bool hasSmtc = smtc.TryRead(out smtcSnap) && smtcSnap.Available && smtcSnap.DurationSeconds > 10.0;
        seekEnabled = hasSmtc && smtcSnap.CanSeek && MatchesMedia(smtcSnap.Title, rawSongTitle);
        if (hasSmtc)
        {
            if (!string.IsNullOrEmpty(smtcSnap.Title) && !string.Equals(smtcSnap.Title, lastSmtcTitle, StringComparison.Ordinal))
            {
                lastSmtcTitle = smtcSnap.Title;
                nextReadTicks = 0;
            }
            bool smtcStaleAfterSwitch = !string.IsNullOrEmpty(smtcSnap.Title)
                && !string.IsNullOrEmpty(rawSongTitle)
                && !MatchesMedia(smtcSnap.Title, rawSongTitle);
            if (smtcStaleAfterSwitch || (string.IsNullOrEmpty(smtcSnap.Title) && clock.ElapsedMilliseconds - songSwitchedAtMs < 1500))
            {
                hasSmtc = false;
            }
            else
            {
                smtcDurationSec = smtcSnap.DurationSeconds;
                running = smtcSnap.Playing;
                rate = smtcSnap.Rate;
                if (clock.ElapsedMilliseconds < seekLockUntilMs && Math.Abs(smtcSnap.PositionSeconds - seekTargetSec) <= 1.8)
                    seekLockUntilMs = 0;

                double curPos;
                if (clock.ElapsedMilliseconds >= seekLockUntilMs)
                {
                    curPos = smtcSnap.PositionSeconds;
                    playTime = curPos;
                    lastSampleClock = clock.Elapsed.TotalSeconds;
                }
                else
                {
                    curPos = playTime + (running ? (clock.Elapsed.TotalSeconds - lastSampleClock) * rate : 0.0);
                    if (curPos < 0.0) curPos = 0.0;
                    if (curPos > smtcDurationSec) curPos = smtcDurationSec;
                }
                if (seekBar != null)
                    seekBar.UpdateProgress(curPos, smtcDurationSec);
            }
        }

        // Read the track even when lyrics are disabled: seek must still target this song.
        if (!showLyrics && DateTime.UtcNow.Ticks >= nextReadTicks)
        {
            nextReadTicks = DateTime.UtcNow.Ticks + TimeSpan.FromMilliseconds(600).Ticks;
            ReadSongFromMini();
        }
        if (!showLyrics || menu.Visible)
        {
            lastPixel = -1;
            if (line.Visible) line.Hide();
            return;
        }

        int hiddenY = monitor.Top - height + 4;
        if (docked && !dockExpanded && r.Top <= hiddenY)
        {
            lastPixel = -1;
            if (line.Visible) line.Hide();
            return;
        }

        bool isMoving = grip.Held || dragging || inNativeMoveSize || (r.Top < monitor.Top) || (!locked && GetAsyncKeyState(0x01) < 0 && !(seekBar != null && seekBar.Hovering));
        if (isMoving)
        {
            // During active drag or slide animation: NEVER block UI thread with CopyFromScreen
            // and NEVER hide lyrics; keep advancing smooth karaoke with high-precision clock!
            SongLyricData movingData;
            if (songConfirmed && memCache.TryGetValue(currentSongKey, out movingData) && movingData.Lines.Count > 0)
            {
                double nowC = clock.Elapsed.TotalSeconds;
                double estT = playTime + (running ? (nowC - lastSampleClock) * rate : 0.0) + adjust;
                DrawLyrics(r, movingData.Lines, estT);
            }
            return;
        }

        long utcTicks = DateTime.UtcNow.Ticks;
        if (utcTicks >= nextReadTicks)
        {
            nextReadTicks = utcTicks + TimeSpan.FromMilliseconds(450).Ticks;
            ReadSongFromMini();
        }

        // When SMTC gives live millisecond timeline, skip expensive CopyFromScreen progress polling!
        if (hasSmtc)
        {
            Point safeCheck = new Point(r.Left + width * 50 / 420, r.Top + height * 60 / 120);
            IntPtr topHit = GetAncestor(WindowFromPoint(safeCheck), GA_ROOT);
            bool unobstructed = (topHit == mini || topHit == grip.Handle || (seekBar != null && topHit == seekBar.Handle));
            if (!unobstructed)
            {
                if (clock.ElapsedMilliseconds - lastClearMs > 120 && line.Visible)
                    line.Hide();
                return;
            }

            SongLyricData smtcLyrics;
            if (!songConfirmed || !memCache.TryGetValue(currentSongKey, out smtcLyrics) || smtcLyrics.Lines.Count == 0)
            {
                if (line.Visible) line.Hide();
                return;
            }

            lastClearMs = clock.ElapsedMilliseconds;
            // Lightweight 1x1 backdrop sample every ~2s so LineForm & SeekBarForm blend seamlessly into mini card
            if (++lastBgSampleTick >= 100)
            {
                lastBgSampleTick = 0;
                try
                {
                    using (Bitmap px = new Bitmap(1, 1, PixelFormat.Format32bppArgb))
                    using (Graphics g = Graphics.FromImage(px))
                    {
                        g.CopyFromScreen(r.Left + width * 120 / 420, r.Top + height * 12 / 120, 0, 0, new Size(1, 1));
                        Color bg = px.GetPixel(0, 0);
                        line.SetBackdrop(bg);
                        if (seekBar != null) seekBar.SetBackdrop(bg);
                    }
                }
                catch { }
            }
            double tNow = (clock.ElapsedMilliseconds < seekLockUntilMs)
                ? playTime + (running ? (clock.Elapsed.TotalSeconds - lastSampleClock) * rate : 0.0)
                : smtcSnap.PositionSeconds;
            stamp = new Stamp
            {
                Key = rawSongTitle + " - " + currentArtist,
                Seconds = tNow,
                At = clock.Elapsed.TotalSeconds,
                Playing = smtcSnap.Playing,
                Whole = (int)tNow,
                Speed = smtcSnap.Rate
            };
            DrawLyrics(r, smtcLyrics.Lines, tNow + adjust);
            return;
        }

        int approxBarX = r.Left + width * 104 / 420;
        int barY = r.Top + height * 87 / 120;
        int approxBarW = width * 160 / 420;

        // Check that mini window (or our transparent seek bar right on it) is unobstructed
        IntPtr barHit = GetAncestor(WindowFromPoint(new Point(approxBarX + approxBarW / 2, barY)), GA_ROOT);
        if (barHit != mini && (seekBar == null || barHit != seekBar.Handle))
        {
            if (clock.ElapsedMilliseconds - lastClearMs > 100 && line.Visible)
                line.Hide();
            return;
        }

        SongLyricData songData;
        if (!songConfirmed || !memCache.TryGetValue(currentSongKey, out songData) || songData.Lines.Count == 0)
        {
            if (line.Visible) line.Hide();
            return;
        }

        lastClearMs = clock.ElapsedMilliseconds;
        double nowClock = clock.Elapsed.TotalSeconds;
        double smoothT = playTime + (running ? (nowClock - lastSampleClock) * rate : 0.0) + adjust;

        // Between pixel polls (every 95ms), run silky-smooth 60fps local time advancement!
        if (lastPixel >= 0 && (nowClock - lastPixelSampleClock) < 0.095)
        {
            DrawLyrics(r, songData.Lines, smoothT);
            return;
        }

        lastPixelSampleClock = nowClock;

        // Single consolidated CopyFromScreen covering progress bar + play/pause button + backdrop sample
        int capLeft = r.Left + width * 96 / 420;
        int capTop = r.Top + height * 36 / 120;
        int capRight = r.Left + width * 365 / 420;
        int capBottom = r.Top + height * 114 / 120;
        int capW = Math.Max(32, capRight - capLeft);
        int capH = Math.Max(32, capBottom - capTop);

        EnsureCaptureBuffer(capW, capH);
        using (Graphics g = Graphics.FromImage(captureBuf))
        {
            g.CopyFromScreen(capLeft, capTop, 0, 0, new Size(capW, capH));
        }

        int barRelY = Clamp(barY - capTop, 1, capH - 2);
        int btnCenterX = Clamp((r.Left + width * 342 / 420) - capLeft, 12, capW - 13);
        int btnCenterY = Clamp((r.Top + height * 42 / 120) - capTop, 1, capH - 2);
        int btnHalf = Math.Max(10, width * 11 / 420);

        int filledPx = 0;
        int activeBarW = approxBarW;
        bool isPlayingBtn = running;
        Color sampledBg = Color.Empty;

        BitmapData bd = captureBuf.LockBits(new Rectangle(0, 0, capW, capH), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = bd.Stride;
            int needBytes = stride * capH;
            if (captureBytes == null || captureBytes.Length < needBytes)
                captureBytes = new byte[needBytes];
            byte[] buf = captureBytes;
            Marshal.Copy(bd.Scan0, buf, 0, needBytes);

            // Auto-detect exact progress bar left/right track boundaries once per window width
            if (cachedBarForWinW != width || cachedBarLeft < 0 || cachedBarWidth < 40)
            {
                int scanLo = Clamp((r.Left + width * 98 / 420) - capLeft, 0, capW - 1);
                int scanHi = Clamp((r.Left + width * 272 / 420) - capLeft, scanLo + 10, capW - 1);
                int first = -1, last = -1;
                int rowOff = barRelY * stride;
                for (int x = scanLo; x <= scanHi; x++)
                {
                    int off = rowOff + x * 4;
                    byte b = buf[off], gr = buf[off + 1], rd = buf[off + 2];
                    if (rd > 30 || gr > 30 || b > 30)
                    {
                        if (first < 0) first = x;
                        last = x;
                    }
                }
                if (first >= 0 && (last - first + 1) >= width * 120 / 420)
                {
                    cachedBarLeft = first;
                    cachedBarWidth = last - first + 1;
                    cachedBarForWinW = width;
                }
                else
                {
                    cachedBarLeft = Clamp(approxBarX - capLeft, 0, capW - 1);
                    cachedBarWidth = Math.Min(approxBarW, capW - cachedBarLeft);
                }
            }

            activeBarW = Math.Max(1, cachedBarWidth);

            // 3-row median progress sampling to reject cursor hover/tooltip glitches
            int[] rowFills = new int[3];
            for (int dy = -1; dy <= 1; dy++)
            {
                int rowOff = (barRelY + dy) * stride;
                int fill = 0;
                for (int i = 0; i < activeBarW; i++)
                {
                    int off = rowOff + (cachedBarLeft + i) * 4;
                    byte b = buf[off], gr = buf[off + 1], rd = buf[off + 2];
                    if (b > rd + 18 && b > gr + 22 && b > 95)
                        fill = i + 1;
                }
                rowFills[dy + 1] = fill;
            }
            Array.Sort(rowFills);
            filledPx = rowFills[1]; // median of 3 rows

            // Play/Pause glyph dark-bar transition count inside purple circle (2 dark bars = Pause icon => playing)
            int x0 = Clamp(btnCenterX - btnHalf, 0, capW - 1);
            int x1 = Clamp(btnCenterX + btnHalf, x0, capW - 1);
            int votes = 0;
            for (int dy = -1; dy <= 1; dy++)
            {
                int rowOff = (btnCenterY + dy) * stride;
                int segments = 0;
                bool inDark = false;
                for (int x = x0; x <= x1; x++)
                {
                    int off = rowOff + x * 4;
                    byte b = buf[off], gr = buf[off + 1], rd = buf[off + 2];
                    bool dark = (b < 130 && rd < 115 && gr < 115);
                    if (dark && !inDark) segments++;
                    inDark = dark;
                }
                if (segments == 2) votes++;
                else if (segments == 1) votes--;
            }
            if (Math.Abs(votes) >= 2) isPlayingBtn = votes > 0;

            // Periodic backdrop color sampling below the progress bar (eliminates dark-patch seam)
            if (++lastBgSampleTick >= 15)
            {
                lastBgSampleTick = 0;
                int bgY = Clamp(capH - 4, 0, capH - 1);
                int bgX = Clamp(cachedBarLeft + activeBarW / 2, 0, capW - 1);
                int off = bgY * stride + bgX * 4;
                sampledBg = Color.FromArgb(buf[off + 2], buf[off + 1], buf[off]);
            }
        }
        finally
        {
            captureBuf.UnlockBits(bd);
        }

        if (!sampledBg.IsEmpty)
        {
            line.SetBackdrop(sampledBg);
            if (seekBar != null) seekBar.SetBackdrop(sampledBg);
        }

        double duration = ResolveDuration();
        Stamp bridge = bridgeStamp;
        if (clock.ElapsedMilliseconds < handoffUntilMs && CanContinueStamp(bridge))
        {
            double now = clock.Elapsed.TotalSeconds;
            double bridgeSec = bridge.Now(now);
            double secPerPx = duration / activeBarW;
            double diff = Math.Abs(bridgeSec - filledPx * secPerPx);

            if (now - bridgeReadAt >= 0.06)
            {
                bridgeReadAt = now;
                if (diff <= Math.Max(1.45, secPerPx * 1.55)) matchingSamples++;
                else matchingSamples = 0;
            }

            if (now - settleStartClock >= 0.85 && matchingSamples >= 3)
            {
                playTime = bridgeSec;
                lastSampleClock = now;
                lastMotionClock = now;
                rate = 1.0;
                lastPixel = filledPx;
                motionCount = 0;
                inferredPlaying = false;
                handoffUntilMs = 0;
                bridgeStamp = null;
            }
            else
            {
                if (now - settleStartClock > 0.65 && bridge.Playing != isPlayingBtn && matchingSamples >= 2)
                {
                    bridgeStamp = new Stamp
                    {
                        Key = bridge.Key,
                        At = now,
                        Seconds = bridgeSec,
                        Playing = isPlayingBtn,
                        Whole = (int)bridgeSec,
                        Speed = bridge.Speed
                    };
                }
                DrawLyrics(r, songData.Lines, bridgeSec + adjust);
                return;
            }
        }

        double synced = UpdatePositionPll(filledPx, activeBarW, duration, isPlayingBtn);
        if (seekBar != null) seekBar.UpdateProgress(synced, duration);
        stamp = new Stamp
        {
            Key = rawSongTitle + " - " + currentArtist,
            Seconds = synced,
            At = clock.Elapsed.TotalSeconds,
            Playing = running,
            Whole = (int)synced,
            Speed = 1.0
        };

        DrawLyrics(r, songData.Lines, synced + adjust);
    }

    private double UpdatePositionPll(int pixel, int widthPx, double duration, bool playing)
    {
        double now = clock.Elapsed.TotalSeconds;
        double secPerPx = duration / Math.Max(1, widthPx);
        double pxTime = pixel * secPerPx;
        double dt = now - lastSampleClock;

        bool continuous = lastPixel >= 0
            && dt <= 1.2
            && Math.Abs(pixel - lastPixel) * secPerPx <= Math.Max(3.0 * secPerPx, 3.0)
            && (pixel > 0 || lastPixel < 2);

        if (!continuous)
        {
            playTime = pxTime;
            rate = 1.0;
            lastMotionClock = now;
            motionCount = 0;
            inferredPlaying = false;
        }
        else
        {
            if (running) playTime += dt * rate;
            if (pixel > lastPixel)
            {
                if (!playing && ++motionCount >= 2) inferredPlaying = true;
                lastMotionClock = now;
                // True transition occurs at the left edge of the newly lit pixel (~0.5px earlier)
                double err = (pxTime - secPerPx * 0.5) - playTime;
                if (Math.Abs(err) > Math.Max(1.6, secPerPx * 1.5))
                    playTime = pxTime - secPerPx * 0.5;
                rate = 1.0 + Math.Max(-0.12, Math.Min(0.12, err * 0.5));
            }
        }

        // Instant resume when user unpauses so lyrics never stall waiting for next progress pixel
        if (!wasPlayButton && playing)
        {
            lastMotionClock = now;
            rate = 1.0;
        }

        if ((wasPlayButton && !playing) || (now - lastMotionClock) > secPerPx * 2.4 + 0.8)
        {
            motionCount = 0;
            inferredPlaying = false;
        }

        wasPlayButton = playing;
        lastSampleClock = now;
        if (!playing && !inferredPlaying)
        {
            running = false;
        }
        else
        {
            running = (now - lastMotionClock) < (playing ? secPerPx * 2.4 + 0.8 : secPerPx * 1.6 + 0.35);
        }
        lastPixel = pixel;
        return playTime;
    }

    private void DrawLyrics(Rect r, SortedList<double, Verse> lyrics, double t)
    {
        int idx = lyrics.Count - 1;
        while (idx >= 0 && lyrics.Keys[idx] > t) idx--;
        if (idx < 0) idx = 0;
        while (idx > 0 && lyrics.Values[idx].Text.Length == 0) idx--;

        int nextIdx = idx + 1;
        while (nextIdx < lyrics.Count && lyrics.Values[nextIdx].Text.Length == 0) nextIdx++;
        string preview = nextIdx < lyrics.Count ? lyrics.Values[nextIdx].Text : "";

        PutLine(r, lyrics.Values[idx], preview, t);
    }

    private void PutLine(Rect r, Verse row, string preview, double t)
    {
        Rectangle bounds = CalcLineRect(r.Left, r.Top);
        if (line.Bounds != bounds)
        {
            int flags = SWP_NOZORDER | SWP_NOACTIVATE | (line.Width == bounds.Width && line.Height == bounds.Height ? SWP_NOSIZE : 0);
            SetWindowPos(line.Handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, flags);
        }
        line.UpdateText(row, preview, t, songTitle);
        bool justShown = false;
        if (!line.Visible)
        {
            line.Show();
            line.Update();
            justShown = true;
        }
        if (justShown || grip.RaisedToTop || countdown == 11)
        {
            SetWindowPos(line.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }

    // -------------------------------------------------------------------------
    // Smart Adaptive Main Loop (High-FPS active, ultra-low-CPU idle/hidden)
    // -------------------------------------------------------------------------
    private void SetTimerInterval(int ms)
    {
        if (timer.Interval != ms) timer.Interval = ms;
    }

    private bool IsFullscreenAppOnMonitor()
    {
        if (!hideInFullscreen) return false;
        long now = clock.ElapsedMilliseconds;
        if (now < nextFullscreenCheckMs) return fullscreenActive;
        nextFullscreenCheckMs = now + 500;

        try
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == mini || fg == main || fg == grip.Handle || fg == line.Handle || fg == peekBar.Handle || (seekBar != null && fg == seekBar.Handle))
            {
                fullscreenActive = false;
                return false;
            }
            StringBuilder cls = new StringBuilder(64);
            GetClassName(fg, cls, 64);
            string cn = cls.ToString();
            if (cn == "Progman" || cn == "WorkerW" || cn == "Shell_TrayWnd" || cn == "Shell_SecondaryTrayWnd")
            {
                fullscreenActive = false;
                return false;
            }
            Rect fr;
            if (!GetWindowRect(fg, out fr))
            {
                fullscreenActive = false;
                return false;
            }
            Rectangle sb = Screen.FromPoint(new Point(anchor.X + width / 2, monitor.Top + 10)).Bounds;
            fullscreenActive = (fr.Left <= sb.Left + 2 && fr.Top <= sb.Top + 2
                && fr.Right >= sb.Right - 2 && fr.Bottom >= sb.Bottom - 2);
            return fullscreenActive;
        }
        catch
        {
            fullscreenActive = false;
            return false;
        }
    }

    private void UpdatePeekBar(bool hiddenAtTop, bool arming)
    {
        if (!hiddenAtTop || !showPeekBar || !docked || locked || mini == IntPtr.Zero || IsFullscreenAppOnMonitor())
        {
            if (peekBar.Visible) peekBar.Hide();
            return;
        }

        int barW = Math.Max(64, Math.Min(120, width * 22 / 100));
        int barH = Math.Max(3, height * 3 / 120);
        int barX = anchor.X + (width - barW) / 2;
        int barY = monitor.Top;
        Rectangle rect = new Rectangle(barX, barY, barW, barH);
        if (peekBar.Bounds != rect) peekBar.Bounds = rect;

        peekBar.SetStyle(ThemePalette.For(currentTheme).PeekAccent, arming);
        bool justShown = false;
        if (!peekBar.Visible)
        {
            peekBar.Show();
            justShown = true;
        }
        long now = clock.ElapsedMilliseconds;
        if (justShown || now >= nextPeekRaiseMs)
        {
            nextPeekRaiseMs = now + 1000;
            SetWindowPos(peekBar.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }

    private const string WakeName = @"Local\MusicFreeMini.Show";
    private static EventWaitHandle wake;

    private void WakeExistingWindow()
    {
        if (main != IntPtr.Zero && IsPlayerWindow(main) && IsWindowVisible(main) && !IsIconic(main) && mini == IntPtr.Zero)
        {
            SetForegroundWindow(main);
            return;
        }
        if (mini == IntPtr.Zero && minimized == IntPtr.Zero) Locate();
        if (main != IntPtr.Zero && IsWindowVisible(main) && !IsIconic(main) && mini == IntPtr.Zero && minimized == IntPtr.Zero)
        {
            SetForegroundWindow(main);
            return;
        }
        if (!switchPending) RequestMini();
        if (mini != IntPtr.Zero)
        {
            dockExpanded = true;
            MoveMiniY(anchor.Y);
            RaisePlayerGroup();
        }
        countdown = 0;
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    private void Tick(object sender, EventArgs args)
    {
        if (wake != null && wake.WaitOne(0)) WakeExistingWindow();
        if (--countdown <= 0)
        {
            countdown = 12;
            if (owner != null && owner.HasExited)
            {
                ExitThread();
                return;
            }
            if (owner == null && ++missingOwnerChecks > 220)
            {
                ExitThread();
                return;
            }

            if (minimized != IntPtr.Zero && (!IsIconic(minimized) || !IsPlayerWindow(minimized)))
                minimized = IntPtr.Zero;

            if (mini == IntPtr.Zero && minimized == IntPtr.Zero)
                Locate();
        }

        // No active mini window yet
        if (mini == IntPtr.Zero)
        {
            peekBar.Hide();
            if (switchPending)
            {
                SetTimerInterval(24);
                DrawImmediateOnWelcome();
                Locate();
                if (switchPending && clock.ElapsedMilliseconds > switchDeadlineMs)
                    switchPending = false;
            }
            else
            {
                SetTimerInterval(100);
                if (welcome.Visible)
                {
                    welcome.Hide();
                    line.Hide();
                }
                WatchMain();
            }
            return;
        }

        // Verify mini window still alive & visible
        Rect r;
        if (!IsWindowVisible(mini) || IsIconic(mini) || !GetWindowRect(mini, out r))
        {
            RemoveMiniHooks();
            welcome.Hide();
            line.Hide();
            grip.Hide();
            if (seekBar != null) seekBar.Hide();
            peekBar.Hide();
            lastPixel = -1;
            mini = IntPtr.Zero;
            countdown = 0;
            lastObservationMs = 0;
            preparedMiniInvoke = null;
            minHandled = true;
            SetTimerInterval(80);
            return;
        }

        bool leftDown = GetAsyncKeyState(0x01) < 0;
        bool rightDown = GetAsyncKeyState(0x02) < 0;

        // Keep mini window anchored when not dragging
        if (!grip.Held && !dragging && !inNativeMoveSize && !leftDown && (r.Left != anchor.X || r.Top != expectedY))
        {
            MoveMiniY(expectedY);
            if (!GetWindowRect(mini, out r)) return;
        }

        grip.Sync(r);
        if (seekBar != null && !welcome.Visible) seekBar.Sync(r);
        if (grip.Held)
        {
            RenderLyrics(r);
            holdUntilMs = clock.ElapsedMilliseconds + 800;
            SetTimerInterval(16);
            return;
        }
        if (seekBar != null && seekBar.Dragging)
        {
            holdUntilMs = clock.ElapsedMilliseconds + 1000;
            SetTimerInterval(16);
            return;
        }

        try
        {
            if (welcome.Visible && !miniTextReady && DateTime.UtcNow.Ticks >= nextReadTicks)
            {
                nextReadTicks = DateTime.UtcNow.Ticks + TimeSpan.FromMilliseconds(250).Ticks;
                ReadSongFromMini();
            }
            if (!CheckMiniPainted(r))
            {
                DrawImmediateOnWelcome();
                holdUntilMs = clock.ElapsedMilliseconds + 2600;
                SetTimerInterval(20);
                return;
            }

            if (welcome.Visible)
            {
                if (welcome.Live) BeginHandoff();
                holdUntilMs = clock.ElapsedMilliseconds + 2600;
                welcome.Hide();
            }

            RenderLyrics(r);
        }
        catch (Win32Exception)
        {
            line.Hide();
        }

        Point cursor = Cursor.Position;

        // Keep mini window topmost when floating freely
        if (countdown == 11 && !menu.Visible && !leftDown && !docked && !dragging && !inNativeMoveSize)
        {
            Point probe = new Point(r.Left + width * 4 / 5, r.Top + height / 2);
            if (GetAncestor(WindowFromPoint(probe), GA_ROOT) != mini)
                RaisePlayerGroup();
        }

        // Right-click anywhere on mini window opens our companion menu
        if (rightDown && !rightWasDown && GetAncestor(WindowFromPoint(cursor), GA_ROOT) == mini)
        {
            holdUntilMs = clock.ElapsedMilliseconds + 1500;
            menu.Show(cursor);
        }
        rightWasDown = rightDown;

        if (menu.Visible)
        {
            holdUntilMs = clock.ElapsedMilliseconds + 700;
            SetTimerInterval(35);
            return;
        }

        // Handle native dragging of the mini window itself (if user drags non-grip regions)
        bool movedAway = Math.Abs(r.Left - anchor.X) > 2 || Math.Abs(r.Top - expectedY) > 2;
        if ((leftDown || inNativeMoveSize) && !locked && !(seekBar != null && (seekBar.Hovering || seekBar.Dragging)))
        {
            if (movedAway || inNativeMoveSize)
            {
                dragging = true;
                dragWait = 2;
                SyncOverlayImmediate(r.Left, r.Top, true);
                SetTimerInterval(16);
            }
            return;
        }

        if (dragging && !locked)
        {
            if (--dragWait > 0) return;
            dragging = false;
            width = r.Width;
            height = r.Height;
            Rectangle wa = Screen.FromHandle(mini).WorkingArea;
            Place(new Point(r.Left, r.Top), r.Top <= wa.Top + 10);
            return;
        }

        if (!locked && movedAway && r.Top >= monitor.Top && !leftDown)
        {
            Rectangle wa = Screen.FromHandle(mini).WorkingArea;
            Place(new Point(r.Left, r.Top), r.Top <= wa.Top + 10);
            return;
        }

        // Non-docked or locked mode: stay pinned at anchor
        if (!docked || locked)
        {
            peekBar.Hide();
            if (r.Left != anchor.X || r.Top != anchor.Y)
                MoveMiniY(anchor.Y);
            SetTimerInterval((showLyrics && running && line.Visible) ? 20 : 80);
            return;
        }

        // Top-docked auto-hide with anti-accidental hover confirm & smooth slide animation
        long nowMs = clock.ElapsedMilliseconds;
        bool inFullscreen = IsFullscreenAppOnMonitor();
        bool inHorizontalBand = cursor.X >= anchor.X && cursor.X < anchor.X + width;
        bool inTopTrigger = !inFullscreen && inHorizontalBand && cursor.Y >= monitor.Top && cursor.Y <= monitor.Top + 6;
        bool overVisibleMini = inHorizontalBand && cursor.Y >= monitor.Top && cursor.Y < Math.Max(monitor.Top + 6, r.Bottom + 6);

        if (dockExpanded)
        {
            hoverArming = false;
            if (overVisibleMini && !inFullscreen)
            {
                holdUntilMs = nowMs + autoHideDelayMs;
            }
            else if (nowMs >= holdUntilMs || inFullscreen)
            {
                dockExpanded = false;
            }
        }
        else
        {
            if (inTopTrigger)
            {
                if (!hoverArming)
                {
                    hoverArming = true;
                    hoverEnterMs = nowMs;
                }
                if (nowMs - hoverEnterMs >= hoverRevealMs)
                {
                    dockExpanded = true;
                    hoverArming = false;
                    holdUntilMs = nowMs + autoHideDelayMs;
                }
            }
            else
            {
                hoverArming = false;
            }
        }

        int hiddenY = monitor.Top - height + 2;
        int targetY = dockExpanded ? monitor.Top : hiddenY;
        int dy = targetY - r.Top;
        bool animatingSlide = Math.Abs(dy) > 0;

        if (animatingSlide)
        {
            int nextY = Math.Abs(dy) <= 3 ? targetY : r.Top + (int)Math.Round(dy * 0.38);
            if (nextY == r.Top) nextY = r.Top + Math.Sign(dy);
            MoveMiniY(nextY);
            peekBar.Hide();
            SetTimerInterval(16);
        }
        else
        {
            bool fullyHidden = !dockExpanded && r.Top <= hiddenY + 1;
            UpdatePeekBar(fullyHidden, hoverArming);

            if (fullyHidden)
            {
                // Ultra-low CPU sleep when tucked away at top edge
                SetTimerInterval(hoverArming ? 25 : 75);
            }
            else
            {
                // Smooth 50fps karaoke when playing, relaxed 75ms when paused
                SetTimerInterval((showLyrics && running && line.Visible) ? 20 : 75);
            }
        }
    }

    protected override void ExitThreadCore()
    {
        timer.Stop();
        seeks.Clear();
        RemoveMiniHooks();
        if (captureBuf != null) { captureBuf.Dispose(); captureBuf = null; }
        welcome.Dispose();
        peekBar.Dispose();
        line.Dispose();
        if (grip != null) grip.Dispose();
        if (seekBar != null) seekBar.Dispose();
        tray.Visible = false;
        tray.Dispose();
        menu.Dispose();
        if (owner != null) owner.Dispose();
        base.ExitThreadCore();
    }

    private static bool IsPlayerRunning()
    {
        Process[] players = Process.GetProcessesByName("MusicFree");
        try { return players.Length > 0; }
        finally { foreach (Process p in players) p.Dispose(); }
    }

    private static void LogError(string tag, Exception ex)
    {
        try
        {
            Directory.CreateDirectory(ConfigDir);
            string msg = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}: {2}\r\n", DateTime.Now, tag, ex);
            File.AppendAllText(Path.Combine(ConfigDir, "last_error.log"), msg, Encoding.UTF8);
        }
        catch { }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { LogError("UIThread", e.Exception); };
        AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
        {
            Exception ex = e.ExceptionObject as Exception;
            if (ex != null) LogError("Unhandled", ex);
        };
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        if (args.Length > 0)
        {
            Environment.ExitCode = MiniSetup.Run(args[0]);
            return;
        }

        bool created;
        using (wake = new EventWaitHandle(false, EventResetMode.AutoReset, WakeName))
        using (Mutex mutex = new Mutex(true, @"Local\MusicFreeMiniSession", out created))
        {
            if (!created)
            {
                wake.Set();
                return;
            }
            try
            {
                PlayerPath = MiniSetup.ResolvePlayer();
                if (PlayerPath == null) return;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "MusicFree MiniDock", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (!IsPlayerRunning())
            {
                try
                {
                    using (Process started = Process.Start(new ProcessStartInfo(PlayerPath)
                    {
                        WorkingDirectory = Path.GetDirectoryName(PlayerPath),
                        UseShellExecute = true
                    })) { }
                }
                catch (Exception ex)
                {
                    LogError("Launch", ex);
                    MessageBox.Show(ex.Message, "MusicFree MiniDock", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }
            Application.Run(new MusicFreeMiniApp());
        }
    }
}
