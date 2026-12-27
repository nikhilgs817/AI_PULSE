using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace AiPulse;

/// <summary>
/// Compact turns AI Pulse's own window small, keeps it on top, and gives it its old place back.
/// A page can't do that to its window, so it puts a one-time name in its title and asks here.
/// Only a window with exactly that title is touched. A browser tab never has it alone, because the browser adds its own name.
/// </summary>
internal static partial class SmallWindow
{
    internal enum Change { Compact, Size, Full }
    sealed class Known(IntPtr window) { internal readonly IntPtr Window = window; internal Placement? Before; }
    static readonly ConcurrentDictionary<string, Known> known = new();
    static Rect? last;

    internal static bool Allowed(string id) => Id().IsMatch(id);
    [GeneratedRegex("^[0-9a-f]{32}$")] private static partial Regex Id();

    static readonly ConcurrentDictionary<string, IntPtr> pages = new();
    /// <summary>Remembers which window shows this page. False when the page has no window of its own.</summary>
    internal static bool Meet(string id)
    {
        if (!Allowed(id)) throw new InvalidDataException("This window is not known.");
        if (!OperatingSystem.IsWindows()) return false;
        if (pages.TryGetValue(id, out var known) && IsWindow(known)) return true;
        var found = Find("AI Pulse " + id, 10);
        if (found == IntPtr.Zero) return false;
        pages[id] = found; return true;
    }
    /// <summary>Where the page's window is on the screen, without the invisible edge Windows adds.
    /// Null when it has none or when another window is in front, because then its picture would show that one.</summary>
    internal static Rect? Place(string id)
    {
        if (!Allowed(id)) throw new InvalidDataException("This window is not known.");
        if (!OperatingSystem.IsWindows() || !pages.TryGetValue(id, out var window) || !IsWindow(window) || GetForegroundWindow() != window) return null;
        var before = SetThreadDpiAwarenessContext(-4);
        try { return DwmGetWindowAttribute(window, 9, out var place, Marshal.SizeOf<Rect>()) == 0 && place.Width > 200 && place.Height > 200 ? place : null; }
        finally { if (before != 0) SetThreadDpiAwarenessContext(before); }
    }

    /// <summary>Puts the page's window away while the glass window stands in for it. False when it has no window of its own.</summary>
    internal static bool Hide(string id)
    {
        if (!Allowed(id)) throw new InvalidDataException("This window is not known.");
        if (!OperatingSystem.IsWindows() || !pages.TryGetValue(id, out var found) || !IsWindow(found)) return false;
        // AI Pulse shows its own movement, so the one of Windows stays out of it.
        hidden = found; Still(found, true); ShowWindow(found, 6); return true;
    }

    /// <summary>Brings back the window that was put away. False when there is none, or when it was closed meanwhile.</summary>
    internal static bool Return()
    {
        var window = hidden; hidden = IntPtr.Zero;
        if (window == IntPtr.Zero || !IsWindow(window)) return false;
        ShowWindow(window, 9); SetForegroundWindow(window); Still(window, false); return true;
    }
    static void Still(IntPtr window, bool on) { int value = on ? 1 : 0; _ = DwmSetWindowAttribute(window, 3, ref value, 4); }
    /// <summary>Whether Windows is set to show animations.</summary>
    internal static bool Animations => !OperatingSystem.IsWindows() || !SystemParametersInfo(0x1042, 0, out int on, 0) || on != 0;
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int what, out Rect value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")] static extern bool SystemParametersInfo(uint what, uint a, out int value, uint how);
    static IntPtr hidden;

    /// <summary>False when this page has no window of its own that can be changed, such as a tab in a browser.</summary>
    internal static bool Apply(string id, Change change, int dx, int dy)
    {
        if (!Allowed(id)) throw new InvalidDataException("This window is not known.");
        if (!OperatingSystem.IsWindows()) return false;
        // Real pixels, whatever the scale of the screen is.
        var before = SetThreadDpiAwarenessContext(-4);
        try
        {
            if (!known.TryGetValue(id, out var own) || !IsWindow(own.Window))
            {
                var found = Find("AI Pulse " + id);
                if (found == IntPtr.Zero) return false;
                known[id] = own = new(found);
            }
            switch (change)
            {
                case Change.Compact: Shrink(own); break;
                case Change.Size: Resize(own.Window, dx, dy); break;
                default: Grow(own); known.TryRemove(id, out _); break;
            }
            return true;
        }
        finally { if (before != 0) SetThreadDpiAwarenessContext(before); }
    }

    static IntPtr Find(string title, int most = 40)
    {
        IntPtr found = IntPtr.Zero;
        // The browser shows a new title a moment after the page sets it.
        for (int tries = 0; tries < most && found == IntPtr.Zero; tries++)
        {
            if (tries > 0) Thread.Sleep(50);
            EnumWindows((window, _) =>
            {
                if (!IsWindowVisible(window)) return true;
                var text = new StringBuilder(128);
                if (GetWindowText(window, text, text.Capacity) == 0 || text.ToString() != title) return true;
                found = window; return false;
            }, IntPtr.Zero);
        }
        return found;
    }

    static void Shrink(Known own)
    {
        var place = new Placement { Length = Marshal.SizeOf<Placement>() };
        if (own.Before == null && GetWindowPlacement(own.Window, ref place)) own.Before = place;
        ShowWindow(own.Window, 9); // out of full size or minimized
        GetWindowRect(own.Window, out var now);
        var area = Area(own.Window);
        var to = last is { } l ? l : now with { Left = area.Right - now.Width - 12, Right = area.Right - 12, Top = area.Top + 12, Bottom = area.Top + 12 + now.Height };
        Put(own.Window, Fit(to, area));
        SetWindowPos(own.Window, -1, 0, 0, 0, 0, NoSize | NoMove | NoActivate);
    }

    static void Resize(IntPtr window, int dx, int dy)
    {
        GetWindowRect(window, out var now);
        var area = Area(window);
        Put(window, Fit(Stretch(now, area, dx, dy), area));
        GetWindowRect(window, out var after); last = after;
    }

    static void Grow(Known own)
    {
        if (GetWindowRect(own.Window, out var small)) last = small;
        SetWindowPos(own.Window, -2, 0, 0, 0, 0, NoSize | NoMove | NoActivate);
        if (own.Before is { } place) SetWindowPlacement(own.Window, ref place); else ShowWindow(own.Window, 3);
    }

    /// <summary>A window in the right half of the screen keeps its right edge, so it doesn't drift away from its corner.</summary>
    internal static Rect Stretch(Rect now, Rect area, int dx, int dy)
    {
        int width = Math.Max(120, now.Width + dx), height = Math.Max(80, now.Height + dy);
        bool right = now.Left + now.Right > area.Left + area.Right;
        int left = right ? now.Right - width : now.Left;
        return new() { Left = left, Top = now.Top, Right = left + width, Bottom = now.Top + height };
    }

    internal static Rect Fit(Rect r, Rect area)
    {
        int width = Math.Min(r.Width, area.Width), height = Math.Min(r.Height, area.Height);
        int left = Math.Clamp(r.Left, area.Left, area.Right - width), top = Math.Clamp(r.Top, area.Top, area.Bottom - height);
        return new() { Left = left, Top = top, Right = left + width, Bottom = top + height };
    }

    static void Put(IntPtr window, Rect r) => SetWindowPos(window, 0, r.Left, r.Top, r.Width, r.Height, NoOrder | NoActivate);
    static Rect Area(IntPtr window)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(MonitorFromWindow(window, 2), ref info) ? info.Work : new() { Right = 1920, Bottom = 1040 };
    }

    const uint NoSize = 1, NoMove = 2, NoOrder = 4, NoActivate = 16;
    [StructLayout(LayoutKind.Sequential)] internal record struct Rect { internal int Left, Top, Right, Bottom; internal readonly int Width => Right - Left; internal readonly int Height => Bottom - Top; }
    [StructLayout(LayoutKind.Sequential)] struct Point { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Placement { internal int Length, Flags, Show; internal Point Min, Max; internal Rect Normal; }
    [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { internal int Size; internal Rect Monitor, Work; internal uint Flags; }
    delegate bool Each(IntPtr window, IntPtr value);
    [DllImport("user32.dll")] static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32.dll")] static extern bool EnumWindows(Each each, IntPtr value);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetWindowTextW")] static extern int GetWindowText(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int show);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr window, ref Placement place);
    [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr window, ref Placement place);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
