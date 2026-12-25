using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Drop.Shared;

/// <param name="Old">A Drop from before the encryption. It is shown, but never sent to.</param>
public record Peer(string Id, string Name, IPAddress Address, int Port, bool Old = false);

/// <summary>Finds other computers that have Drop open. Each one calls out on the local network every two seconds.</summary>
public class Discovery(string name, int tcpPort) : IDisposable
{
    public const int Port = 8910;
    record Beacon(string App, int V, string Id, string Name, int Port, bool Bye = false, int Safe = 0);

    public string Id { get; } = Guid.NewGuid().ToString("N");
    public TimeSpan Every { get; init; } = TimeSpan.FromSeconds(2);
    public event Action? Changed;
    readonly Dictionary<string, (Peer Peer, DateTime Seen)> peers = [];
    readonly CancellationTokenSource stop = new();
    UdpClient? udp;

    public List<Peer> Peers { get { lock (peers) return peers.Values.Select(p => p.Peer).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); } }

    public void Start()
    {
        udp = new UdpClient(AddressFamily.InterNetwork) { EnableBroadcast = true };
        udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        udp.Client.Bind(new IPEndPoint(Net.ListenOn, Port));
        _ = Task.Run(Hear); _ = Task.Run(Call);
    }

    async Task Call()
    {
        while (!stop.IsCancellationRequested)
        {
            Shout(false);
            bool gone = false;
            lock (peers) foreach (var id in peers.Where(p => DateTime.UtcNow - p.Value.Seen > Every * 4).Select(p => p.Key).ToList()) gone |= peers.Remove(id);
            if (gone) Changed?.Invoke();
            try { await Task.Delay(Every, stop.Token); } catch (OperationCanceledException) { }
        }
    }

    void Shout(bool bye)
    {
        var msg = JsonSerializer.SerializeToUtf8Bytes(new Beacon("drop", 2, Id, name, tcpPort, bye, 3));
        foreach (var (_, broadcast) in Net.Lans())
            To(broadcast);
        // Also straight to everyone we know: an iPhone can't hear a shout to the whole network without a permission from Apple.
        foreach (var p in Peers) To(p.Address);
        void To(IPAddress a) { try { udp?.Send(msg, msg.Length, new IPEndPoint(a, Port)); } catch (Exception e) when (e is SocketException or ObjectDisposedException) { } }
    }

    async Task Hear()
    {
        while (!stop.IsCancellationRequested)
            try
            {
                var got = await udp!.ReceiveAsync(stop.Token);
                if (got.Buffer.Length > 1024 || !Net.IsLan(got.RemoteEndPoint.Address)) continue;
                var b = JsonSerializer.Deserialize<Beacon>(got.Buffer);
                if (b is not { App: "drop", V: 2, Id.Length: 32, Port: > 0 and < 65536 } || b.Id == Id) continue;
                bool changed;
                lock (peers)
                {
                    if (b.Bye) changed = peers.Remove(b.Id);
                    else if (peers.Count >= 50 && !peers.ContainsKey(b.Id)) continue;
                    else
                    {
                        var p = new Peer(b.Id, Net.CleanLabel(b.Name), got.RemoteEndPoint.Address, b.Port, b.Safe < 3);
                        changed = !peers.TryGetValue(b.Id, out var old) || old.Peer != p;
                        peers[b.Id] = (p, DateTime.UtcNow);
                    }
                }
                if (changed) Changed?.Invoke();
            }
            catch (Exception e) when (e is JsonException or SocketException) { }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException) { return; }
    }

    public void Dispose()
    {
        if (stop.IsCancellationRequested) return;
        stop.Cancel(); Shout(true); udp?.Dispose(); GC.SuppressFinalize(this);
    }
}
