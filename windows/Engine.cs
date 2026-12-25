using System.Net.Sockets;
using Drop.Shared;

namespace Drop;

/// <summary>The part of Drop that is always on: it is found by others and receives files. It knows nothing about windows.</summary>
sealed class Engine : IDisposable
{
    public static readonly string Me = Environment.GetEnvironmentVariable("DROP_NAME") is { Length: > 0 } n ? n : Environment.MachineName;
    static readonly string KeyFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Drop", "phone.key");

    public Inbox Inbox { get; } = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Drop"));
    public Transfer Transfer { get; }
    /// <summary>This computer's own key and the devices it knows. Loaded at the first transfer, so that waiting stays small.</summary>
    public Lazy<Identity> Identity { get; } = new(() => new(System.IO.Path.Combine(System.IO.Path.GetDirectoryName(KeyFile)!, Net.LocalOnly ? $"devices-test-{Me}.json" : "devices.json")));
    public Discovery? Discovery { get; private set; }
    public PhoneLink? Phone { get; private set; }
    /// <summary>Why Drop can't receive, if it can't.</summary>
    public string? Trouble { get; private set; }
    /// <summary>Who answers when someone wants to send files.</summary>
    public required Func<Offer, CancellationToken, Task<bool>> Ask { get; set; }

    public event Action<Progress, bool>? Receiving;                       // how far, and whether it is the phone
    public event Action<IReadOnlyList<string>, string, bool>? Received;   // files, from whom, and whether that was the last one
    public event Action<string>? Failed;

    // A phone that walks away says nothing, so silence ends a transfer too. The connection itself gives up after 30 seconds.
    long last; volatile bool moving;
    public bool Busy => moving && Environment.TickCount64 - Interlocked.Read(ref last) < 35_000;

    public Engine()
    {
        Transfer = new Transfer { Inbox = Inbox, Me = Identity, Ask = (o, ct) => Ask!(o, ct) };
        Transfer.Receiving += p => Moved(p, false);
        Transfer.Received += (f, from) => { moving = false; Received?.Invoke(f, from, true); };
        Transfer.ReceiveFailed += why => { moving = false; Failed?.Invoke(why); };
    }

    void Moved(Progress p, bool phone) { Interlocked.Exchange(ref last, Environment.TickCount64); moving = true; Receiving?.Invoke(p, phone); }

    public void Start()
    {
        try { Transfer.Start(); Discovery = new Discovery(Me, Transfer.Port); Discovery.Start(); }
        catch (SocketException e) { Trouble = e.Message; }
        KeepLink();
    }

    // ---- the link for a phone

    public static string? KeptKey() { try { return File.ReadAllText(KeyFile) is { Length: 22 } k && k.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? k : null; } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { return null; } }

    public static void Keep(bool on) { if (on) { Directory.CreateDirectory(Path.GetDirectoryName(KeyFile)!); File.WriteAllText(KeyFile, PhoneLink.NewKey()); } else File.Delete(KeyFile); }

    /// <summary>A remembered phone can always reach this computer. False when the network isn't there yet, for example just after Windows starts.</summary>
    public bool KeepLink() { if (Phone != null || KeptKey() == null) return true; try { OpenLink(); return true; } catch (Exception x) when (x is InvalidOperationException or SocketException) { return false; } }

    public PhoneLink OpenLink()
    {
        CloseLink(); var p = new PhoneLink { Inbox = Inbox, Kept = KeptKey() };
        p.Receiving += x => Moved(x, true); p.Received += (f, left) => { moving = left > 0; Received?.Invoke([f], "your phone", left == 0); };
        try { p.Start(); } catch { p.Dispose(); throw; }
        return Phone = p;
    }

    public void CloseLink() { Phone?.Dispose(); Phone = null; }

    public void Dispose() { CloseLink(); Discovery?.Dispose(); Transfer.Dispose(); }
}
