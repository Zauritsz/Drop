using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
    CancellationTokenSource? sending;
    TaskCompletionSource<bool>? answer;
    long lastTick;

    public MainWindow()
    {
        InitializeComponent();
        DrawStars();
        transfer = new Transfer { Inbox = inbox, Ask = AskUser };
        transfer.Receiving += p => Show(p, "Receiving", false);
        transfer.Received += (files, from) => Dispatcher.InvokeAsync(() => Done($"Received {Count(files.Count)} from {from}."));
        transfer.ReceiveFailed += why => Dispatcher.InvokeAsync(() => Done("Nothing more received. " + why));
        Loaded += (_, _) => Begin();
        Closed += (_, _) => { sending?.Cancel(); phone?.Dispose(); discovery?.Dispose(); transfer.Dispose(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && phone != null) ClosePhone(); };
    }

    void Begin()
    {
        try
        {
            transfer.Start(); discovery = new Discovery(Environment.MachineName, transfer.Port);
            discovery.Changed += () => Dispatcher.InvokeAsync(ShowPeers); discovery.Start();
            Status.Text = $"Other computers see you as {Environment.MachineName}.";
        }
        catch (System.Net.Sockets.SocketException e) { Status.Text = "Drop can't use the network: " + e.Message; }
    }

    // ---- choosing and sending

    void Choose_Click(object s, RoutedEventArgs e)
    {
        var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Choose files to send" };
        if (d.ShowDialog(this) == true) Choose(d.FileNames);
    }

    void Window_DragOver(object s, DragEventArgs e) { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }

    void Window_Drop(object s, DragEventArgs e) { if (e.Data.GetData(DataFormats.FileDrop) is string[] p) Choose(p); }

    void Choose(string[] paths)
    {
        var files = paths.Where(File.Exists).ToList();
        if (files.Count == 0) { Status.Text = "Drop sends files, not folders. Zip the folder first."; return; }
        chosen = files; phone?.Share(chosen);
        Chosen.Text = $"{(files.Count == 1 ? Path.GetFileName(files[0]) : Count(files.Count))}, {Net.Size(files.Sum(f => new FileInfo(f).Length))}";
        Status.Text = files.Count < paths.Length ? "Folders were left out." : "Now pick a computer, or use a phone."; ShowPeers();
    }

    void ShowPeers()
    {
        var peers = discovery?.Peers ?? []; Nobody.Visibility = peers.Count == 0 ? Visibility.Visible : Visibility.Collapsed; PeerList.Children.Clear();
        foreach (var p in peers)
        {
            var row = new Grid(); row.ColumnDefinitions.Add(new()); row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
            var send = new TextBlock { Text = chosen.Count > 0 ? "Send" : "Choose files first", Foreground = (Brush)FindResource("Soft"), Margin = new(12, 0, 0, 0) }; Grid.SetColumn(send, 1);
            row.Children.Add(new TextBlock { Text = p.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis }); row.Children.Add(send);
            var b = new Button { Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new(0, 0, 0, 8), Padding = new(16, 13, 16, 13), Background = (Brush)FindResource("Panel"), IsEnabled = sending == null };
            AutomationProperties.SetName(b, chosen.Count > 0 ? "Send to " + p.Name : p.Name + ", choose files first");
            b.Click += (_, _) => { if (chosen.Count == 0) Choose_Click(b, new()); else _ = Send(p); };
            PeerList.Children.Add(b);
        }
    }

    async Task Send(Peer p)
    {
        if (sending != null) return;
        sending = new(); ShowPeers(); Bar.IsIndeterminate = true; CancelButton.Visibility = Busy.Visibility = Visibility.Visible; Status.Text = $"Waiting for {p.Name} to accept.";
        string end;
        try { await Transfer.Send(p, Environment.MachineName, chosen, x => Show(x, "Sending to " + p.Name, true), sending.Token); end = $"Sent {Count(chosen.Count)} to {p.Name}."; }
        catch (OperationCanceledException) { end = "Cancelled."; }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { end = e.Message; }
        sending.Dispose(); sending = null; Done(end); ShowPeers();
    }

    void Cancel_Click(object s, RoutedEventArgs e) => sending?.Cancel();

    void Show(Progress p, string what, bool canCancel)
    {
        if (p.Done < p.Total && Environment.TickCount64 - Interlocked.Read(ref lastTick) < 80) return;
        Interlocked.Exchange(ref lastTick, Environment.TickCount64);
        Dispatcher.InvokeAsync(() =>
        {
            if (canCancel && sending == null) return;
            Busy.Visibility = Visibility.Visible; CancelButton.Visibility = canCancel ? Visibility.Visible : Visibility.Collapsed; Bar.IsIndeterminate = false;
            Bar.Value = p.Total == 0 ? 1 : (double)p.Done / p.Total; Status.Text = $"{what}: {Net.Size(p.Done)} of {Net.Size(p.Total)}";
        });
    }

    void Done(string text) { if (sending == null) { Busy.Visibility = Visibility.Collapsed; Bar.IsIndeterminate = false; } Status.Text = text; }

    // ---- receiving

    async Task<bool> AskUser(Offer o, CancellationToken ct)
    {
        var mine = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await Dispatcher.InvokeAsync(() =>
        {
            answer = mine; AskTitle.Text = $"{o.From} wants to send you {Count(o.Files.Count)}";
            AskFiles.Text = string.Join("\n", o.Files.Take(6).Select(f => $"{f.Name}, {Net.Size(f.Size)}")) + (o.Files.Count > 6 ? $"\nand {o.Files.Count - 6} more, {Net.Size(o.Total)} in total" : "");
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

    void Folder_Click(object s, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(inbox.Folder); Process.Start(new ProcessStartInfo(inbox.Folder) { UseShellExecute = true })?.Dispose(); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { Status.Text = "Can't open the folder: " + x.Message; }
    }

    // ---- phone

    void Phone_Click(object s, RoutedEventArgs e)
    {
        var p = new PhoneLink { Inbox = inbox }; p.Share(chosen);
        p.Receiving += x => Show(x, "Receiving from your phone", false);
        p.Received += f => Dispatcher.InvokeAsync(() => { Done($"Received {Path.GetFileName(f)}."); PhoneNote.Text = Status.Text; });
        try { p.Start(); } catch (Exception x) when (x is InvalidOperationException or System.Net.Sockets.SocketException) { p.Dispose(); Status.Text = x.Message; return; }
        phone = p; Link.Text = p.Url; Code.Source = Picture(Qr.Encode(p.Url));
        PhoneNote.Text = "Your phone must be on the same Wi-Fi. It can send files here" + (chosen.Count > 0 ? $" and download {(chosen.Count == 1 ? "the file" : $"the {chosen.Count} files")} you chose." : ". To send something to it, choose files first.") + " Anyone with this link can do the same until you close this.";
        PhonePanel.Visibility = Cover.Visibility = Visibility.Visible;
    }

    void PhoneClose_Click(object s, RoutedEventArgs e) => ClosePhone();
    void ClosePhone() { phone?.Dispose(); phone = null; PhonePanel.Visibility = Visibility.Collapsed; if (answer == null) Cover.Visibility = Visibility.Collapsed; }

    static BitmapSource Picture(bool[,] m)
    {
        int n = Qr.Size; var px = new byte[n * n]; for (int r = 0; r < n; r++) for (int c = 0; c < n; c++) px[r * n + c] = m[r, c] ? (byte)0 : (byte)255;
        return BitmapSource.Create(n, n, 96, 96, PixelFormats.Gray8, null, px, n);
    }

    // ---- looks

    static string Count(int n) => n == 1 ? "1 file" : $"{n} files";

    void DrawStars()
    {
        var r = new Random(7);
        for (int i = 0; i < 140; i++)
        {
            double d = 1 + r.NextDouble() * 2; var star = new Ellipse { Width = d, Height = d, Fill = Brushes.White, Opacity = .15 + r.NextDouble() * .55 };
            Canvas.SetLeft(star, r.NextDouble() * 1600); Canvas.SetTop(star, r.NextDouble() * 1000); Stars.Children.Add(star);
        }
    }
}
