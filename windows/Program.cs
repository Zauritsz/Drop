using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Drop.Shared;
using Microsoft.Win32;

namespace Drop;

/// <summary>What the rest needs from the window. Named without the window itself, so that it stays unloaded.</summary>
interface IScreen { bool Seen { get; } void Reopen(); void Leave(); Task<bool> AskUser(Offer o, CancellationToken ct); }

/// <summary>
/// Drop waits next to the clock and receives files there, without its window. The window, with everything it needs, is
/// loaded when it is opened. When it closes, Drop starts itself again without it: that gives all the memory back.
/// </summary>
static class Program
{
    const string Small = "--tray";
    static Engine engine = null!; static Tray tray = null!;
    static IScreen? window; static readonly TaskCompletionSource<IScreen> opened = new(TaskCreationOptions.RunContinuationsAsynchronously);
    static bool quit, asked; static int count;

    [STAThread]
    static void Main(string[] args)
    {
        bool small = args.Contains(Small); if (Tray.Running(!small)) return;
        tray = new Tray { Switch = Autostart }; engine = new Engine { Ask = Question };
        tray.Open += Open; tray.Folder += () => Show(engine.Inbox.Folder, false); tray.Quit += Quit; tray.Tick += Rest;
        engine.Received += Arrived; engine.Failed += why => tray.Do(() => { if (Hidden) tray.Say("The transfer stopped", why); });
        engine.Start();
        if (small) { tray.Every(4000); tray.Pump(); }
        tray.Every(0); if (!quit) Window();
        tray.Dispose(); engine.Dispose();
        if (!quit) Process.Start(new ProcessStartInfo(Environment.ProcessPath!, Small) { UseShellExecute = false })?.Dispose();
    }

    // Kept apart, so that nothing of the window is loaded before it is needed.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Window()
    {
        var app = new App(); app.InitializeComponent(); var w = new MainWindow(engine, asked); window = w; opened.TrySetResult(w); app.Run(w); window = null;
    }

    static bool Hidden => window is not { Seen: true };
    static void Open() { if (window == null) tray.Stop(); else window.Reopen(); }
    static void Quit() { quit = true; if (window == null) tray.Stop(); else window.Leave(); }

    static async Task<bool> Question(Offer o, CancellationToken ct)
    {
        tray.Do(() => { if (window == null) { asked = true; tray.Stop(); } });
        return await (await opened.Task.WaitAsync(ct)).AskUser(o, ct);
    }

    // Files arrive on another thread. Only the window's own thread may ask it anything.
    static void Arrived(IReadOnlyList<string> files, string from, bool last)
    {
        int n = count += files.Count; if (!last) return; count = 0;
        tray.Do(() => { if (!Hidden) return; tray.Say(n == 1 ? Path.GetFileName(files[0]) : $"{n} files", $"Received from {from}", () => Show(files[0], true)); if (window == null) tray.Every(4000); });
    }

    // Only points at the file. Opening it stays the user's own choice.
    static void Show(string path, bool file)
    {
        try
        {
            if (file && File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = false, Arguments = $"/select,\"{path}\"" })?.Dispose();
            else { Directory.CreateDirectory(engine.Inbox.Folder); Process.Start(new ProcessStartInfo(engine.Inbox.Folder) { UseShellExecute = true })?.Dispose(); }
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { tray.Say("Can't open the folder", x.Message); }
    }

    // Nothing to do for a moment: hand back the memory that starting up or a transfer has used.
    static void Rest()
    {
        if (engine.Busy) return;
        if (engine.KeepLink()) tray.Every(0); else tray.Every(15_000);   // no network yet: try the phone's link again later
        GC.Collect(2, GCCollectionMode.Aggressive, true, true); SetProcessWorkingSetSize(-1, -1, -1);
    }
    [DllImport("kernel32")] static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static (string, bool, Action)? Autostart()
    {
        string mine = $"\"{Environment.ProcessPath}\" {Small}"; using var k = Registry.CurrentUser.OpenSubKey(RunKey); bool on = k?.GetValue("Drop") as string == mine;
        return ("Start with Windows", on, () => { using var w = Registry.CurrentUser.CreateSubKey(RunKey); if (on) w.DeleteValue("Drop", false); else w.SetValue("Drop", mine); });
    }
}
