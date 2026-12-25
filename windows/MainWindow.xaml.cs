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
    // The one short fall when a file arrives also plays with Windows' animations off, since many people switch those off for speed. DROP_STILL=1 stops it.
    static bool Falls => Environment.GetEnvironmentVariable("DROP_STILL") != "1";

    public MainWindow()
    {
        InitializeComponent();
        transfer = new Transfer { Inbox = inbox, Ask = AskUser };
        transfer.Receiving += p => Show(p, "Receiving", false);
        transfer.Received += (files, from) => Dispatcher.InvokeAsync(() => Got(files, from));
        transfer.ReceiveFailed += why => Dispatcher.InvokeAsync(() => Done("The transfer stopped", why));
        SourceInitialized += (_, _) => DarkFrame(); Loaded += (_, _) => { Drift(); Begin(); };
        Closed += (_, _) => { sending?.Cancel(); phone?.Dispose(); discovery?.Dispose(); transfer.Dispose(); zips?.Dispose(); };
        PreviewKeyDown += (_, e) => { if (e.Key != Key.Escape || answer != null) return; if (phone != null) ClosePhone(); };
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
        Say(files.Count == 1 ? Path.GetFileName(files[0]) : $"{Count(files.Count)} ready", (discovery?.Peers.Count > 0 ? "Now pick a computer." : "No computer found yet. You can use a phone."), "Clear", Clear);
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

    // Every computer that has Drop open gets a row. The list makes way while something is on its way.
    void ShowPeers()
    {
        var peers = discovery?.Peers ?? []; PeerList.Children.Clear();
        foreach (var p in peers) PeerList.Children.Add(Device(p));
        PeerScroll.Visibility = peers.Count > 0 && sending == null && !receiving ? Visibility.Visible : Visibility.Collapsed;
        if (idle || Status.Text == "") Idle();
    }

    Button Device(Peer p)
    {
        var row = new Grid(); foreach (var w in new[] { GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto }) row.ColumnDefinitions.Add(new() { Width = w });
        void Put(UIElement e, int at) { Grid.SetColumn(e, at); row.Children.Add(e); }
        Put(new TextBlock { Text = "\uE7F8", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 24, VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("Light") }, 0);
        Put(new TextBlock { Text = p.Name, FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new(16, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }, 1);
        if (chosen.Count > 0) Put(new Border { Background = (Brush)FindResource("Warm"), CornerRadius = new(11), Padding = new(18, 8, 18, 9), Child = new TextBlock { Text = "Send", FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("OnWarm") } }, 2);
        var b = new Button { Style = (Style)FindResource("Device"), Content = row, ToolTip = p.Name };
        AutomationProperties.SetName(b, chosen.Count > 0 ? "Send to " + p.Name : p.Name + ", choose files first");
        b.Click += (_, _) => { if (chosen.Count == 0) Choose_Click(b, new()); else _ = Send(p); };
        b.DragOver += (_, e) => { e.Handled = true; e.Effects = HasFiles(e) && sending == null ? DragDropEffects.Copy : DragDropEffects.None; if (e.Effects != DragDropEffects.None) Say("Send to " + p.Name, "Let go to send."); };
        b.Drop += (_, e) => { e.Handled = true; Swell(1); if (sending == null && e.Data.GetData(DataFormats.FileDrop) is string[] f) _ = ChooseAndSend(f, p); };
        return b;
    }

    async Task ChooseAndSend(string[] paths, Peer p) { if (await Choose(paths)) await Send(p); }

    async Task Send(Peer p)
    {
        if (sending != null) return;
        sending = new(); ShowPeers(); Waiting(true); Say($"Waiting for {p.Name}", "They have to accept first.", "Cancel", () => sending?.Cancel());
        (string, string) end; int count = chosen.Count; bool sent = false;
        try { await Transfer.Send(p, Me, chosen, x => Show(x, "Sending to " + p.Name, true), sending.Token); end = ($"Sent {Count(count)} to {p.Name}", "The copy was checked and is complete."); sent = true; }
        catch (OperationCanceledException) { end = ("Cancelled", "Nothing was sent."); }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { end = ("Not sent", e.Message); }
        sending.Dispose(); sending = null; ShowPeers(); Done(end.Item1, end.Item2);
        if (chosen.Count > 0) Action("Clear", Clear);
        if (sent) await FallOut();
    }

    void Show(Progress p, string what, bool canCancel)
    {
        if (p.Done < p.Total && Environment.TickCount64 - Interlocked.Read(ref lastTick) < 60) return;
        Interlocked.Exchange(ref lastTick, Environment.TickCount64);
        Dispatcher.InvokeAsync(() =>
        {
            if (canCancel && sending == null) return;
            double part = p.Total == 0 ? 1 : (double)p.Done / p.Total; if (!canCancel && !receiving) { receiving = true; ShowPeers(); }
            BallWords.Visibility = Visibility.Hidden; Fill(part); Percent.Visibility = Visibility.Visible; Percent.Text = $"{Math.Floor(part * 100)}%";
            Say(what, $"{Net.Size(p.Done)} of {Net.Size(p.Total)}", canCancel ? "Cancel" : null, canCancel ? () => sending?.Cancel() : null);
        });
    }

    bool receiving;
    void Done(string text, string hint = "", string? button = null, Action? run = null)
    {
        receiving = false; if (sending == null) { Waiting(false); ShowBall(); ShowPeers(); }
        Say(text, hint, button, run);
    }

    void Got(IReadOnlyList<string> files, string from, bool land = true)
    {
        Done($"Received {Count(files.Count)} from {from}", files.Count == 1 ? Path.GetFileName(files[0]) : "Saved in Downloads\\Drop.", "Show in folder", () => Reveal(files[0])); if (sending == null && land) _ = FallIn();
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
            AskPanel.Visibility = Visibility.Visible; PhonePanel.Visibility = Visibility.Collapsed; Cover.Visibility = Visibility.Visible; NoButton.Focus();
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
        p.Received += (f, left) => Dispatcher.InvokeAsync(() => { Got([f], "your phone", left == 0); PhoneNote.Text = $"Received {Path.GetFileName(f)}"; });
        p.Given += f => Dispatcher.InvokeAsync(() => { PhoneNote.Text = $"Your phone has {Path.GetFileName(f)}"; if (sending == null && !receiving) { Say($"Sent {Path.GetFileName(f)} to your phone"); _ = FallOut(); } });
        try { p.Start(); } catch (Exception x) when (x is InvalidOperationException or System.Net.Sockets.SocketException) { p.Dispose(); Say("The phone link can't start", x.Message); return; }
        phone = p; Link.Text = p.Url; Code.Source = Picture(Qr.Encode(p.Url));
        PhoneNote.Text = "Use the same Wi-Fi. Your phone can send files here" + (chosen.Count > 0 ? $" and download {(chosen.Count == 1 ? "the file" : $"the {chosen.Count} files")} you chose." : ". To send something to it, choose files first.");
        PhonePanel.Visibility = Cover.Visibility = Visibility.Visible; PhoneCloseButton.Focus();
    }

    void PhoneClose_Click(object s, RoutedEventArgs e) => ClosePhone();
    void ClosePhone() { phone?.Dispose(); phone = null; PhonePanel.Visibility = Visibility.Collapsed; if (answer == null) Cover.Visibility = Visibility.Collapsed; }

    static BitmapSource Picture(bool[,] m)
    {
        int n = Qr.Size; var px = new byte[n * n]; for (int r = 0; r < n; r++) for (int c = 0; c < n; c++) px[r * n + c] = m[r, c] ? (byte)0 : (byte)255;
        return BitmapSource.Create(n, n, 96, 96, PixelFormats.Gray8, null, px, n);
    }

    // ---- looks

    void BallText(string main, string sub) { BallMain.Text = main; BallSub.Text = sub; BallWords.Visibility = Visibility.Visible; }

    void ShowBall()
    {
        if (sending != null) return;
        Percent.Visibility = Visibility.Collapsed; Fill(Full);
        if (chosen.Count == 0) BallText("Drop", "Choose files"); else BallText(Count(chosen.Count), Net.Size(chosen.Sum(f => File.Exists(f) ? new FileInfo(f).Length : 0)));
    }

    // ---- the drop falls out of this screen and into the other one

    bool flying;

    // Moves one value and waits until it is there.
    static Task Go(System.Windows.Media.Animation.Animatable t, DependencyProperty p, double from, double to, int ms, IEasingFunction? how = null)
    {
        t.BeginAnimation(p, new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = how }); return Task.Delay(ms);
    }
    static QuadraticEase Ease(EasingMode m) => new() { EasingMode = m };

    // The link's panel steps aside while the drop falls, so it can be seen.
    async Task Fly(Func<Task> how, string word)
    {
        if (flying) return;
        if (!Falls) { await Tick(word); return; }
        flying = true; Panel.SetZIndex(DropHost, 5); if (answer == null) Cover.Visibility = Visibility.Collapsed;
        try { await how(); }
        finally
        {
            Fall.BeginAnimation(TranslateTransform.YProperty, null); Squash.BeginAnimation(ScaleTransform.ScaleXProperty, null); Squash.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            DropHost.RenderTransformOrigin = new(.5, 1); Panel.SetZIndex(DropHost, 0); flying = false;
            if (answer == null && phone != null) Cover.Visibility = Visibility.Visible;
        }
    }

    // Sent: the full drop lets go and leaves through the bottom. A new one grows where it hung.
    Task FallOut() => Fly(async () =>
    {
        var x = ScaleTransform.ScaleXProperty; var y = ScaleTransform.ScaleYProperty;
        BallText("\u2713", "Sent"); Fill(1); await Task.Delay(450);
        DropHost.RenderTransformOrigin = new(.5, 0);
        _ = Go(Squash, x, 1, .9, 260, Ease(EasingMode.EaseInOut)); await Go(Squash, y, 1, 1.12, 260, Ease(EasingMode.EaseInOut));
        await Go(Fall, TranslateTransform.YProperty, 0, ActualHeight + 60, 520, Ease(EasingMode.EaseIn));
        if (sending == null && !receiving) ShowBall();
        await Task.Delay(500); Squash.BeginAnimation(x, new DoubleAnimation(0, TimeSpan.Zero)); Fall.BeginAnimation(TranslateTransform.YProperty, null);
        var grow = new BackEase { Amplitude = .35, EasingMode = EasingMode.EaseOut };
        _ = Go(Squash, x, 0, 1, 520, grow); await Go(Squash, y, 0, 1, 520, grow);
    }, "Sent");

    // Received: a drop comes in at the top, lands, flattens and splashes. It starts late, so it has left the other screen first.
    Task FallIn() => Fly(async () =>
    {
        var x = ScaleTransform.ScaleXProperty; var y = ScaleTransform.ScaleYProperty;
        _ = Go(Squash, x, 1, 0, 200, Ease(EasingMode.EaseIn)); await Go(Squash, y, 1, 0, 200, Ease(EasingMode.EaseIn));
        BallText("\u2713", "Got it"); Fill(1); await Task.Delay(850);
        Fall.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-ActualHeight, TimeSpan.Zero)); _ = Go(Squash, x, .88, .88, 1); _ = Go(Squash, y, 1.14, 1.14, 1);
        await Go(Fall, TranslateTransform.YProperty, -ActualHeight, 0, 460, Ease(EasingMode.EaseIn));
        Splashes();
        _ = Go(Squash, x, .88, 1.2, 90, Ease(EasingMode.EaseOut)); await Go(Squash, y, 1.14, .74, 90, Ease(EasingMode.EaseOut));
        var wobble = new ElasticEase { Oscillations = 2, Springiness = 4, EasingMode = EasingMode.EaseOut };
        _ = Go(Squash, x, 1.2, 1, 850, wobble); await Go(Squash, y, .74, 1, 850, wobble); await Task.Delay(500);
        if (sending == null && !receiving) ShowBall();
    }, "Got it");

    // Little drops jump away from where the big one landed.
    void Splashes()
    {
        Splash.Children.Clear(); var random = new Random();
        for (int i = 0; i < 14; i++)
        {
            int side = i % 2 == 0 ? 1 : -1; double size = 5 + random.NextDouble() * 9, far = side * (50 + random.NextDouble() * 130), high = 30 + random.NextDouble() * 85; int ms = 520 + random.Next(260);
            var dot = new System.Windows.Shapes.Ellipse { Width = size, Height = size, Fill = (Brush)FindResource(i % 3 == 0 ? "Light" : "Warm") }; Canvas.SetLeft(dot, side * 26 - size / 2); Splash.Children.Add(dot);
            var move = new TranslateTransform(); dot.RenderTransform = move; var half = TimeSpan.FromMilliseconds(ms / 2);
            move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, far, TimeSpan.FromMilliseconds(ms)));
            move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -high, half) { AutoReverse = true, EasingFunction = Ease(EasingMode.EaseOut) });
            dot.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, half) { BeginTime = half });
        }
    }

    // Without movement: full to the brim for a moment, then back to normal.
    async Task Tick(string word)
    {
        BallText("\u2713", word); Fill(1); Swell(1.06); await Task.Delay(260); Swell(1); await Task.Delay(1500);
        if (sending == null && !receiving && BallMain.Text == "\u2713") ShowBall();
    }

    const double Full = .835;   // the liquid's height when nothing is on its way, so its surface shows
    // The liquid stands at this part of the drop, from 0 to 1.
    void Fill(double part)
    {
        double y = part >= 1 ? -14 : 300 - 296 * part;
        Surface.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, TimeSpan.FromMilliseconds(Moves ? 350 : 0)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }

    // While the other side decides, a little liquid sloshes at the bottom.
    void Waiting(bool on)
    {
        if (!on) return;
        BallWords.Visibility = Visibility.Hidden; Percent.Visibility = Visibility.Collapsed;
        if (!Moves) { Fill(.15); return; }
        Surface.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(270, 236, TimeSpan.FromSeconds(1.1)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
    }

    double swell = 1;
    void Swell(double to)
    {
        if (to == swell) return; swell = to; var t = (ScaleTransform)DropButton.RenderTransform;
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(Moves ? 220 : 0)) { EasingFunction = new BackEase { Amplitude = .4, EasingMode = EasingMode.EaseOut } };
        t.BeginAnimation(ScaleTransform.ScaleXProperty, a); t.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    // The surface drifts slowly sideways.
    void Drift()
    {
        if (!Moves) return;
        var a = new DoubleAnimation(0, -240, TimeSpan.FromSeconds(7)) { RepeatBehavior = RepeatBehavior.Forever }; Timeline.SetDesiredFrameRate(a, 30);
        Surface.BeginAnimation(TranslateTransform.XProperty, a);
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int what, ref int value, int size);

    // Title bar in the window's own colour. Older Windows versions ignore this.
    void DarkFrame()
    {
        var h = new WindowInteropHelper(this).Handle; int dark = 1, caption = 0x002A2B0D;
        DwmSetWindowAttribute(h, 20, ref dark, 4); DwmSetWindowAttribute(h, 35, ref caption, 4);
    }

    static string Count(int n) => n == 1 ? "1 file" : $"{n} files";
}
