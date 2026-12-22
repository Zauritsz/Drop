using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Drop.Shared;

public record FileItem(string Name, long Size);
public record Offer(int V, string From, List<FileItem> Files) { public long Total => Files.Sum(f => f.Size); }
public record Progress(long Done, long Total);

/// <summary>
/// Sends and receives files between two copies of Drop.
/// Sender: one line of JSON with names and sizes. Receiver: "yes", "no", "busy" or "full".
/// Then per file its bytes followed by a 32-byte SHA-256, and the receiver ends with "ok".
/// </summary>
public class Transfer : IDisposable
{
    public const int DefaultPort = 8911;
    const int MaxFiles = 1000, MaxHeader = 256 * 1024;

    /// <summary>Asked for every incoming offer. Nothing is written to disk until it returns true.</summary>
    public required Func<Offer, CancellationToken, Task<bool>> Ask { get; init; }
    public required Inbox Inbox { get; init; }
    public TimeSpan AnswerTime { get; init; } = TimeSpan.FromSeconds(60);
    public event Action<Progress>? Receiving;
    public event Action<List<string>, string>? Received;
    public event Action<string>? ReceiveFailed;
    public int Port => ((System.Net.IPEndPoint)listener!.LocalEndpoint).Port;

    readonly CancellationTokenSource stop = new();
    readonly SemaphoreSlim one = new(1, 1);
    TcpListener? listener;

    public void Start(int port = DefaultPort) { listener = Net.Listen(port); _ = Task.Run(Accept); }

    async Task Accept()
    {
        while (!stop.IsCancellationRequested)
            try { var c = await listener!.AcceptTcpClientAsync(stop.Token); _ = Task.Run(() => Receive(c)); }
            catch (SocketException) { }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
    }

    async Task Receive(TcpClient client)
    {
        using var _ = client; bool mine = false, agreed = false;
        try
        {
            if (!Net.IsLan(((System.Net.IPEndPoint)client.Client.RemoteEndPoint!).Address)) return;
            var s = client.GetStream(); Offer offer;
            using (var t = Net.Limit(stop.Token, 10)) offer = Check(JsonSerializer.Deserialize<Offer>(await Net.ReadUntil(s, "\n", MaxHeader, t.Token)));
            if (!(mine = one.Wait(0))) { await Say(s, "busy"); return; }
            if (!Inbox.HasRoomFor(offer.Total)) { await Say(s, "full"); return; }
            using (var t = Net.Limit(stop.Token, AnswerTime.TotalSeconds))
            {
                var hungUp = HangUp(client, t.Token); var ask = Ask(offer, t.Token);
                if (await Task.WhenAny(ask, hungUp) == hungUp && hungUp.IsCompletedSuccessfully) { t.Cancel(); try { await ask; } catch (OperationCanceledException) { } return; }
                bool yes; try { yes = await ask; } catch (OperationCanceledException) { yes = false; }
                t.Cancel(); try { await hungUp; } catch (OperationCanceledException) { }
                if (!yes) { await Say(s, "no"); return; }
            }
            agreed = true; await Say(s, "yes");
            long done = 0; var saved = new List<string>();
            foreach (var f in offer.Files)
                saved.Add(await Inbox.Save(s, f.Name, f.Size, async hash =>
                {
                    var sent = new byte[32]; using var t = Net.Limit(stop.Token, 30); await s.ReadExactlyAsync(sent, t.Token);
                    return CryptographicOperations.FixedTimeEquals(sent, hash);
                }, n => Receiving?.Invoke(new(done += n, offer.Total)), stop.Token));
            await Say(s, "ok"); Received?.Invoke(saved, offer.From);
        }
        catch (Exception e) when (e is IOException or SocketException or JsonException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException or ObjectDisposedException)
        {
            if (agreed && !stop.IsCancellationRequested) ReceiveFailed?.Invoke(e is InvalidDataException or EndOfStreamException ? e.Message : e is UnauthorizedAccessException ? "Windows won't let Drop save in that folder." : "The connection was lost.");
        }
        finally { if (mine) one.Release(); }
    }

    static Offer Check(Offer? o)
    {
        if (o is not { V: 2, Files.Count: > 0 and <= MaxFiles }) throw new InvalidDataException("Not a Drop offer.");
        long total = 0;
        foreach (var f in o.Files) { if (f is null || f.Size < 0 || f.Size > 1L << 42) throw new InvalidDataException("Not a Drop offer."); total += f.Size; }
        return o with { From = Net.CleanLabel(o.From), Files = o.Files.Select(f => f with { Name = Inbox.SafeName(f.Name) }).ToList() };
    }

    // The sender says nothing while it waits, so a readable socket with no data means it left.
    static async Task HangUp(TcpClient c, CancellationToken ct)
    {
        while (!(c.Client.Poll(0, SelectMode.SelectRead) && c.Client.Available == 0)) await Task.Delay(200, ct);
    }

    static Task Say(Stream s, string word) => s.WriteAsync(Encoding.ASCII.GetBytes(word + "\n")).AsTask();

    /// <summary>Sends files to another computer. Throws an exception with a readable message when it doesn't work.</summary>
    public static async Task Send(Peer to, string from, IReadOnlyList<string> paths, Action<Progress>? progress, CancellationToken ct)
    {
        var files = paths.Select(p => new FileInfo(p)).ToList();
        if (files.Count is 0 or > MaxFiles) throw new InvalidOperationException($"Choose 1 to {MaxFiles} files.");
        var offer = new Offer(2, from, files.Select(f => new FileItem(f.Name, f.Length)).ToList());
        using var c = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        try
        {
            using (var t = Net.Limit(ct, 6)) await c.ConnectAsync(to.Address, to.Port, t.Token);
            var s = c.GetStream(); await s.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(offer) + "\n"), ct);
            string answer; using (var t = Net.Limit(ct, 90)) answer = await Net.ReadUntil(s, "\n", 64, t.Token);
            if (answer != "yes") throw new InvalidOperationException(answer switch { "no" => $"{to.Name} said no.", "busy" => $"{to.Name} is busy with another transfer.", "full" => $"{to.Name} doesn't have enough space.", _ => $"{to.Name} gave an answer Drop doesn't know." });
            long done = 0;
            for (int i = 0; i < files.Count; i++)
            {
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var f = new FileStream(files[i].FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, true);
                await Inbox.Pipe(f, s, offer.Files[i].Size, sha, n => progress?.Invoke(new(done += n, offer.Total)), ct);
                await s.WriteAsync(sha.GetHashAndReset(), ct);
            }
            using (var t = Net.Limit(ct, 60)) if (await Net.ReadUntil(s, "\n", 64, t.Token) != "ok") throw new IOException();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new InvalidOperationException($"{to.Name} didn't answer."); }
        catch (Exception e) when (e is SocketException or IOException and not FileNotFoundException) { throw new InvalidOperationException($"Lost the connection with {to.Name}.", e); }
    }

    public void Dispose() { if (stop.IsCancellationRequested) return; stop.Cancel(); listener?.Stop(); GC.SuppressFinalize(this); }
}
