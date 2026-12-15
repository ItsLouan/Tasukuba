using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Tasukuba.Models;

namespace Tasukuba.Services;

public sealed class ServerPingService
{
    private static readonly HttpClient SharedHttpClient = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5),
            SslOptions = new System.Net.Security.SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, _, _, _) => true
            }
        };

        return new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICMP_ECHO_REPLY
    {
        public uint Address;
        public uint Status;
        public uint RoundTripTime;
        public ushort DataSize;
        public ushort Reserved;
        public IntPtr Data;
        public byte Ttl;
        public byte Tos;
        public byte Flags;
        public byte OptionsSize;
        public IntPtr OptionsData;
    }

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern IntPtr IcmpCreateFile();

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern bool IcmpCloseHandle(IntPtr handle);

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint IcmpSendEcho2Ex(
        IntPtr icmpHandle, IntPtr ev, IntPtr apc, IntPtr apcCtx,
        uint srcAddr, uint dstAddr,
        byte[] reqData, ushort reqSize, IntPtr reqOpts,
        byte[] replyBuf, uint replySize, uint timeout);

    public async Task<List<ServerStatus>> CheckAllAsync(
        IReadOnlyList<ServerEntry> servers,
        int timeoutMs,
        CancellationToken ct)
    {
        var physicalIp = FindPhysicalIpv4();
        var tasks = servers
            .Where(s => !string.IsNullOrWhiteSpace(s.Host) || !string.IsNullOrWhiteSpace(s.Url))
            .Select(s => CheckOneAsync(s, physicalIp, timeoutMs, ct));

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return results.ToList();
    }

    private static IPAddress? FindPhysicalIpv4()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                    continue;

                var desc = $"{ni.Name} {ni.Description}";
                if (desc.Contains("tun", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("tap", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("vpn", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("wintun", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("wireguard", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("tailscale", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("sing", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("xray", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("vethernet", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("virtual", StringComparison.OrdinalIgnoreCase) ||
                    desc.Contains("bluetooth", StringComparison.OrdinalIgnoreCase))
                    continue;

                var props = ni.GetIPProperties();
                if (!props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.Any.Equals(g.Address)))
                    continue;

                var v4 = props.UnicastAddresses
                    .FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork &&
                                         !IPAddress.IsLoopback(u.Address) &&
                                         !u.Address.ToString().StartsWith("169.254."));
                if (v4 is not null)
                    return v4.Address;
            }
        }
        catch
        {
        }
        return null;
    }

    private static async Task<ServerStatus> CheckOneAsync(
        ServerEntry entry,
        IPAddress? physicalIp,
        int timeoutMs,
        CancellationToken ct)
    {
        var now = DateTime.Now;
        var mode = (entry.Mode ?? "auto").Trim().ToLowerInvariant();

        return mode switch
        {
            "directicmp" => await CheckDirectIcmpAsync(entry, physicalIp, timeoutMs, now).ConfigureAwait(false)
                            ?? Offline(entry, "ICMP", now),
            "http" or "https" => await CheckHttpAsync(entry, timeoutMs, now, ct).ConfigureAwait(false),
            "tcp" => await CheckTcpAsync(entry, timeoutMs, now, ct).ConfigureAwait(false),
            "ssh" or "sshbanner" => await CheckSshBannerAsync(entry, timeoutMs, now, ct).ConfigureAwait(false),
            "icmp" => await CheckIcmpAsync(entry, timeoutMs, now).ConfigureAwait(false)
                      ?? Offline(entry, "ICMP", now),
            _ => await CheckAutoAsync(entry, physicalIp, timeoutMs, now, ct).ConfigureAwait(false)
        };
    }

    private static async Task<ServerStatus> CheckAutoAsync(
        ServerEntry entry,
        IPAddress? physicalIp,
        int timeoutMs,
        DateTime now,
        CancellationToken ct)
    {
        // 1. Prefer real direct ICMP bound to physical NIC (bypasses local VPN/TUN fake-IP)
        if (physicalIp is not null)
        {
            var direct = await CheckDirectIcmpAsync(entry, physicalIp, timeoutMs, now).ConfigureAwait(false);
            if (direct is not null)
                return direct;
        }

        // 2. Try standard ICMP if not intercepted locally
        var icmp = await CheckIcmpAsync(entry, timeoutMs, now).ConfigureAwait(false);
        if (icmp is not null)
        {
            bool suspiciousLocalReply = icmp.LatencyMs <= 1 && !IsPrivateOrLoopback(entry.Host);
            if (!suspiciousLocalReply)
                return icmp;
        }

        // 3. Fallback to persistent HTTP probe (safe against fail2ban and fake-IP TCP)
        if (!string.IsNullOrWhiteSpace(entry.Url))
            return await CheckHttpAsync(entry, timeoutMs, now, ct).ConfigureAwait(false);

        return await CheckTcpAsync(entry, timeoutMs, now, ct).ConfigureAwait(false);
    }

    private static Task<ServerStatus?> CheckDirectIcmpAsync(
        ServerEntry entry,
        IPAddress? physicalIp,
        int timeoutMs,
        DateTime now)
    {
        return Task.Run<ServerStatus?>(() =>
        {
            if (physicalIp is null) return null;

            IPAddress? dstIp;
            if (!IPAddress.TryParse(entry.Host, out dstIp))
            {
                try
                {
                    dstIp = Dns.GetHostAddresses(entry.Host)
                        .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                }
                catch
                {
                    return null;
                }
            }
            if (dstIp is null || dstIp.AddressFamily != AddressFamily.InterNetwork)
                return null;

            IntPtr handle = IcmpCreateFile();
            if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                return null;

            var reply = new byte[256];
            var pin = GCHandle.Alloc(reply, GCHandleType.Pinned);
            try
            {
                uint src = BitConverter.ToUInt32(physicalIp.GetAddressBytes(), 0);
                uint dst = BitConverter.ToUInt32(dstIp.GetAddressBytes(), 0);
                var data = new byte[32];

                uint count = IcmpSendEcho2Ex(
                    handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    src, dst,
                    data, (ushort)data.Length, IntPtr.Zero,
                    reply, (uint)reply.Length,
                    (uint)Math.Clamp(timeoutMs, 300, 10000));

                if (count == 0)
                    return null;

                var echo = Marshal.PtrToStructure<ICMP_ECHO_REPLY>(pin.AddrOfPinnedObject());
                if (echo.Status != 0)
                    return null;

                return new ServerStatus
                {
                    Name = entry.Name,
                    Host = entry.Host,
                    IsOnline = true,
                    LatencyMs = echo.RoundTripTime,
                    Method = $"ICMP (TTL {echo.Ttl})",
                    ShowOnBar = entry.ShowOnBar,
                    CheckedAt = now
                };
            }
            catch
            {
                return null;
            }
            finally
            {
                pin.Free();
                IcmpCloseHandle(handle);
            }
        });
    }

    private static async Task<ServerStatus> CheckHttpAsync(
        ServerEntry entry,
        int timeoutMs,
        DateTime now,
        CancellationToken ct)
    {
        var url = !string.IsNullOrWhiteSpace(entry.Url)
            ? entry.Url.Trim()
            : $"http://{entry.Host}/";

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.ConnectionClose = false;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            var sw = Stopwatch.StartNew();
            using var resp = await SharedHttpClient
                .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                .ConfigureAwait(false);
            sw.Stop();

            _ = await resp.Content.ReadAsByteArrayAsync(cts.Token).ConfigureAwait(false);

            int code = (int)resp.StatusCode;
            return new ServerStatus
            {
                Name = entry.Name,
                Host = entry.Host,
                IsOnline = true,
                LatencyMs = sw.ElapsedMilliseconds,
                Method = $"HTTP {code}",
                ShowOnBar = entry.ShowOnBar,
                CheckedAt = now
            };
        }
        catch
        {
            return Offline(entry, "HTTP", now);
        }
    }

    private static async Task<ServerStatus?> CheckIcmpAsync(
        ServerEntry entry,
        int timeoutMs,
        DateTime now)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(entry.Host, timeoutMs).ConfigureAwait(false);
            if (reply.Status == IPStatus.Success)
            {
                return new ServerStatus
                {
                    Name = entry.Name,
                    Host = entry.Host,
                    IsOnline = true,
                    LatencyMs = reply.RoundtripTime,
                    Method = "ICMP",
                    ShowOnBar = entry.ShowOnBar,
                    CheckedAt = now
                };
            }
        }
        catch
        {
        }
        return null;
    }

    private static async Task<ServerStatus> CheckTcpAsync(
        ServerEntry entry,
        int timeoutMs,
        DateTime now,
        CancellationToken ct)
    {
        int port = entry.TcpPort is > 0 and <= 65535 ? entry.TcpPort : 80;
        try
        {
            using var tcp = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            var sw = Stopwatch.StartNew();
            await tcp.ConnectAsync(entry.Host, port, cts.Token).ConfigureAwait(false);
            sw.Stop();

            return new ServerStatus
            {
                Name = entry.Name,
                Host = entry.Host,
                IsOnline = true,
                LatencyMs = sw.ElapsedMilliseconds,
                Method = $"TCP:{port}",
                ShowOnBar = entry.ShowOnBar,
                CheckedAt = now
            };
        }
        catch
        {
            return Offline(entry, $"TCP:{port}", now);
        }
    }

    private static async Task<ServerStatus> CheckSshBannerAsync(
        ServerEntry entry,
        int timeoutMs,
        DateTime now,
        CancellationToken ct)
    {
        int port = entry.TcpPort is > 0 and <= 65535 ? entry.TcpPort : 22;
        try
        {
            using var tcp = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            var sw = Stopwatch.StartNew();
            await tcp.ConnectAsync(entry.Host, port, cts.Token).ConfigureAwait(false);

            var buf = new byte[32];
            int read = await tcp.GetStream().ReadAsync(buf, cts.Token).ConfigureAwait(false);
            sw.Stop();

            if (read > 0)
            {
                return new ServerStatus
                {
                    Name = entry.Name,
                    Host = entry.Host,
                    IsOnline = true,
                    LatencyMs = sw.ElapsedMilliseconds,
                    Method = $"SSH:{port}",
                    ShowOnBar = entry.ShowOnBar,
                    CheckedAt = now
                };
            }
        }
        catch
        {
        }
        return Offline(entry, $"SSH:{port}", now);
    }

    private static ServerStatus Offline(ServerEntry entry, string method, DateTime now) => new()
    {
        Name = entry.Name,
        Host = entry.Host,
        IsOnline = false,
        LatencyMs = null,
        Method = method,
        ShowOnBar = entry.ShowOnBar,
        CheckedAt = now
    };

    private static bool IsPrivateOrLoopback(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            return true;

        if (!IPAddress.TryParse(host, out var ip))
            return false;

        if (IPAddress.IsLoopback(ip))
            return true;

        var b = ip.GetAddressBytes();
        if (b.Length == 4)
        {
            return b[0] == 10 ||
                   (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                   (b[0] == 192 && b[1] == 168);
        }
        return false;
    }
}
