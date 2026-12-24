using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Drop.Shared;
using Path = System.IO.Path;

namespace Drop;

public partial class MainWindow : Window
{
    readonly Inbox inbox = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Drop"));
    readonly Transfer transfer;
    Discovery? discovery;
    PhoneLink? phone;
    List<string> chosen = [];
    Folders? zips;
    CancellationTokenSource? sending;
    TaskCompletionSource<bool>? answer;
    static readonly string Me = Environment.GetEnvironmentVariable("DROP_NAME") is { Length: > 0 } n ? n : Environment.MachineName;
    long lastTick;
    Action? action;
    static bool Moves => SystemParameters.ClientAreaAnimation;
    const double Mid = 212, Orbit = 158, Ring = 92;
    const int Places = 6;

    public MainWindow()
    {
        InitializeComponent();
        DrawStars();
        transfer = new Transfer { Inbox = inbox, Ask = AskUser };
        transfer.Receiving += p => Show(p, "Receiving", false);
        transfer.Received += (files, from) => Dispatcher.InvokeAsync(() => Got(files, from));
        transfer.ReceiveFailed += why => Dispatcher.InvokeAsync(() => Done("The transfer stopped", why));
        SourceInitialized += (_, _) => DarkFrame(); Loaded += (_, _) => { Breathe(); Begin(); };
        Closed += (_, _) => { sending?.Cancel(); phone?.Dispose(); discovery?.Dispose(); transfer.Dispose(); zips?.Dispose(); };
        PreviewKeyDown += (_, e) => { if (e.Key != Key.Escape || answer != null) return; if (phone != null) ClosePhone(); else CloseMore(); };
    }

    void Begin()
    {
        try
        {
            transfer.Start(); discovery = new Discovery(Me, transfer.Port);
            discovery.Changed += () => Dispatcher.InvokeAsync(ShowPeers); discovery.Start();
            ShowPeers();
        }
        catch (System.Net.Sockets.SocketException e) { Say("Drop can't use the network", e.Message); }
    }

    // ---- choosing and sending

    void Choose_Click(object s, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Choose files to send" };
        if (d.ShowDialog(this) == true) _ = Choose(d.FileNames);
    }

    static bool HasFiles(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop);

    void Window_DragOver(object s, DragEventArgs e)
    {
        e.Handled = true; e.Effects = HasFiles(e) && sending == null && answer == null ? DragDropEffects.Copy : DragDropEffects.None;
        if (e.Effects != DragDropEffects.None) { Swell(1.1); BallText("Let go", "to choose"); }
    }

    void Window_DragLeave(object s, DragEventArgs e) { Swell(1); ShowBall(); }

    void Window_Drop(object s, DragEventArgs e) { Swell(1); ShowBall(); if (sending == null && answer == null && e.Data.GetData(DataFormats.FileDrop) is string[] p) _ = Choose(p); }

    async Task<bool> Choose(string[] paths)
    {
        if (sending != null) return false;
        List<string> files; var packed = new Folders();
        if (!paths.Any(Directory.Exists)) files = paths.Where(File.Exists).ToList();
        else
        {
            // Zipping counts as sending: it can be cancelled, and nothing else can start meanwhile.
            sending = new(); ShowPeers(); Waiting(true); BallText("...", "zipping"); Say("Zipping the folder", "It is sent as one zip file.", "Cancel", () => sending?.Cancel());
            long shown = 0; string? why = null; files = [];
            void Tell(long done) { if (done - shown < 5_000_000) return; shown = done; Dispatcher.InvokeAsync(() => { if (sending != null) BallText("...", Net.Size(done)); }); }
            try { files = await packed.Pack(paths, Tell, sending.Token); }
            catch (OperationCanceledException) { why = "Cancelled."; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { why = e.Message; }
            sending.Dispose(); sending = null; Waiting(false); ShowPeers();
            if (why != null) { packed.Dispose(); ShowBall(); Say("The folder wasn't chosen", why); return false; }
        }
        if (files.Count == 0) { packed.Dispose(); ShowBall(); Say("Nothing to send", "That file or folder is no longer there."); return false; }
        var old = zips; zips = packed; chosen = files; phone?.Share(chosen); old?.Dispose(); ShowBall(); ShowPeers();
        Say(files.Count == 1 ? Path.GetFileName(files[0]) : $"{Count(files.Count)} ready", (discovery?.Peers.Count > 0 ? "Pick a computer on the ring." : "No computer found yet. You can use a phone."), "Clear", Clear);
        return true;
    }

    void Clear() { chosen = []; phone?.Share(chosen); zips?.Dispose(); ShowBall(); ShowPeers(); Idle(); }

    void Idle()
    {
        if (discovery?.Peers.Count > 0) Say("Choose files, then a computer", $"Others see you as {Me}.");
        else Say("Looking for computers", $"Open Drop on another computer on this network. It sees you as {Me}.");
        idle = true;
    }
    bool idle;

    // Nearby computers float on the ring. With more than fit, the last place opens the full list.
    void ShowPeers()
    {
        var peers = discovery?.Peers ?? []; PeerList.Children.Clear(); MoreList.Children.Clear();
        int n = Math.Min(peers.Count, Places);
        for (int i = 0; i < n; i++)
        {
            Button b; if (i == Places - 1 && peers.Count > Places) { b = Orb($"{peers.Count - i} more", "\uE712"); b.Click += (_, _) => { MorePanel.Visibility = Cover.Visibility = Visibility.Visible; MoreCloseButton.Focus(); }; }
            else b = Orb(peers[i]);
            var at = Place(i, n); Canvas.SetLeft(b, at.X - 50); Canvas.SetTop(b, at.Y - 30); PeerList.Children.Add(b);
        }
        if (peers.Count > Places) foreach (var p in peers) MoreList.Children.Add(Orb(p));
        if (idle || Status.Text == "") Idle();
    }

    // Starts at the upper right, so a single computer sits clear of the title and the text below.
    static Point Place(int i, int n) { double a = (-50 + 360.0 * i / n) * Math.PI / 180; return new(Mid + Orbit * Math.Cos(a), Mid + Orbit * Math.Sin(a)); }

    Button Orb(string name, string icon) => new() { Style = (Style)FindResource("Orb"), Width = 100, Content = name, Tag = icon, ToolTip = name, IsEnabled = sending == null };

    Button Orb(Peer p)
    {
        var b = Orb(p.Name, "\uE7F8");
        AutomationProperties.SetName(b, chosen.Count > 0 ? "Send to " + p.Name : p.Name + ", choose files first");
        b.Click += (_, _) => { CloseMore(); if (chosen.Count == 0) Choose_Click(b, new()); else _ = Send(p); };
        b.DragOver += (_, e) => { e.Handled = true; e.Effects = HasFiles(e) && sending == null ? DragDropEffects.Copy : DragDropEffects.None; if (e.Effects != DragDropEffects.None) Say("Send to " + p.Name, "Let go to send."); };
        b.Drop += (_, e) => { e.Handled = true; Swell(1); if (sending == null && e.Data.GetData(DataFormats.FileDrop) is string[] f) _ = ChooseAndSend(f, p); };
        return b;
    }

    async Task ChooseAndSend(string[] paths, Peer p) { if (await Choose(paths)) await Send(p); }

    async Task Send(Peer p)
    {
        if (sending != null) return;
        sending = new(); ShowPeers(); Waiting(true); BallText("...", "waiting"); Say($"Waiting for {p.Name}", "They have to accept first.", "Cancel", () => sending?.Cancel());
        (string, string) end; int count = chosen.Count; bool sent = false;
        try { await Transfer.Send(p, Me, chosen, x => Show(x, "Sending to " + p.Name, true), sending.Token); end = ($"Sent {Count(count)} to {p.Name}", "The copy was checked and is complete."); sent = true; }
        catch (OperationCanceledException) { end = ("Cancelled", "Nothing was sent."); }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { end = ("Not sent", e.Message); }
        sending.Dispose(); sending = null; ShowPeers(); Done(end.Item1, end.Item2);
        if (chosen.Count > 0) Action("Clear", Clear);
        if (sent) await Tick("Sent");
    }

    void Show(Progress p, string what, bool canCancel)
    {
        if (p.Done < p.Total && Environment.TickCount64 - Interlocked.Read(ref lastTick) < 60) return;
        Interlocked.Exchange(ref lastTick, Environment.TickCount64);
        Dispatcher.InvokeAsync(() =>
        {
            if (canCancel && sending == null) return;
            double part = p.Total == 0 ? 1 : (double)p.Done / p.Total; Waiting(false); DrawArc(part); BallText($"{Math.Floor(part * 100)}%", $"of {Net.Size(p.Total)}");
            Say(what, $"{Net.Size(p.Done)} of {Net.Size(p.Total)}", canCancel ? "Cancel" : null, canCancel ? () => sending?.Cancel() : null);
        });
    }

    void Done(string text, string hint = "", string? button = null, Action? run = null)
    {
        if (sending == null) { Waiting(false); DrawArc(0); ShowBall(); }
        Say(text, hint, button, run);
    }

    void Got(IReadOnlyList<string> files, string from)
    {
        Done($"Received {Count(files.Count)} from {from}", files.Count == 1 ? Path.GetFileName(files[0]) : "Saved in Downloads\\Drop.", "Show in folder", () => Reveal(files[0])); if (sending == null) _ = Tick("Got it");
    }

    void Say(string text, string hint = "", string? button = null, Action? run = null) { idle = false; Status.Text = text; Hint.Text = hint; Action(button, run); }
    void Action(string? button, Action? run) { action = run; ActionButton.Content = button; ActionButton.Visibility = button == null ? Visibility.Collapsed : Visibility.Visible; }
    void Action_Click(object s, RoutedEventArgs e) => action?.Invoke();

    // ---- receiving

    async Task<bool> AskUser(Offer o, CancellationToken ct)
    {
        var mine = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dispatcher.InvokeAsync(() =>
        {
            answer = mine; AskTitle.Text = $"{o.From} wants to send you {Count(o.Files.Count)}"; AskFiles.Children.Clear();
            foreach (var f in o.Files.Take(5)) AskFiles.Children.Add(Row(f.Name, Net.Size(f.Size)));
            if (o.Files.Count > 5) AskFiles.Children.Add(Row($"and {o.Files.Count - 5} more", Net.Size(o.Total) + " in total"));
            AskPanel.Visibility = Visibility.Visible; PhonePanel.Visibility = MorePanel.Visibility = Visibility.Collapsed; Cover.Visibility = Visibility.Visible; NoButton.Focus();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate();
        });
        using var _ = ct.Register(() => mine.TrySetCanceled(ct));
        try { return await mine.Task; }
        finally
        {
            await Dispatcher.InvokeAsync(() =>
            {
                answer = null; AskPanel.Visibility = Visibility.Collapsed; PhonePanel.Visibility = phone != null ? Visibility.Visible : Visibility.Collapsed; Cover.Visibility = PhonePanel.Visibility;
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

    void Phone_Click(object s, RoutedEventArgs e)
    {
        var p = new PhoneLink { Inbox = inbox }; p.Share(chosen);
        p.Receiving += x => Show(x, "Receiving from your phone", false);
        p.Received += f => Dispatcher.InvokeAsync(() => { Got([f], "your phone"); PhoneNote.Text = $"Received {Path.GetFileName(f)}"; });
        try { p.Start(); } catch (Exception x) when (x is InvalidOperationException or System.Net.Sockets.SocketException) { p.Dispose(); Say("The phone link can't start", x.Message); return; }
        phone = p; Link.Text = p.Url; Code.Source = Picture(Qr.Encode(p.Url));
        PhoneNote.Text = "Use the same Wi-Fi. Your phone can send files here" + (chosen.Count > 0 ? $" and download {(chosen.Count == 1 ? "the file" : $"the {chosen.Count} files")} you chose." : ". To send something to it, choose files first.");
        PhonePanel.Visibility = Cover.Visibility = Visibility.Visible; PhoneCloseButton.Focus();
    }

    void PhoneClose_Click(object s, RoutedEventArgs e) => ClosePhone();
    void ClosePhone() { phone?.Dispose(); phone = null; PhonePanel.Visibility = Visibility.Collapsed; if (answer == null) Cover.Visibility = Visibility.Collapsed; }

    void MoreClose_Click(object s, RoutedEventArgs e) => CloseMore();
    void CloseMore() { if (MorePanel.Visibility != Visibility.Visible) return; MorePanel.Visibility = Cover.Visibility = Visibility.Collapsed; }

    static BitmapSource Picture(bool[,] m)
    {
        int n = Qr.Size; var px = new byte[n * n]; for (int r = 0; r < n; r++) for (int c = 0; c < n; c++) px[r * n + c] = m[r, c] ? (byte)0 : (byte)255;
        return BitmapSource.Create(n, n, 96, 96, PixelFormats.Gray8, null, px, n);
    }

    // ---- looks

    void BallText(string main, string sub) { BallMain.Text = main; BallSub.Text = sub; }

    void ShowBall()
    {
        if (sending != null) return;
        if (chosen.Count == 0) BallText("Drop", "Choose files"); else BallText(Count(chosen.Count), Net.Size(chosen.Sum(f => File.Exists(f) ? new FileInfo(f).Length : 0)));
    }

    // A full ring for a moment, then back to normal.
    async Task Tick(string word)
    {
        DrawArc(1); BallText("\u2713", word); Swell(1.06); await Task.Delay(260); Swell(1); await Task.Delay(1500);
        if (sending == null && BallMain.Text == "\u2713") { DrawArc(0); ShowBall(); }
    }

    void DrawArc(double part)
    {
        if (part <= 0) { Arc.Data = null; return; }
        if (part >= 1) { Arc.Data = new EllipseGeometry(new Point(Mid, Mid), Ring, Ring); return; }
        double a = part * 2 * Math.PI; var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new(Mid, Mid - Ring), false, false); c.ArcTo(new(Mid + Ring * Math.Sin(a), Mid - Ring * Math.Cos(a)), new(Ring, Ring), 0, part > .5, SweepDirection.Clockwise, true, false); }
        g.Freeze(); Arc.Data = g;
    }

    bool waiting;
    void Waiting(bool on)
    {
        if (on == waiting) return; waiting = on; var r = (RotateTransform)Arc.RenderTransform;
        if (!on) { r.BeginAnimation(RotateTransform.AngleProperty, null); r.Angle = 0; DrawArc(0); return; }
        DrawArc(.22); if (Moves) r.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever });
    }

    double swell = 1;
    void Swell(double to)
    {
        if (to == swell) return; swell = to; var t = (ScaleTransform)DropButton.RenderTransform;
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(Moves ? 220 : 0)) { EasingFunction = new BackEase { Amplitude = .4, EasingMode = EasingMode.EaseOut } };
        t.BeginAnimation(ScaleTransform.ScaleXProperty, a); t.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    // One slow ripple leaves the drop while Drop listens for others.
    void Breathe()
    {
        if (!Moves) return;
        var d = TimeSpan.FromSeconds(5); var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut }; var t = (ScaleTransform)Ripple.RenderTransform;
        var grow = new DoubleAnimation(.55, 1.5, d) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease }; Timeline.SetDesiredFrameRate(grow, 30);
        var fade = new DoubleAnimation(.5, 0, d) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = ease }; Timeline.SetDesiredFrameRate(fade, 30);
        t.BeginAnimation(ScaleTransform.ScaleXProperty, grow); t.BeginAnimation(ScaleTransform.ScaleYProperty, grow); Ripple.BeginAnimation(OpacityProperty, fade);
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);

    // Title bar in the window's own colour. Older Windows versions ignore this.
    void DarkFrame()
    {
        var h = new WindowInteropHelper(this).Handle; int dark = 1, caption = 0x003A1D15;
        DwmSetWindowAttribute(h, 20, ref dark, 4); DwmSetWindowAttribute(h, 35, ref caption, 4);
    }

    static string Count(int n) => n == 1 ? "1 file" : $"{n} files";

    void DrawStars()
    {
        var r = new Random(7);
        for (int i = 0; i < 70; i++)
        {
            double d = 1 + r.NextDouble() * 1.4; var star = new Ellipse { Width = d, Height = d, Fill = Brushes.White, Opacity = .1 + r.NextDouble() * .4 };
            Canvas.SetLeft(star, r.NextDouble() * 1600); Canvas.SetTop(star, r.NextDouble() * 1000); Stars.Children.Add(star);
        }
    }
}
