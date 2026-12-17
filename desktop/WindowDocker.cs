using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace BalatroAssistant
{
    public enum DockMode
    {
        Right = 0,
        Left = 1,
        Free = 2
    }

    public struct PixelRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public PixelRect(int left, int top, int right, int bottom)
        {
            Left = left;
            Top = top;
            Right = right;
            Bottom = bottom;
        }

        public int Width { get { return Math.Max(0, Right - Left); } }
        public int Height { get { return Math.Max(0, Bottom - Top); } }

        public bool EqualsRect(PixelRect other)
        {
            return Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;
        }
    }

    public class DockLayoutResult
    {
        public bool ShouldDock;
        public bool IsFullscreenOverlay;
        public PixelRect TargetVisibleRect;
    }

    public static class WindowDockMath
    {
        public const int VkQ = 0x51;

        public static PixelRect SanitizeVisibleRect(PixelRect raw, PixelRect ext)
        {
            if (ext.Width <= 0 || ext.Height <= 0) return raw;
            if (Math.Abs(ext.Left - raw.Left) <= 32 &&
                Math.Abs(ext.Top - raw.Top) <= 32 &&
                Math.Abs(ext.Right - raw.Right) <= 32 &&
                Math.Abs(ext.Bottom - raw.Bottom) <= 32)
            {
                return ext;
            }
            return raw;
        }

        public static bool IsFullscreenLike(PixelRect gameVis, PixelRect monitor, PixelRect workArea, bool isMaximized, bool hasCaption)
        {
            if (isMaximized || !hasCaption) return true;
            if (monitor.Width > 0 && monitor.Height > 0 &&
                gameVis.Width >= monitor.Width - 20 && gameVis.Height >= monitor.Height - 20)
                return true;
            if (workArea.Width > 0 && workArea.Height > 0 &&
                gameVis.Width >= workArea.Width - 20 && gameVis.Height >= workArea.Height - 20)
                return true;
            return false;
        }

        public static DockLayoutResult ComputeLayout(
            DockMode mode,
            PixelRect gameVis,
            PixelRect monitor,
            PixelRect workArea,
            PixelRect virtualScreen,
            int preferredWidthPx,
            int minWidthPx,
            int minHeightPx,
            bool isMaximized,
            bool hasCaption)
        {
            var res = new DockLayoutResult();
            if (mode == DockMode.Free || gameVis.Width <= 0 || gameVis.Height <= 0)
                return res;

            res.ShouldDock = true;
            bool overlay = IsFullscreenLike(gameVis, monitor, workArea, isMaximized, hasCaption);
            res.IsFullscreenOverlay = overlay;

            int minW = Math.Max(200, minWidthPx);
            int minH = Math.Max(160, minHeightPx);

            if (overlay)
            {
                PixelRect frame = isMaximized && hasCaption && workArea.Width > 0
                    ? workArea
                    : (monitor.Width > 0 && monitor.Height > 0 ? monitor : gameVis);
                int maxOverlayW = Math.Max(minW, (int)Math.Round(frame.Width * 0.45));
                int w = Math.Max(minW, Math.Min(preferredWidthPx, maxOverlayW));
                if (w > frame.Width) w = frame.Width;
                int left = (mode == DockMode.Left) ? frame.Left : (frame.Right - w);
                int h = Math.Max(minH, frame.Height);
                res.TargetVisibleRect = new PixelRect(left, frame.Top, left + w, frame.Top + h);
                return res;
            }

            // Windowed mode: attach cleanly outside the chosen side, matching exact game window height.
            int targetH = Math.Max(minH, gameVis.Height);
            int targetTop = gameVis.Top;
            int availW = virtualScreen.Width > 0 ? virtualScreen.Width : (monitor.Width > 0 ? monitor.Width : 1920);
            int dockW = Math.Max(minW, Math.Min(preferredWidthPx, Math.Max(minW, availW / 2)));
            int dockLeft = (mode == DockMode.Left) ? (gameVis.Left - dockW) : gameVis.Right;

            if (virtualScreen.Width > 0)
            {
                if (dockLeft + dockW > virtualScreen.Right) dockLeft = virtualScreen.Right - dockW;
                if (dockLeft < virtualScreen.Left) dockLeft = virtualScreen.Left;
            }
            if (virtualScreen.Height > 0)
            {
                if (targetTop + targetH > virtualScreen.Bottom) targetTop = Math.Max(virtualScreen.Top, virtualScreen.Bottom - targetH);
                if (targetTop < virtualScreen.Top) targetTop = virtualScreen.Top;
            }

            res.TargetVisibleRect = new PixelRect(dockLeft, targetTop, dockLeft + dockW, targetTop + targetH);
            return res;
        }

        public static bool NeedsDwmCompositionNudge(PixelRect gameRaw, PixelRect monitor, bool hasCaption)
        {
            if (hasCaption || monitor.Width <= 0 || monitor.Height <= 0) return false;
            return gameRaw.Left == monitor.Left &&
                   gameRaw.Top == monitor.Top &&
                   gameRaw.Width == monitor.Width &&
                   gameRaw.Height == monitor.Height;
        }

        public static bool ShouldToggleOverlayOnKey(
            DockMode mode,
            int vkCode,
            bool isRepeat,
            bool modifiersHeld,
            IntPtr foregroundHwnd,
            IntPtr gameHwnd,
            IntPtr assistantHwnd,
            bool assistantTextInputFocused)
        {
            if (mode == DockMode.Free || vkCode != VkQ || isRepeat || modifiersHeld) return false;
            if (foregroundHwnd == IntPtr.Zero) return false;
            if (foregroundHwnd == gameHwnd) return true;
            if (foregroundHwnd == assistantHwnd && !assistantTextInputFocused) return true;
            return false;
        }
    }

    public static class UiPreferences
    {
        private static string GetPath()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(local, "BalatroAssistant", "ui.cfg");
        }

        public static DockMode LoadDockMode()
        {
            try
            {
                string path = GetPath();
                if (!File.Exists(path)) return DockMode.Right;
                foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                {
                    if (line.StartsWith("dock=", StringComparison.OrdinalIgnoreCase))
                    {
                        string val = line.Substring(5).Trim();
                        if (string.Equals(val, "Left", StringComparison.OrdinalIgnoreCase)) return DockMode.Left;
                        if (string.Equals(val, "Free", StringComparison.OrdinalIgnoreCase)) return DockMode.Free;
                        return DockMode.Right;
                    }
                }
            }
            catch { }
            return DockMode.Right;
        }

        public static void SaveDockMode(DockMode mode)
        {
            try
            {
                string path = GetPath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, "dock=" + mode.ToString() + "\n", new UTF8Encoding(false));
            }
            catch { }
        }
    }

    public class WindowDocker : IDisposable
    {
        private const int GWL_STYLE = -16;
        private const int WS_CAPTION = 0x00C00000;
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_SHOWWINDOW = 0x0040;
        private const uint SWP_NOSENDCHANGING = 0x0400;
        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const int SM_XVIRTUALSCREEN = 76;
        private const int SM_YVIRTUALSCREEN = 77;
        private const int SM_CXVIRTUALSCREEN = 78;
        private const int SM_CYVIRTUALSCREEN = 79;

        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        private const uint EVENT_SYSTEM_MOVESIZEEND = 0x000B;
        private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
        private const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
        private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        private const int OBJID_WINDOW = 0;

        private const int VK_CONTROL = 0x11;
        private const int VK_MENU = 0x12;
        private const int VK_LWIN = 0x5B;
        private const int VK_RWIN = 0x5C;

        private static readonly IntPtr HWND_TOP = IntPtr.Zero;
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
            public PixelRect ToPixelRect() { return new PixelRect(Left, Top, Right, Bottom); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
        [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
        [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hWinEventHook);
        [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        private readonly Window window;
        private readonly Func<bool> isTextInputFocused;
        private readonly Func<bool> hasActiveNotice;
        private readonly Func<double> getTargetOpacity;
        private readonly Action<bool> onOverlayModeChanged;

        private IntPtr myHwnd;
        private IntPtr gameHwnd;
        private uint hookedPid;
        private IntPtr locHook;
        private IntPtr stateHook;

        // Keep strong delegate reference so GC never collects native WinEvent callback thunk.
        private readonly WinEventDelegate winEventCallback;

        private readonly DispatcherTimer discoveryTimer;
        private readonly DispatcherTimer hotkeyTimer;

        private DockMode mode;
        private bool isOverlayMode;
        private bool overlayVisible = true;
        private bool windowedCollapsedByUser;
        private bool overlaySuppressedWhileMinimized;
        private bool hasCompletedInitialSync;
        private bool applyingBounds;
        private bool qWasDown;
        private bool savedUserTopmost = true;
        private double preferredWidthDip = 640.0;
        private PixelRect lastAppliedVisibleRect;
        private bool disposed;

        public DockMode Mode { get { return mode; } }
        public bool IsOverlayMode { get { return isOverlayMode; } }
        public bool IsOverlayVisible { get { return overlayVisible; } }

        public WindowDocker(
            Window targetWindow,
            DockMode initialMode,
            Func<bool> textInputFocusedCheck,
            Func<bool> activeNoticeCheck,
            Func<double> targetOpacityGetter,
            Action<bool> overlayModeChangedCallback)
        {
            window = targetWindow;
            mode = initialMode;
            isTextInputFocused = textInputFocusedCheck;
            hasActiveNotice = activeNoticeCheck;
            getTargetOpacity = targetOpacityGetter;
            onOverlayModeChanged = overlayModeChangedCallback;

            winEventCallback = OnWinEvent;

            discoveryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            discoveryTimer.Tick += (s, e) => SyncWithGame(false);

            // 30ms GetAsyncKeyState edge detector: immune to Windows WH_KEYBOARD_LL 300ms timeout eviction
            // and IME/PowerToys hook chain conflicts; catches ultra-short taps via bit 0 (0x0001).
            hotkeyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            hotkeyTimer.Tick += OnHotkeyPoll;

            window.Loaded += OnWindowLoaded;
            window.SizeChanged += OnAssistantSizeChanged;
            window.Closed += (s, e) => Dispose();
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            myHwnd = new WindowInteropHelper(window).Handle;
            savedUserTopmost = window.Topmost;
            preferredWidthDip = Math.Max(window.MinWidth, Math.Min(1000.0, window.Width));

            SyncWithGame(true);
            hasCompletedInitialSync = true;
            discoveryTimer.Start();
            hotkeyTimer.Start();
        }

        private void OnAssistantSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (applyingBounds || !window.IsVisible) return;
            if (e.WidthChanged && e.NewSize.Width >= window.MinWidth && e.NewSize.Width <= 1100.0)
            {
                preferredWidthDip = e.NewSize.Width;
                if (mode != DockMode.Free && gameHwnd != IntPtr.Zero && IsWindow(gameHwnd) && !IsIconic(gameHwnd))
                    ApplyDockGeometry(false);
            }
        }

        public void SetMode(DockMode newMode)
        {
            if (mode == newMode) return;
            mode = newMode;
            UiPreferences.SaveDockMode(mode);

            if (mode == DockMode.Free)
            {
                windowedCollapsedByUser = false;
                ExitOverlayMode(true);
                lastAppliedVisibleRect = default(PixelRect);
                return;
            }

            windowedCollapsedByUser = false;
            lastAppliedVisibleRect = default(PixelRect);
            SyncWithGame(true);
        }

        public void ToggleOverlayFromUser()
        {
            if (mode == DockMode.Free || gameHwnd == IntPtr.Zero)
            {
                EnsureVisibleStandalone();
                return;
            }
            if (isOverlayMode)
            {
                SetOverlayVisible(!overlayVisible, true);
            }
            else
            {
                windowedCollapsedByUser = !windowedCollapsedByUser;
                if (windowedCollapsedByUser) HideOverlayNow(true);
                else ApplyDockGeometry(true);
            }
        }

        private void EnsureVisibleStandalone()
        {
            window.Opacity = getTargetOpacity();
            window.ShowActivated = true;
            if (!window.IsVisible) window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
            if (myHwnd != IntPtr.Zero) SetForegroundWindow(myHwnd);
        }

        private void OnHotkeyPoll(object sender, EventArgs e)
        {
            if (disposed || myHwnd == IntPtr.Zero) return;
            short ks = GetAsyncKeyState(WindowDockMath.VkQ);
            bool downNow = (ks & 0x8000) != 0;
            bool tappedSinceLast = (ks & 0x0001) != 0;

            if (mode == DockMode.Free || gameHwnd == IntPtr.Zero)
            {
                qWasDown = downNow;
                return;
            }

            IntPtr fg = GetForegroundWindow();
            bool mods = (GetAsyncKeyState(VK_CONTROL) < 0) ||
                        (GetAsyncKeyState(VK_MENU) < 0) ||
                        (GetAsyncKeyState(VK_LWIN) < 0) ||
                        (GetAsyncKeyState(VK_RWIN) < 0);
            bool textFocused = isTextInputFocused != null && isTextInputFocused();
            bool risingEdge = (downNow && !qWasDown) || (!downNow && !qWasDown && tappedSinceLast);
            qWasDown = downNow;

            if (!risingEdge) return;

            if (WindowDockMath.ShouldToggleOverlayOnKey(mode, WindowDockMath.VkQ, false, mods, fg, gameHwnd, myHwnd, textFocused))
            {
                ToggleOverlayFromUser();
            }
        }

        private void UpdateWinEventHooks(uint targetPid)
        {
            if (targetPid == hookedPid && locHook != IntPtr.Zero) return;
            UnhookWinEvents();
            hookedPid = targetPid;
            if (targetPid == 0) return;

            try
            {
                locHook = SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, winEventCallback, targetPid, 0, WINEVENT_OUTOFCONTEXT);
                stateHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, winEventCallback, targetPid, 0, WINEVENT_OUTOFCONTEXT);
            }
            catch { }
        }

        private void UnhookWinEvents()
        {
            if (locHook != IntPtr.Zero) { UnhookWinEvent(locHook); locHook = IntPtr.Zero; }
            if (stateHook != IntPtr.Zero) { UnhookWinEvent(stateHook); stateHook = IntPtr.Zero; }
            hookedPid = 0;
        }

        private void OnWinEvent(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (disposed || mode == DockMode.Free) return;
            if (eventType == EVENT_OBJECT_LOCATIONCHANGE && (idObject != OBJID_WINDOW || hwnd != gameHwnd)) return;
            if (eventType == EVENT_SYSTEM_FOREGROUND && hwnd == gameHwnd && !isOverlayMode && !window.Topmost && myHwnd != IntPtr.Zero && window.IsVisible)
            {
                SetWindowPos(myHwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            if (eventType == EVENT_SYSTEM_MOVESIZEEND || eventType == EVENT_OBJECT_LOCATIONCHANGE ||
                eventType == EVENT_SYSTEM_MINIMIZESTART || eventType == EVENT_SYSTEM_MINIMIZEEND ||
                eventType == EVENT_SYSTEM_FOREGROUND)
            {
                ApplyDockGeometry(false);
            }
        }

        private void SyncWithGame(bool force)
        {
            if (disposed || myHwnd == IntPtr.Zero) return;

            uint pid;
            IntPtr found = FindBalatroWindow(out pid);
            if (found == IntPtr.Zero)
            {
                if (gameHwnd != IntPtr.Zero)
                {
                    gameHwnd = IntPtr.Zero;
                    windowedCollapsedByUser = false;
                    UnhookWinEvents();
                    ExitOverlayMode(true);
                    if (!window.IsVisible)
                    {
                        window.Opacity = getTargetOpacity();
                        window.ShowActivated = false;
                        window.Show();
                        window.ShowActivated = true;
                        window.InvalidateVisual();
                    }
                }
                return;
            }

            if (found != gameHwnd)
            {
                gameHwnd = found;
                lastAppliedVisibleRect = default(PixelRect);
            }
            UpdateWinEventHooks(pid);

            if (mode == DockMode.Free) return;
            ApplyDockGeometry(force);
        }

        private void ApplyDockGeometry(bool force)
        {
            if (disposed || myHwnd == IntPtr.Zero || gameHwnd == IntPtr.Zero || mode == DockMode.Free) return;
            if (!IsWindow(gameHwnd) || !IsWindowVisible(gameHwnd)) return;
            if (IsIconic(gameHwnd))
            {
                if (isOverlayMode && overlayVisible && !overlaySuppressedWhileMinimized)
                {
                    overlaySuppressedWhileMinimized = true;
                    HideOverlayNow(false);
                }
                return;
            }

            PixelRect gameVis, gameRaw;
            if (!GetVisibleAndRawRect(gameHwnd, out gameVis, out gameRaw)) return;
            if (gameVis.Width < 200 || gameVis.Height < 200) return;

            PixelRect monitor, workArea;
            GetMonitorRects(gameHwnd, out monitor, out workArea);
            PixelRect virtualScreen = GetVirtualScreenRect();

            bool maximized = IsZoomed(gameHwnd);
            int gameStyle = GetWindowLong(gameHwnd, GWL_STYLE);
            bool hasCaption = (gameStyle & WS_CAPTION) == WS_CAPTION;

            // NVIDIA's OpenGL driver promotes an exact monitor-sized WS_POPUP window into Hardware
            // Independent Flip, bypassing DWM and hiding all HWND_TOPMOST desktop overlays.
            // Extending height by +1 off-screen pixel forces DWM composition with zero visual change.
            if (WindowDockMath.NeedsDwmCompositionNudge(gameRaw, monitor, hasCaption))
            {
                SetWindowPos(gameHwnd, IntPtr.Zero, monitor.Left, monitor.Top, monitor.Width, monitor.Height + 1,
                    SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOSENDCHANGING);
            }

            double dpiScale = GetDpiScale();
            int minW = (int)Math.Round(window.MinWidth * dpiScale);
            int minH = (int)Math.Round(window.MinHeight * dpiScale);
            int prefW = (int)Math.Round(preferredWidthDip * dpiScale);

            var layout = WindowDockMath.ComputeLayout(
                mode, gameVis, monitor, workArea, virtualScreen, prefW, minW, minH, maximized, hasCaption);

            if (!layout.ShouldDock) return;

            bool enteringOverlay = layout.IsFullscreenOverlay && !isOverlayMode;
            bool leavingOverlay = !layout.IsFullscreenOverlay && isOverlayMode;

            if (enteringOverlay)
            {
                isOverlayMode = true;
                savedUserTopmost = window.Topmost;
                overlaySuppressedWhileMinimized = false;
                // Drain stale Q bit from before entering overlay mode.
                qWasDown = (GetAsyncKeyState(WindowDockMath.VkQ) & 0x8000) != 0;

                bool startOpen = !hasCompletedInitialSync || (hasActiveNotice != null && hasActiveNotice());
                overlayVisible = startOpen;
                NotifyOverlayModeChanged();
                if (startOpen)
                {
                    ShowOverlayNow(layout.TargetVisibleRect);
                }
                else
                {
                    HideOverlayNow(false);
                }
                return;
            }

            if (leavingOverlay)
            {
                windowedCollapsedByUser = false;
                ExitOverlayMode(true);
                ApplyVisibleBounds(layout.TargetVisibleRect, window.Topmost, true);
                return;
            }

            if (isOverlayMode)
            {
                if (overlaySuppressedWhileMinimized && overlayVisible)
                {
                    overlaySuppressedWhileMinimized = false;
                    ShowOverlayNow(layout.TargetVisibleRect);
                    return;
                }
                if (overlayVisible)
                {
                    if (!window.IsVisible) ShowOverlayNow(layout.TargetVisibleRect);
                    else ApplyVisibleBounds(layout.TargetVisibleRect, true, force);
                }
            }
            else
            {
                if (windowedCollapsedByUser) return;
                if (!window.IsVisible)
                {
                    window.Opacity = getTargetOpacity();
                    window.ShowActivated = false;
                    window.Show();
                    window.ShowActivated = true;
                    window.InvalidateVisual();
                }
                ApplyVisibleBounds(layout.TargetVisibleRect, false, force);
            }
        }

        private void ExitOverlayMode(bool restoreWindow)
        {
            if (!isOverlayMode) return;
            isOverlayMode = false;
            overlayVisible = true;
            overlaySuppressedWhileMinimized = false;
            NotifyOverlayModeChanged();
            if (restoreWindow && myHwnd != IntPtr.Zero)
            {
                window.Topmost = savedUserTopmost;
                window.Opacity = getTargetOpacity();
                if (!window.IsVisible)
                {
                    window.ShowActivated = false;
                    window.Show();
                    window.ShowActivated = true;
                }
                window.InvalidateVisual();
                if (!window.Topmost)
                    SetWindowPos(myHwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);
            }
        }

        private void SetOverlayVisible(bool visible, bool returnFocusToGame)
        {
            overlayVisible = visible;
            overlaySuppressedWhileMinimized = false;
            if (visible)
            {
                PixelRect target = ComputeCurrentOverlayTarget();
                ShowOverlayNow(target);
            }
            else
            {
                HideOverlayNow(returnFocusToGame);
            }
        }

        private PixelRect ComputeCurrentOverlayTarget()
        {
            if (gameHwnd != IntPtr.Zero && IsWindow(gameHwnd))
            {
                PixelRect gameVis, gameRaw;
                if (GetVisibleAndRawRect(gameHwnd, out gameVis, out gameRaw) && gameVis.Width >= 200 && gameVis.Height >= 200)
                {
                    PixelRect monitor, workArea;
                    GetMonitorRects(gameHwnd, out monitor, out workArea);
                    PixelRect virtualScreen = GetVirtualScreenRect();
                    bool maximized = IsZoomed(gameHwnd);
                    int gameStyle = GetWindowLong(gameHwnd, GWL_STYLE);
                    bool hasCaption = (gameStyle & WS_CAPTION) == WS_CAPTION;
                    double dpiScale = GetDpiScale();
                    int minW = (int)Math.Round(window.MinWidth * dpiScale);
                    int minH = (int)Math.Round(window.MinHeight * dpiScale);
                    int prefW = (int)Math.Round(preferredWidthDip * dpiScale);
                    var layout = WindowDockMath.ComputeLayout(
                        mode, gameVis, monitor, workArea, virtualScreen, prefW, minW, minH, maximized, hasCaption);
                    if (layout.ShouldDock) return layout.TargetVisibleRect;
                }
            }
            return lastAppliedVisibleRect;
        }

        private void EnsureGameDwmComposited()
        {
            if (gameHwnd == IntPtr.Zero || !IsWindow(gameHwnd) || IsIconic(gameHwnd)) return;
            RECT rRaw;
            if (!GetWindowRect(gameHwnd, out rRaw)) return;
            PixelRect monitor, workArea;
            GetMonitorRects(gameHwnd, out monitor, out workArea);
            int gameStyle = GetWindowLong(gameHwnd, GWL_STYLE);
            bool hasCaption = (gameStyle & WS_CAPTION) == WS_CAPTION;
            if (WindowDockMath.NeedsDwmCompositionNudge(rRaw.ToPixelRect(), monitor, hasCaption))
            {
                SetWindowPos(gameHwnd, IntPtr.Zero, monitor.Left, monitor.Top, monitor.Width, monitor.Height + 1,
                    SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOSENDCHANGING);
            }
        }

        private void ShowOverlayNow(PixelRect targetVis)
        {
            if (myHwnd == IntPtr.Zero) return;
            EnsureGameDwmComposited();
            window.Opacity = getTargetOpacity();
            window.Topmost = true;
            if (!window.IsVisible)
            {
                // Managed WPF non-activating Show: keeps MIL/D3D render pipeline active (no blank white window)
                // while never stealing keyboard focus or minimizing fullscreen Balatro.
                window.ShowActivated = false;
                window.Show();
                window.ShowActivated = true;
            }
            if (targetVis.Width > 0 && targetVis.Height > 0)
                ApplyVisibleBounds(targetVis, true, true);
            else
                SetWindowPos(myHwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            window.InvalidateVisual();
        }

        private void HideOverlayNow(bool returnFocusToGame)
        {
            if (myHwnd == IntPtr.Zero) return;
            bool wasActive = GetForegroundWindow() == myHwnd;
            if (window.IsVisible) window.Hide();
            if (returnFocusToGame && wasActive && gameHwnd != IntPtr.Zero && IsWindow(gameHwnd))
                SetForegroundWindow(gameHwnd);
        }

        private void ApplyVisibleBounds(PixelRect targetVis, bool forceTopmost, bool forceApply)
        {
            if (!forceApply && targetVis.EqualsRect(lastAppliedVisibleRect)) return;

            int padL = 0, padT = 0, padR = 0, padB = 0;
            PixelRect myVis, myRaw;
            if (GetVisibleAndRawRect(myHwnd, out myVis, out myRaw) && myVis.Width > 0 && myRaw.Width > 0)
            {
                padL = Math.Max(0, Math.Min(24, myVis.Left - myRaw.Left));
                padT = Math.Max(0, Math.Min(24, myVis.Top - myRaw.Top));
                padR = Math.Max(0, Math.Min(24, myRaw.Right - myVis.Right));
                padB = Math.Max(0, Math.Min(24, myRaw.Bottom - myVis.Bottom));
            }

            int rawX = targetVis.Left - padL;
            int rawY = targetVis.Top - padT;
            int rawW = targetVis.Width + padL + padR;
            int rawH = targetVis.Height + padT + padB;

            applyingBounds = true;
            try
            {
                if (window.WindowState == WindowState.Maximized)
                    window.WindowState = WindowState.Normal;
                uint flags = SWP_NOACTIVATE | (forceTopmost ? 0u : SWP_NOZORDER);
                IntPtr zOrder = forceTopmost ? HWND_TOPMOST : IntPtr.Zero;
                SetWindowPos(myHwnd, zOrder, rawX, rawY, rawW, rawH, flags);
                lastAppliedVisibleRect = targetVis;
            }
            finally
            {
                applyingBounds = false;
            }
        }

        private void NotifyOverlayModeChanged()
        {
            if (onOverlayModeChanged != null)
                window.Dispatcher.BeginInvoke(new Action(() => onOverlayModeChanged(isOverlayMode)));
        }

        private double GetDpiScale()
        {
            try
            {
                if (myHwnd != IntPtr.Zero)
                {
                    uint dpi = GetDpiForWindow(myHwnd);
                    if (dpi >= 96 && dpi <= 480) return dpi / 96.0;
                }
            }
            catch { }
            var src = PresentationSource.FromVisual(window);
            if (src != null && src.CompositionTarget != null)
                return src.CompositionTarget.TransformToDevice.M11;
            return 1.0;
        }

        private static bool GetVisibleAndRawRect(IntPtr hwnd, out PixelRect visible, out PixelRect raw)
        {
            RECT rRaw;
            if (!GetWindowRect(hwnd, out rRaw))
            {
                visible = default(PixelRect);
                raw = default(PixelRect);
                return false;
            }
            raw = rRaw.ToPixelRect();
            RECT rExt;
            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out rExt, Marshal.SizeOf(typeof(RECT))) == 0)
            {
                visible = WindowDockMath.SanitizeVisibleRect(raw, rExt.ToPixelRect());
            }
            else
            {
                visible = raw;
            }
            return true;
        }

        private static void GetMonitorRects(IntPtr hwnd, out PixelRect monitor, out PixelRect workArea)
        {
            IntPtr hMon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (hMon != IntPtr.Zero && GetMonitorInfo(hMon, ref mi))
            {
                monitor = mi.rcMonitor.ToPixelRect();
                workArea = mi.rcWork.ToPixelRect();
            }
            else
            {
                monitor = new PixelRect(0, 0, 1920, 1080);
                workArea = monitor;
            }
        }

        private static PixelRect GetVirtualScreenRect()
        {
            int x = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int y = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int w = GetSystemMetrics(SM_CXVIRTUALSCREEN);
            int h = GetSystemMetrics(SM_CYVIRTUALSCREEN);
            return new PixelRect(x, y, x + w, y + h);
        }

        private static IntPtr FindBalatroWindow(out uint foundPid)
        {
            foundPid = 0;
            var pids = new HashSet<uint>();
            try
            {
                var procs = Process.GetProcessesByName("Balatro");
                foreach (var p in procs)
                {
                    try { pids.Add((uint)p.Id); }
                    finally { p.Dispose(); }
                }
            }
            catch { return IntPtr.Zero; }
            if (pids.Count == 0) return IntPtr.Zero;

            IntPtr bestHwnd = IntPtr.Zero;
            uint bestPid = 0;
            long bestScore = -1;

            EnumWindows((h, l) =>
            {
                if (!IsWindowVisible(h)) return true;
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (!pids.Contains(pid)) return true;

                RECT r;
                if (!GetWindowRect(h, out r)) return true;
                long w = r.Right - r.Left;
                long ht = r.Bottom - r.Top;
                if (w < 200 || ht < 200) return true;

                var sb = new StringBuilder(128);
                GetWindowText(h, sb, sb.Capacity);
                string title = sb.ToString();
                long score = w * ht + (title.IndexOf("Balatro", StringComparison.OrdinalIgnoreCase) >= 0 ? 10000000000L : 0L);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestHwnd = h;
                    bestPid = pid;
                }
                return true;
            }, IntPtr.Zero);

            foundPid = bestPid;
            return bestHwnd;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            discoveryTimer.Stop();
            hotkeyTimer.Stop();
            UnhookWinEvents();
        }
    }
}
