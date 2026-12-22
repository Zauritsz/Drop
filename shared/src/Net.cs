using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Drop.Shared;

/// <summary>Small helpers shared by the app-to-app link and the phone page.</summary>
public static class Net
{
    /// <summary>Set DROP_LOCAL=1 to keep everything on this computer. Handy for running two windows side by side.</summary>
    public static bool LocalOnly { get; set; } = Environment.GetEnvironmentVariable("DROP_LOCAL") == "1";

    public static IPAddress ListenOn => LocalOnly ? IPAddress.Loopback : IPAddress.Any;

    /// <summary>Home and office networks only. Anything else is refused.</summary>
    public static bool IsLan(IPAddress a)
    {
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        if (IPAddress.IsLoopback(a)) return true;
        if (a.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = a.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    /// <summary>This computer's network addresses with their broadcast address, the ones with a router first.</summary>
    public static List<(IPAddress Address, IPAddress Broadcast)> Lans()
    {
        if (LocalOnly) return [(IPAddress.Loopback, IPAddress.Parse("127.255.255.255"))];
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(n => n.GetIPProperties())
            .OrderByDescending(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
            .SelectMany(p => p.UnicastAddresses)
            .Where(u => u.Address.AddressFamily == AddressFamily.InterNetwork && IsLan(u.Address))
            .Select(u =>
            {
                byte[] ip = u.Address.GetAddressBytes(), mask = u.IPv4Mask.GetAddressBytes();
                return (u.Address, new IPAddress(ip.Select((x, i) => (byte)(x | ~mask[i])).ToArray()));
            }).ToList();
    }

    public static TcpListener Listen(int port)
    {
        try { var l = new TcpListener(ListenOn, port); l.Start(); return l; }
        catch (SocketException) { var l = new TcpListener(ListenOn, 0); l.Start(); return l; }   // port in use: take any free one
    }

    /// <summary>Reads text up to <paramref name="end"/>. Gives up when it gets longer than <paramref name="max"/> bytes.</summary>
    public static async Task<string> ReadUntil(Stream s, string end, int max, CancellationToken ct)
    {
        var buf = new List<byte>(256); var one = new byte[1]; var tail = Encoding.ASCII.GetBytes(end);
        while (true)
        {
            if (await s.ReadAsync(one, ct) == 0) throw new EndOfStreamException("The other side hung up.");
            buf.Add(one[0]);
            if (buf.Count >= tail.Length && buf[^1] == tail[^1] && buf.Skip(buf.Count - tail.Length).SequenceEqual(tail))
                return Encoding.UTF8.GetString(buf.ToArray(), 0, buf.Count - tail.Length);
            if (buf.Count >= max) throw new InvalidDataException("That message is too long.");
        }
    }

    public static CancellationTokenSource Limit(CancellationToken ct, double seconds)
    {
        var c = CancellationTokenSource.CreateLinkedTokenSource(ct); c.CancelAfter(TimeSpan.FromSeconds(seconds)); return c;
    }

    /// <summary>A name from someone else, safe to show on one line.</summary>
    public static string CleanLabel(string? s, int max = 40)
    {
        s = new string((s ?? "").Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim();
        return s.Length == 0 ? "Unknown" : s.Length > max ? s[..max] : s;
    }

    public static string Size(long n) => n < 1024 ? $"{n} B" : n < 1 << 20 ? $"{n / 1024.0:0} KB" : n < 1 << 30 ? $"{n / 1048576.0:0.0} MB" : $"{n / 1073741824.0:0.00} GB";
}
