using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Drop.Shared;
using Path = System.IO.Path;

namespace Drop;

public partial class MainWindow : Window, IScreen
{
    readonly Engine engine;
    Inbox inbox => engine.Inbox;
    Discovery? discovery => engine.Discovery;
    PhoneLink? phone => engine.Phone;
    List<string> chosen = [];
    Folders? zips;
    CancellationTokenSource? sending;
    TaskCompletionSource<bool>? answer;
    static string Me => Engine.Me;
    long lastTick;
    Action? action;
    // The water always moves here, also with Windows' animations off, since many people switch those off for speed. DROP_STILL=1 stops all movement.
    static bool Still => Environment.GetEnvironmentVariable("DROP_STILL") == "1";

    /// <param name="forQuestion">Drop was waiting next to the clock and someone wants to send files.</param>
    internal MainWindow(Engine e, bool forQuestion)
    {
        engine = e; popped = forQuestion; InitializeComponent(); ShowBall(); ShowActivated = !forQuestion;
        Action<Shared.Progress, bool> moving = (p, isPhone) => Show(p, isPhone ? "Coming from your phone" : "Receiving", false);
        Action<IReadOnlyList<string>, string, bool> got = (files, from, last) => Dispatcher.InvokeAsync(() => Got(files, from, last));
        Action<string> failed = why => Dispatcher.InvokeAsync(() => Done("The transfer stopped", why)); Action peers = () => Dispatcher.InvokeAsync(ShowPeers);
        engine.Receiving += moving; engine.Received += got; engine.Failed += failed; if (discovery != null) discovery.Changed += peers;
        SourceInitialized += (_, _) => DarkFrame(); Loaded += (_, _) => { if (engine.Trouble is { } t) Say("Drop can't use the network", t); else ShowPeers(); if (phone != null) Watch(phone); };
        Pond.Still = Still; Pond.Drawn += Place; Scene.SizeChanged += (_, e) => { Pond.Size(e.NewSize.Width, e.NewSize.Height); Arrange(); };
        void Pace() => Pond.Pace(Seen, IsActive); StateChanged += (_, _) => { Pace(); if (WindowState == WindowState.Minimized && !Needed) Leave(); }; Activated += (_, _) => Pace(); Deactivated += (_, _) => Pace(); Loaded += (_, _) => Pace(); IsVisibleChanged += (_, _) => Pace();
        Closing += (_, e) => { answer?.TrySetResult(false); if (Working) { e.Cancel = true; Leave(); } };
        Closed += (_, _) => { away.Stop(); engine.Receiving -= moving; engine.Received -= got; engine.Failed -= failed; if (discovery != null) discovery.Changed -= peers; if (Engine.KeptKey() == null) engine.CloseLink(); else phone?.Share([]); zips?.Dispose(); };
        away.Tick += (_, _) => { if (!Working) Close(); };
        PreviewKeyDown += (_, e) => { if (answer == null) popped = false; if (e.Key != Key.Escape || answer != null) return; if (PhoneOpen) ClosePhone(); };
        PreviewMouseDown += (_, _) => { if (answer == null) popped = false; };
    }

    // ---- going back to the clock

    readonly System.Windows.Threading.DispatcherTimer away = new() { Interval = TimeSpan.FromMilliseconds(300) };
    bool popped;   // it opened by itself for a question and nobody has used it for anything else
    bool Working => sending != null || engine.Busy;
    // Minimised with files chosen, or with a link that only works while the window is there: then it is an ordinary minimised window.
    bool Needed => chosen.Count > 0 || answer != null || phone != null && Engine.KeptKey() == null;
    public bool Seen => IsVisible && WindowState != WindowState.Minimized && !away.IsEnabled;

    /// <summary>Out of sight now. The window really closes when a running transfer is done.</summary>
    public void Leave() { away.Start(); Hide(); }
    public void Reopen() { away.Stop(); popped = false; Show(); WindowState = WindowState.Normal; Activate(); }

    // Stays while the mouse is really moving here. One that only lies there doesn't count.
    async void LeaveAfter(int milliseconds)
    {
        do await Task.Delay(milliseconds); while (popped && IsMouseOver && Environment.TickCount64 - moved < (milliseconds = 3000));
        if (popped && !Working && answer == null) Leave();
    }
    long moved; Point at;

    // ---- choosing and sending

    void Choose_Click(object s, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Choose files to send" };
        if (d.ShowDialog(this) == true) _ = Choose(d.FileNames);
    }

    // Windows' window for files can't choose a folder, so folders have their own.
    void ChooseFolder()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Multiselect = true, Title = "Choose a folder to send" };
        if (d.ShowDialog(this) == true) _ = Choose(d.FolderNames);
    }

    static bool HasFiles(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop);

    void Window_DragOver(object s, DragEventArgs e)
    {
        e.Handled = true; e.Effects = HasFiles(e) && sending == null && answer == null ? DragDropEffects.Copy : DragDropEffects.None;
        if (e.Effects != DragDropEffects.None) { Pond.Swell = 1.08; BallText("Let go", "to choose"); }
    }

    void Window_DragLeave(object s, DragEventArgs e) { Pond.Swell = 1; ShowBall(); }

    void Window_Drop(object s, DragEventArgs e) { Pond.Swell = 1; ShowBall(); if (sending == null && answer == null && e.Data.GetData(DataFormats.FileDrop) is string[] p) _ = Choose(p); }

    async Task<bool> Choose(string[] paths)
    {
        if (sending != null) return false;
        List<string> files; var packed = new Folders();
        if (!paths.Any(Directory.Exists)) files = paths.Where(File.Exists).ToList();
        else
        {
            // Zipping counts as sending: it can be cancelled, and nothing else can start meanwhile.
            sending = new(); ShowPeers(); Waiting(true); Say("Zipping the folder", "It is sent as one zip file.", "Cancel", () => sending?.Cancel());
            long shown = 0; string? why = null; files = [];
            void Tell(long done) { if (done - shown < 5_000_000) return; shown = done; Dispatcher.InvokeAsync(() => { if (sending != null) Hint.Text = $"{Net.Size(done)} so far. It is sent as one zip file."; }); }
            try { files = await packed.Pack(paths, Tell, sending.Token); }
            catch (OperationCanceledException) { why = "Cancelled."; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { why = e.Message; }
            sending.Dispose(); sending = null; Waiting(false); ShowPeers();
            if (why != null) { packed.Dispose(); ShowBall(); Say("The folder wasn't chosen", why); return false; }
        }
        if (files.Count == 0) { packed.Dispose(); ShowBall(); Say("Nothing to send", "That file or folder is no longer there."); return false; }
        var old = zips; zips = packed; chosen = files; phone?.Share(chosen); old?.Dispose(); ShowBall(); ShowPeers();
        Say(files.Count == 1 ? Path.GetFileName(files[0]) : $"{Count(files.Count)} ready", (discovery?.Peers.Count > 0 ? "Now tap where it should go." : "Tap your phone to send it there."), "Clear", Clear);
        return true;
    }

    void Clear() { chosen = []; phone?.Share(chosen); zips?.Dispose(); ShowBall(); ShowPeers(); Idle(); }

    void Idle()
    {
        if (discovery?.Peers.Count > 0) Say("What would you like to send?", $"Tap the drop or drag files in. Others see you as {Me}.", "Choose a folder", ChooseFolder);
        else Say("What would you like to send?", "Tap the drop, or drag files in.", "Choose a folder", ChooseFolder);
        idle = true;
    }
    bool idle;

    // Your phone and every computer that has Drop open float on the water. They light up when there is something to send.
    readonly List<(Button Face, Lantern Light)> floats = [];
    void ShowPeers()
    {
        var peers = discovery?.Peers ?? []; bool busy = sending != null || receiving, ready = chosen.Count > 0;
        PeerList.Children.Clear(); floats.Clear(); PeerList.Visibility = busy ? Visibility.Collapsed : Visibility.Visible; Pond.Lanterns = [];
        if (!busy)
        {
            Float("Your phone", true, ready, ready ? "Send to your phone" : "Connect your phone", () => Phone_Click(this, new()), p => _ = ChooseThen(p, () => Phone_Click(this, new())));
            foreach (var p in peers.Take(Most - 1)) Float(p.Name, false, ready, ready ? "Send to " + p.Name : p.Name + ", choose files first", () => { if (chosen.Count == 0) Choose_Click(this, new()); else _ = Send(p); }, f => _ = ChooseAndSend(f, p));
        }
        Arrange(); Pond.Refresh(); if (idle || Status.Text == "") Idle();
    }
    const int Most = 8;

    void Float(string name, bool isPhone, bool lit, string says, Action press, Action<string[]> dropped)
    {
        var label = new TextBlock { Text = name, FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Bottom, Effect = (System.Windows.Media.Effects.Effect)FindResource("Legible") };
        var b = new Button { Style = (Style)FindResource("Float"), Content = label, Width = 116, Height = 126, ToolTip = name, AllowDrop = true }; AutomationProperties.SetName(b, says);
        b.Click += (_, _) => press();
        b.DragOver += (_, e) => { e.Handled = true; e.Effects = HasFiles(e) && sending == null ? DragDropEffects.Copy : DragDropEffects.None; if (e.Effects != DragDropEffects.None) Say(isPhone ? "Send to your phone" : "Send to " + name, "Let go to send."); };
        b.Drop += (_, e) => { e.Handled = true; Pond.Swell = 1; if (sending == null && e.Data.GetData(DataFormats.FileDrop) is string[] f) dropped(f); };
        var l = new Lantern { Phone = isPhone, Lit = lit, Glow = floats.Count < lights.Count ? lights[floats.Count] : 0 }; floats.Add((b, l)); PeerList.Children.Add(b); Pond.Lanterns.Add(l);
    }
    List<double> lights = [];

    // Up to four next to each other, then a second row.
    void Arrange()
    {
        double wide = Scene.ActualWidth, high = Scene.ActualHeight; int n = floats.Count; if (n == 0 || wide == 0) return; int across = Math.Min(n, Math.Max(3, Math.Min(4, (int)(wide / 116))));
        int rows = (n + across - 1) / across; double step = Math.Min(170, (wide - 24) / across), first = Pond.SeaTop + (rows > 1 ? 92 : Math.Min(190, (high - Pond.SeaTop) * .52));
        for (int i = 0; i < n; i++)
        {
            int row = i / across, inRow = Math.Min(across, n - row * across); var (b, l) = floats[i];
            l.X = wide / 2 + (i % across - (inRow - 1) / 2.0) * step; l.Y = first + row * 112; b.Width = Math.Min(130, step - 4); Canvas.SetLeft(b, l.X - b.Width / 2);
        }
        Place();
    }

    // Keeps the words and buttons on what the pond has just drawn.
    void Place()
    {
        var w = Pond.Words; Canvas.SetLeft(DropButton, w.X - DropButton.Width / 2); Canvas.SetTop(DropButton, w.Y - 128);
        BallWords.RenderTransform = new ScaleTransform(w.Sx, w.Sy); BallWords.Opacity = w.Opacity; lights = floats.Select(f => f.Light.Glow).ToList();
        foreach (var (b, l) in floats) Canvas.SetTop(b, l.Y + l.Bob - 84);
    }

    void Scene_Move(object s, MouseEventArgs e) { var p = e.GetPosition(Scene); if (p != at) { at = p; moved = Environment.TickCount64; } Pond.Touch(p, false); }
    void Scene_Down(object s, MouseButtonEventArgs e) => Pond.Touch(e.GetPosition(Scene), true);

    async Task ChooseThen(string[] paths, Action then) { if (await Choose(paths)) then(); }
    async Task ChooseAndSend(string[] paths, Peer p) { if (await Choose(paths)) await Send(p); }

    async Task Send(Peer p)
    {
        if (sending != null) return;
        sending = new(); ShowPeers(); Waiting(true); Say($"Waiting for {p.Name}", "They have to accept first.", "Cancel", () => sending?.Cancel());
        (string, string) end; int count = chosen.Count; bool sent = false;
        try { await Transfer.Send(p, Me, engine.Identity.Value, chosen, Compare, x => Show(x, "Sending to " + p.Name, true), sending.Token); end = ($"Sent {Count(count)} to {p.Name}", "The copy was checked and is complete."); sent = true; }
        catch (OperationCanceledException) { end = ("Cancelled", "Nothing was sent."); }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { end = ("Not sent", e.Message); }
        sending.Dispose(); sending = null; ShowPeers(); Done(end.Item1, end.Item2);
        if (chosen.Count > 0) Action("Clear", Clear);
        if (sent) FallOut();
    }

    void Show(Progress p, string what, bool canCancel)
    {
        if (p.Done < p.Total && Environment.TickCount64 - Interlocked.Read(ref lastTick) < 60) return;
        Interlocked.Exchange(ref lastTick, Environment.TickCount64);
        Dispatcher.InvokeAsync(() =>
        {
            if (canCancel && sending == null) return;
            double part = p.Total == 0 ? 1 : (double)p.Done / p.Total; if (!canCancel && !receiving) { receiving = true; ShowPeers(); Pond.Out(); }
            Pond.Sloshing = false; if (canCancel) { BallText($"{Math.Floor(part * 100)}%", ""); Fill(part); }
            Say(what, (canCancel ? "" : $"{Math.Floor(part * 100)}%, ") + $"{Net.Size(p.Done)} of {Net.Size(p.Total)}", canCancel ? "Cancel" : null, canCancel ? () => sending?.Cancel() : null);
        });
    }

    bool receiving;
    void Done(string text, string hint = "", string? button = null, Action? run = null)
    {
        receiving = false; Waiting(false); if (sending == null) { if (Pond.Resting) ShowBall(); else Pond.Next(false, .3, ShowBall); ShowPeers(); }
        Say(text, hint, button, run);
    }

    void Got(IReadOnlyList<string> files, string from, bool land = true)
    {
        Done($"Received {Count(files.Count)} from {from}", files.Count == 1 ? Path.GetFileName(files[0]) : "Saved in Downloads\\Drop.", "Show in folder", () => Reveal(files[0])); if (sending == null && land) FallIn(); LeaveAfter(7000);
    }

    void Say(string text, string hint = "", string? button = null, Action? run = null) { idle = false; Status.Text = text; Hint.Text = hint; Action(button, run); }
    void Action(string? button, Action? run) { action = run; ActionButton.Content = button; ActionButton.Visibility = button == null ? Visibility.Collapsed : Visibility.Visible; }
    void Action_Click(object s, RoutedEventArgs e) => action?.Invoke();

    // ---- receiving

    Task<bool> IScreen.AskUser(Offer o, CancellationToken ct) => Question(() =>
    {
        AskTitle.Text = $"{o.From} wants to send you {Count(o.Files.Count)}"; NoButton.Content = "Decline"; YesButton.Content = "Accept";
        foreach (var f in o.Files.Take(5)) AskFiles.Children.Add(Row(f.Name, Net.Size(f.Size)));
        if (o.Files.Count > 5) AskFiles.Children.Add(Row($"and {o.Files.Count - 5} more", Net.Size(o.Total) + " in total"));
        ShowCode(o.Code, o.Code == null ? "Only accept files from someone you know." : Stranger(o.From, o.Changed) + $"Accept only if {o.From} shows the same code.");
    }, ct);

    // The two haven't met. Nothing leaves this computer before the person says the codes are the same.
    Task<bool> Compare(Check c, CancellationToken ct) => Question(() =>
    {
        AskTitle.Text = $"Does {c.Name} show this code?"; NoButton.Content = "No"; YesButton.Content = "Yes, the same";
        ShowCode(c.Code, Stranger(c.Name, c.Changed) + "If the codes differ, someone else is answering. You only do this once.");
    }, ct);

    static string Stranger(string name, bool changed) => changed ? $"This is not the {name} you used before, or Drop was installed again there. " : "";
    void ShowCode(string? code, string note) { AskCode.Text = code ?? ""; AskCode.Visibility = code == null ? Visibility.Collapsed : Visibility.Visible; AskNote.Text = note; }

    readonly SemaphoreSlim questions = new(1, 1);   // one at a time: files can be offered while something is being sent
    async Task<bool> Question(Action fill, CancellationToken ct)
    {
        await questions.WaitAsync(ct).ConfigureAwait(false);
        try { return await Put(fill, ct).ConfigureAwait(false); } finally { questions.Release(); }
    }

    async Task<bool> Put(Action fill, CancellationToken ct)
    {
        var mine = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dispatcher.InvokeAsync(() =>
        {
            answer = mine; AskFiles.Children.Clear(); fill();
            AskPanel.Visibility = Visibility.Visible; PhonePanel.Visibility = Visibility.Collapsed; Cover.Visibility = Visibility.Visible; NoButton.Focus();
            bool back = !Seen; popped |= !IsVisible; away.Stop(); Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Topmost = true; if (!back) Activate();
        });
        using var _ = ct.Register(() => mine.TrySetCanceled(ct));
        try { return await mine.Task; }
        finally
        {
            await Dispatcher.InvokeAsync(() =>
            {
                Topmost = false; if (!(mine.Task.IsCompletedSuccessfully && mine.Task.Result)) LeaveAfter(300);
                answer = null; AskPanel.Visibility = Visibility.Collapsed; PhonePanel.Visibility = PhoneOpen ? Visibility.Visible : Visibility.Collapsed; Cover.Visibility = PhonePanel.Visibility;
            });
        }
    }

    void Yes_Click(object s, RoutedEventArgs e) => answer?.TrySetResult(true);
    void No_Click(object s, RoutedEventArgs e) => answer?.TrySetResult(false);

    Grid Row(string name, string size)
    {
        var g = new Grid { Margin = new(0, 0, 0, 8) }; g.ColumnDefinitions.Add(new()); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var r = new TextBlock { Text = size, Foreground = (Brush)FindResource("Soft"), Margin = new(16, 0, 0, 0) }; Grid.SetColumn(r, 1);
        g.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = name }); g.Children.Add(r); return g;
    }

    // Only points at the file. Opening it stays the user's own choice.
    void Reveal(string file)
    {
        if (!File.Exists(file)) { Folder_Click(this, new()); return; }
        try { var i = new ProcessStartInfo("explorer.exe") { UseShellExecute = false, Arguments = $"/select,\"{file}\"" }; Process.Start(i)?.Dispose(); }
        catch (System.ComponentModel.Win32Exception x) { Say("Can't open the folder", x.Message); }
    }

    void Folder_Click(object s, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(inbox.Folder); Process.Start(new ProcessStartInfo(inbox.Folder) { UseShellExecute = true })?.Dispose(); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Say("Can't open the folder", x.Message); }
    }

    // ---- phone

    // The panel with the code is open. The link itself can also be on without it, for a phone that is remembered.
    bool PhoneOpen;
    static string? KeptKey() => Engine.KeptKey();

    bool OpenLink()
    {
        try { Watch(engine.OpenLink()); return true; }
        catch (Exception x) when (x is InvalidOperationException or System.Net.Sockets.SocketException) { Say("The phone link can't start", x.Message); return false; }
    }

    void Watch(PhoneLink p)
    {
        p.Share(chosen);
        p.Given += f => Dispatcher.InvokeAsync(() => OnPhone($"Your phone has {Path.GetFileName(f)}", "It was saved from the page."));
        p.Shown += f => Dispatcher.InvokeAsync(() => OnPhone(PhoneLink.Shows(chosen) is > 1 and var n ? $"Your phone shows {n} pictures" : $"Your phone shows {Path.GetFileName(f)}", chosen.Count > PhoneLink.Shows(chosen) ? "Hold a picture there to save it. Tap Save for the rest." : "Hold a picture there to save it to Photos."));
        Link.Text = p.Url; Code.Source = Picture(Qr.Encode(p.Url));
    }

    // Something has reached the phone: the panel steps aside, so the drop can be seen leaving.
    void OnPhone(string what, string hint) { if (sending != null || receiving) return; ClosePanel(); Done(what, hint, "Clear", Clear); FallOut(); }

    void Phone_Click(object s, RoutedEventArgs e)
    {
        if (phone == null && !OpenLink()) return;
        PhoneNote.Text = chosen.Count > 0 ? $"{(chosen.Count == 1 ? "Your file is" : $"Your {chosen.Count} files are")} waiting on the page that opens." : "Your phone can send files here. To send something to it, choose files first.";
        ShowKeep(); PhoneOpen = true; PhonePanel.Visibility = Cover.Visibility = Visibility.Visible; PhoneCloseButton.Focus();
    }

    void ShowKeep()
    {
        bool kept = KeptKey() != null; KeepBox.IsChecked = kept; PhoneCloseButton.Content = kept ? "Done" : "Close the link";
        KeepNote.Text = kept ? "Bookmark the page on your phone. It works while Drop is open or waiting next to the clock, for anyone who has the link. This page is not encrypted, so use it at home." : "Use the same Wi-Fi. Anyone with this link can do the same until you close it. This page is not encrypted, so use it at home.";
    }

    void Keep_Changed(object s, RoutedEventArgs e)
    {
        if (KeepBox.IsChecked == (KeptKey() != null)) return;   // only showing how it is
        try { Engine.Keep(KeepBox.IsChecked == true); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { KeepNote.Text = x.Message; return; }
        if (OpenLink()) ShowKeep(); else ClosePanel();
    }

    void PhoneClose_Click(object s, RoutedEventArgs e) => ClosePhone();
    void ClosePanel() { PhoneOpen = false; PhonePanel.Visibility = Visibility.Collapsed; if (answer == null) Cover.Visibility = Visibility.Collapsed; }
    void ClosePhone() { ClosePanel(); if (KeptKey() == null) engine.CloseLink(); }

    static BitmapSource Picture(bool[,] m)
    {
        int n = Qr.Size; var px = new byte[n * n]; for (int r = 0; r < n; r++) for (int c = 0; c < n; c++) px[r * n + c] = m[r, c] ? (byte)0 : (byte)255;
        return BitmapSource.Create(n, n, 96, 96, PixelFormats.Gray8, null, px, n);
    }

    // ---- looks

    // Dark words on the warm liquid, light ones while the drop is still nearly empty.
    void BallText(string main, string sub) { BallMain.Text = main; BallSub.Text = sub; BallWords.Visibility = Visibility.Visible; }

    void ShowBall()
    {
        if (sending != null) return;
        Fill(Full);
        if (chosen.Count == 0) BallText("Drop", "Choose files");
        else BallText(chosen.Count == 1 ? "1 file" : $"{chosen.Count} files", Net.Size(chosen.Sum(f => File.Exists(f) ? new FileInfo(f).Length : 0)));
    }

    const double Full = .95;   // nothing is on its way, and the liquid's surface still shows
    void Fill(double part) { Pond.Level = part; BallWords.SetValue(TextElement.ForegroundProperty, FindResource(part < .4 ? "Ink" : "OnWarm")); Pond.Refresh(); }

    // While the other side decides, a little liquid sloshes at the bottom.
    void Waiting(bool on) { Pond.Sloshing = on; if (on) BallText("", ""); }

    // Sent: the full drop lets go and leaves through the water. A new one rises.
    async void FallOut()
    {
        BallText("\u2713", "Sent"); Fill(1); await Task.Delay(450); if (sending == null && !receiving) Pond.Next(false, .7, ShowBall);
    }

    // Received: a drop falls in from the sky. It starts late, so it has left the other screen first.
    async void FallIn()
    {
        Pond.Next(true, .5, () => { BallText("\u2713", "Got it"); Fill(1); }); await Task.Delay(Still ? 1800 : 5200); if (sending == null && !receiving && BallMain.Text == "\u2713") ShowBall();
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);

    // Title bar in the window's own colour. Older Windows versions ignore this.
    void DarkFrame()
    {
        var h = new WindowInteropHelper(this).Handle; int dark = 1, caption = 0x00401F10;
        DwmSetWindowAttribute(h, 20, ref dark, 4); DwmSetWindowAttribute(h, 35, ref caption, 4);
    }

    static string Count(int n) => n == 1 ? "1 file" : $"{n} files";
}
