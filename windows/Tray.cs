using System.Runtime.InteropServices;

namespace Drop;

/// <summary>The icon next to the clock. Straight Windows calls, so that nothing big has to be loaded while Drop only waits.</summary>
sealed class Tray : IDisposable
{
    const int Icon = 0x8001, Wake = 0x8002, Call = 0x8003, TaskbarBack = 0, Selected = 0x400, KeySelected = 0x401, BalloonClicked = 0x405, ContextMenu = 0x7B, Timer = 0x113, EndSession = 0x16;
    // A second Drop finds the first one by this name. Test copies use their own.
    static readonly string Name = "Drop.Tray" + (Environment.GetEnvironmentVariable("DROP_LOCAL") == "1" ? ".local." + Engine.Me : "");

    public event Action? Open, Folder, Quit, Tick;
    public Func<(string Text, bool On, Action Do)?>? Switch;   // the one setting in the menu
    readonly Proc proc; readonly IntPtr window, icon; readonly uint taskbar; readonly Queue<Action> calls = new(); Action? clicked; string tip = "Drop";

    /// <summary>Asks a Drop that is already running to open its window.</summary>
    public static bool Running(bool open)
    {
        var w = FindWindowW(Name, null); if (w == 0) return false;
        if (open) { GetWindowThreadProcessId(w, out var p); AllowSetForegroundWindow(p); PostMessageW(w, Wake, 0, 0); }
        return true;
    }

    public Tray()
    {
        SetProcessDpiAwarenessContext(-2); proc = Handle; var self = GetModuleHandleW(null);
        RegisterClassW(new() { Proc = Marshal.GetFunctionPointerForDelegate(proc), Instance = self, Name = Name });
        window = CreateWindowExW(0, Name, "Drop", 0, 0, 0, 0, 0, 0, 0, self, 0); taskbar = RegisterWindowMessageW("TaskbarCreated");
        icon = LoadImageW(self, 32512, 1, GetSystemMetrics(49), GetSystemMetrics(50), 0); Add();
    }

    void Add() { var d = Data(7); d.Message = Icon; d.Icon = icon; d.Tip = tip; Shell_NotifyIconW(0, ref d); d.Version = 3; Shell_NotifyIconW(4, ref d); }
    NotifyIcon Data(int flags) => new() { Size = Marshal.SizeOf<NotifyIcon>(), Window = window, Id = 1, Flags = flags, Tip = "", Info = "", Title = "" };

    public void Say(string title, string text, Action? click = null)
    {
        clicked = click; var d = Data(0x10); d.Title = title.Length > 60 ? title[..60] : title; d.Info = text.Length > 250 ? text[..250] : text; d.Look = 4 | 0x20; d.Balloon = icon; Shell_NotifyIconW(1, ref d);
    }

    /// <summary>Runs something on the thread of the icon, which is also the thread of the window.</summary>
    public void Do(Action a) { lock (calls) calls.Enqueue(a); PostMessageW(window, Call, 0, 0); }
    public void Every(int milliseconds) { if (milliseconds > 0) SetTimer(window, 1, milliseconds, 0); else KillTimer(window, 1); }

    bool leave;
    /// <summary>Waits without using the processor until <see cref="Stop"/>.</summary>
    public void Pump() { leave = false; while (!leave && GetMessageW(out var m, 0, 0, 0) > 0) { TranslateMessage(m); DispatchMessageW(m); } }
    public void Stop() => leave = true;

    IntPtr Handle(IntPtr w, uint message, IntPtr a, IntPtr b)
    {
        if (message == taskbar && taskbar != TaskbarBack) Add();   // Explorer restarted
        else switch (message)
        {
            case Wake: Open?.Invoke(); return 0;
            case Call: Action? c; lock (calls) calls.TryDequeue(out c); c?.Invoke(); return 0;
            case Timer: Tick?.Invoke(); return 0;
            case EndSession when a != 0: Quit?.Invoke(); return 0;
            case Icon: switch ((int)b & 0xFFFF) { case Selected or KeySelected: Open?.Invoke(); break; case BalloonClicked: (clicked ?? Open)?.Invoke(); break; case ContextMenu: Menu(); break; } return 0;
        }
        return DefWindowProcW(w, message, a, b);
    }

    void Menu()
    {
        var m = CreatePopupMenu(); var s = Switch?.Invoke();
        AppendMenuW(m, 0, 1, "Open Drop"); AppendMenuW(m, 0, 2, "Received files"); AppendMenuW(m, 0x800, 0, null);
        if (s is { } x) AppendMenuW(m, x.On ? 8u : 0u, 3, x.Text);
        AppendMenuW(m, 0, 4, "Quit Drop"); SetMenuDefaultItem(m, 1, 0);
        GetCursorPos(out var p); SetForegroundWindow(window); int pick = TrackPopupMenu(m, 0x100 | 0x20, p.X, p.Y, 0, window, 0); PostMessageW(window, 0, 0, 0); DestroyMenu(m);
        (pick switch { 1 => Open, 2 => Folder, 3 => s?.Do, 4 => Quit, _ => null })?.Invoke();
    }

    public void Dispose() { var d = Data(0); Shell_NotifyIconW(2, ref d); DestroyWindow(window); DestroyIcon(icon); }

    delegate IntPtr Proc(IntPtr w, uint message, IntPtr a, IntPtr b);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] class WindowClass { public uint Style; public IntPtr Proc; public int A, B; public IntPtr Instance, Icon, Cursor, Brush; public string? Menu; public string Name = ""; }
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct Msg { public IntPtr Window; public uint Message; public IntPtr A, B; public uint Time; public Point At; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct NotifyIcon
    {
        public int Size; public IntPtr Window; public int Id, Flags, Message; public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip; public int State, Mask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info; public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title; public int Look; public Guid Guid; public IntPtr Balloon;
    }
    [DllImport("shell32", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIconW(int what, ref NotifyIcon d);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandleW(string? n);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern ushort RegisterClassW(WindowClass c);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr CreateWindowExW(int ex, string cls, string title, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr p);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string cls, string? title);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessageW(string s);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool AppendMenuW(IntPtr m, uint flags, IntPtr id, string? text);
    [DllImport("user32")] static extern IntPtr LoadImageW(IntPtr instance, IntPtr id, uint type, int w, int h, uint flags);
    [DllImport("user32")] static extern IntPtr DefWindowProcW(IntPtr w, uint m, IntPtr a, IntPtr b);
    [DllImport("user32")] static extern bool PostMessageW(IntPtr w, uint m, IntPtr a, IntPtr b);
    [DllImport("user32")] static extern int GetMessageW(out Msg m, IntPtr w, uint a, uint b);
    [DllImport("user32")] static extern bool TranslateMessage(in Msg m);
    [DllImport("user32")] static extern IntPtr DispatchMessageW(in Msg m);
    [DllImport("user32")] static extern IntPtr SetTimer(IntPtr w, IntPtr id, int ms, IntPtr p);
    [DllImport("user32")] static extern bool KillTimer(IntPtr w, IntPtr id);
    [DllImport("user32")] static extern int GetSystemMetrics(int i);
    [DllImport("user32")] static extern bool SetProcessDpiAwarenessContext(IntPtr c);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr w, out int process);
    [DllImport("user32")] static extern bool AllowSetForegroundWindow(int process);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32")] static extern IntPtr CreatePopupMenu();
    [DllImport("user32")] static extern bool SetMenuDefaultItem(IntPtr m, uint id, uint byPosition);
    [DllImport("user32")] static extern int TrackPopupMenu(IntPtr m, uint flags, int x, int y, int r, IntPtr w, IntPtr rect);
    [DllImport("user32")] static extern bool DestroyMenu(IntPtr m);
    [DllImport("user32")] static extern bool GetCursorPos(out Point p);
    [DllImport("user32")] static extern bool DestroyWindow(IntPtr w);
    [DllImport("user32")] static extern bool DestroyIcon(IntPtr i);
}
