using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Drop.Shared;

public record FileItem(string Name, long Size);
public record Offer(int V, string From, List<FileItem> Files)
{
    [JsonIgnore] public long Total => Files.Sum(f => f.Size);
    /// <summary>Set when the two devices haven't met: the person has to compare it with the sender's screen. Never comes from the network.</summary>
    [JsonIgnore] public string? Code { get; init; }
    /// <summary>This name belongs to a known device, but this isn't that one.</summary>
    [JsonIgnore] public bool Changed { get; init; }
}
/// <summary>What the sender has to compare before anything leaves, when the two haven't met.</summary>
public record Check(string Name, string Code, bool Changed);
public record Progress(long Done, long Total);

/// <summary>
/// Sends and receives files between two copies of Drop.
/// First they agree on keys, see Secure.cs. Everything after that is encrypted.
/// Sender: one line of JSON with names and sizes. Receiver: "yes", "no", "busy" or "full". Sender: "go", once its own
/// person has compared the code. Then per file its bytes followed by a 32-byte SHA-256, and the receiver ends with "ok".
/// </summary>
public class Transfer : IDisposable
{
    public const int DefaultPort = 8911;
    const int Version = 3, MaxFiles = 1000, MaxHeader = 256 * 1024;

    /// <summary>Asked for every incoming offer. Nothing is written to disk until it returns true.</summary>
    public required Func<Offer, CancellationToken, Task<bool>> Ask { get; init; }
    public required Inbox Inbox { get; init; }
    public required Lazy<Identity> Me { get; init; }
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
            var wire = client.GetStream(); Offer offer; Secure? link;
            using (var t = Net.Limit(stop.Token, 10))
            {
                if (await Greet(wire, t.Token)) link = await Secure.Receive(wire, Me.Value, t.Token); else return;
            }
            using var s = link;
            using (var t = Net.Limit(stop.Token, 10)) offer = Read(JsonSerializer.Deserialize<Offer>(await Net.ReadUntil(s, "\n", MaxHeader, t.Token)));
            if (s.New) offer = offer with { Code = s.Code, Changed = Me.Value.KnowsOther(offer.From, s.Them) };
            else if (Me.Value.NameOf(s.Them) is { } was && was != offer.From) offer = offer with { From = $"{offer.From} (was {was})" };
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
            using (var t = Net.Limit(stop.Token, 120)) if (await Net.ReadUntil(s, "\n", 64, t.Token) != "go") throw new InvalidDataException("The sender stopped it.");
            if (s.New) Me.Value.Remember(s.Them, offer.From);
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

    // A Drop from before the encryption starts with its offer in plain text. It gets an answer, but its files are never taken.
    static async Task<bool> Greet(Stream s, CancellationToken ct)
    {
        var b = new byte[Secure.Hello.Length]; await s.ReadExactlyAsync(b, ct); var hello = Encoding.ASCII.GetString(b); if (hello == Secure.Hello) return true;
        if (hello == "{\"V\":2") { await Net.ReadUntil(s, "\n", MaxHeader, ct); await Say(s, "update"); }
        return false;
    }

    static Offer Read(Offer? o)
    {
        if (o is not { V: Version, Files.Count: > 0 and <= MaxFiles }) throw new InvalidDataException("Not a Drop offer.");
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
    /// <param name="same">Asks the person whether the other screen shows the same code. Only called when the two haven't met.</param>
    public static async Task Send(Peer to, string from, Identity me, IReadOnlyList<string> paths, Func<Check, CancellationToken, Task<bool>> same, Action<Progress>? progress, CancellationToken ct)
    {
        if (to.Old) throw new InvalidOperationException($"{to.Name} has an older Drop without encryption. Update it there first.");
        var files = paths.Select(p => new FileInfo(p)).ToList();
        if (files.Count is 0 or > MaxFiles) throw new InvalidOperationException($"Choose 1 to {MaxFiles} files.");
        var offer = new Offer(Version, from, files.Select(f => new FileItem(f.Name, f.Length)).ToList());
        using var c = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        try
        {
            using (var t = Net.Limit(ct, 6)) await c.ConnectAsync(to.Address, to.Port, t.Token);
            Secure link; using (var t = Net.Limit(ct, 10)) link = await Secure.Send(c.GetStream(), me, to.Name, t.Token);
            using var s = link; await s.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(offer) + "\n"), ct);
            using var asking = Net.Limit(ct, 110); var check = s.New ? same(new(to.Name, s.Code, me.KnowsOther(to.Name, s.Them)), asking.Token) : Task.FromResult(true);
            string answer;
            using (var t = Net.Limit(ct, 90))
                try
                {
                    var hears = Net.ReadUntil(s, "\n", 64, t.Token);
                    if (await Task.WhenAny(hears, check) == check && !await check) { t.Cancel(); try { await hears; } catch (Exception e) when (e is OperationCanceledException or IOException or InvalidDataException) { } throw Different(); }
                    answer = await hears;
                }
                catch { asking.Cancel(); try { await check; } catch (OperationCanceledException) { } throw; }
            if (answer != "yes") { asking.Cancel(); try { await check; } catch (OperationCanceledException) { } }
            if (answer != "yes") throw new InvalidOperationException(answer switch { "no" => $"{to.Name} said no.", "busy" => $"{to.Name} is busy with another transfer.", "full" => $"{to.Name} doesn't have enough space.", _ => $"{to.Name} gave an answer Drop doesn't know." });
            if (!await check) throw Different();
            if (s.New) me.Remember(s.Them, to.Name);
            await Say(s, "go"); long done = 0;
            for (int i = 0; i < files.Count; i++)
            {
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var f = new FileStream(files[i].FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, true);
                await Inbox.Pipe(f, s, offer.Files[i].Size, sha, n => progress?.Invoke(new(done += n, offer.Total)), ct);
                await s.WriteAsync(sha.GetHashAndReset(), ct);
            }
            using (var t = Net.Limit(ct, 60)) if (await Net.ReadUntil(s, "\n", 64, t.Token) != "ok") throw new IOException();
        }
        catch (InvalidDataException) { throw new InvalidOperationException($"The connection with {to.Name} isn't safe. Nothing more was sent."); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new InvalidOperationException($"{to.Name} didn't answer."); }
        catch (Exception e) when (e is SocketException or IOException and not FileNotFoundException) { throw new InvalidOperationException($"Lost the connection with {to.Name}.", e); }
    }

    static InvalidOperationException Different() => new("The codes were different, so nothing was sent.");

    public void Dispose() { if (stop.IsCancellationRequested) return; stop.Cancel(); listener?.Stop(); GC.SuppressFinalize(this); }
}
