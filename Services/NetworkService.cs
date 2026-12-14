using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Microsoft.Win32;

namespace NakClean.Services;

public sealed record NetworkAdapterInfo(
    int InterfaceIndex,
    string Name,
    string Description,
    IReadOnlyList<string> DnsServers,
    string? GatewayIp,
    bool IsVpnOrVirtual,
    bool IsDhcpDns)
{
    public string DnsDisplay => DnsServers.Count > 0 ? string.Join(", ", DnsServers) : "DHCP";
}

public sealed record DnsPresetSpec(
    string Id,
    string NameKey,
    string DescKey,
    string Primary,
    string Secondary,
    string[] TagKeys,
    bool IsRecommended = false,
    bool IsDhcp = false)
{
    public string AddressesText => IsDhcp ? "" : $"{Primary} / {Secondary}";
}

public sealed record NetworkActionResult(bool Success, string Detail, bool NeedsReboot = false);

public sealed record PingNodeResult(
    string LabelKey,
    string TargetIp,
    int Sent,
    int Received,
    int AvgMs,
    int JitterMs,
    int LossPercent)
{
    public bool Reachable => Received > 0;
}

/// <summary>
/// Нативная работа с сетевыми адаптерами, DNS-серверами, замером DNS-отклика и базовой починкой сети.
/// Не зависит от локали Windows (команды смены DNS используют числовой InterfaceIndex).
/// </summary>
public static class NetworkService
{
    private static readonly string[] VirtualKeywords =
    [
        "vpn", "xray", "sing-box", "wireguard", "wintun", "tap-", "tun", "openvpn",
        "vethernet", "hyper-v", "vmware", "virtualbox", "zerotier", "tailscale",
        "radmin", "hamachi", "nordlynx", "proton", "amnezia", "outline", "nekoray",
        "v2ray", "clash", "warp", "happ", "mullvad", "surfshark", "fortinet", "cisco anyconnect"
    ];

    public static IReadOnlyList<DnsPresetSpec> Presets { get; } =
    [
        new("cloudflare", "net_p_cf", "net_p_cf_d", "1.1.1.1", "1.0.0.1",
            ["net_tag_fast", "net_tag_privacy", "net_tag_games"], IsRecommended: true),
        new("google", "net_p_gg", "net_p_gg_d", "8.8.8.8", "8.8.4.4",
            ["net_tag_reliable", "net_tag_fast", "net_tag_games"]),
        new("yandex", "net_p_ya", "net_p_ya_d", "77.88.8.8", "77.88.8.1",
            ["net_tag_ru", "net_tag_fast", "net_tag_reliable"]),
        new("opendns", "net_p_od", "net_p_od_d", "208.67.222.222", "208.67.220.220",
            ["net_tag_filter", "net_tag_reliable", "net_tag_cisco"]),
        new("quad9", "net_p_q9", "net_p_q9_d", "9.9.9.9", "149.112.112.112",
            ["net_tag_sec", "net_tag_threats", "net_tag_privacy"]),
        new("adguard", "net_p_ag", "net_p_ag_d", "94.140.14.14", "94.140.15.15",
            ["net_tag_noads", "net_tag_threats", "net_tag_privacy"]),
    ];

    public static IReadOnlyList<NetworkAdapterInfo> GetAdapters()
    {
        var result = new List<NetworkAdapterInfo>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                IPInterfaceProperties props;
                int idx;
                try
                {
                    props = ni.GetIPProperties();
                    var v4 = props.GetIPv4Properties();
                    if (v4 is null) continue;
                    idx = v4.Index;
                }
                catch { continue; }

                var dns = props.DnsAddresses
                    .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
                    .Select(a => a.ToString())
                    .Distinct(StringComparer.Ordinal)
                    .ToList();

                var (isDhcp, regDns) = ReadRegistryDns(ni.Id);
                if (dns.Count == 0 && regDns.Count > 0)
                    dns.AddRange(regDns);

                var gw = props.GatewayAddresses
                    .Select(g => g.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.Any.Equals(a))
                    ?.ToString();

                bool hasV4Addr = props.UnicastAddresses.Any(u => u.Address.AddressFamily == AddressFamily.InterNetwork);
                if (!hasV4Addr && dns.Count == 0) continue;

                bool isVpn = IsVirtualOrVpn(ni);
                // Скрываем чисто внутренние виртуальные интерфейсы (WSL/Hyper-V/VirtualBox) без шлюза и без DNS
                if (isVpn && gw is null && dns.Count == 0) continue;

                result.Add(new NetworkAdapterInfo(idx, ni.Name, ni.Description, dns, gw, isVpn, isDhcp));
            }
        }
        catch { }

        // Сначала обычные физические адаптеры (Ethernet/Wi-Fi), затем VPN/виртуальные
        return result
            .OrderBy(a => a.IsVpnOrVirtual ? 1 : 0)
            .ThenBy(a => a.GatewayIp is null ? 1 : 0)
            .ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static bool IsValidIpv4(string? text, out string normalized)
    {
        normalized = "";
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (!IPAddress.TryParse(s, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork)
            return false;
        // Требуем явный формат a.b.c.d (без сокращённых вроде "1.1")
        if (s.Count(c => c == '.') != 3) return false;
        normalized = ip.ToString();
        return true;
    }

    /// <summary>
    /// Замеряет реальное время ответа DNS-сервера (UDP/53 запрос A-записи example.com).
    /// Если UDP/53 заблокирован, пробует ICMP ping. Возвращает мс (>= 1) или -1 при недоступности.
    /// </summary>
    public static async Task<int> MeasureDnsMsAsync(string serverIp, CancellationToken ct)
    {
        if (!IPAddress.TryParse(serverIp, out var ip)) return -1;

        int best = int.MaxValue;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            int ms = await ProbeUdpDnsAsync(ip, 1200, ct);
            if (ms > 0 && ms < best) best = ms;
        }
        if (best < int.MaxValue) return best;

        // Фоллбэк: если UDP/53 режется политикой, пробуем ICMP
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(ip, 1000);
            if (reply.Status == IPStatus.Success)
                return Math.Max(1, (int)reply.RoundtripTime);
        }
        catch { }

        return -1;
    }

    public static NetworkActionResult ApplyDns(IReadOnlyList<int> interfaceIndices, string? primary, string? secondary)
    {
        if (interfaceIndices.Count == 0)
            return new NetworkActionResult(false, "No network adapter selected.");

        bool setDhcp = string.IsNullOrWhiteSpace(primary);
        string pNorm = "", sNorm = "";
        if (!setDhcp)
        {
            if (!IsValidIpv4(primary, out pNorm))
                return new NetworkActionResult(false, "Invalid primary IPv4 address.");
            if (!string.IsNullOrWhiteSpace(secondary))
            {
                if (!IsValidIpv4(secondary, out sNorm))
                    return new NetworkActionResult(false, "Invalid secondary IPv4 address.");
            }
        }

        // 1. Предпочитаем Set-DnsClientServerAddress по числовому InterfaceIndex (не зависит от кириллицы/кодировки)
        var sb = new StringBuilder();
        sb.Append("[Console]::OutputEncoding = [System.Text.Encoding]::UTF8; $ErrorActionPreference = 'Stop'; try { ");
        foreach (int idx in interfaceIndices)
        {
            if (setDhcp)
                sb.Append($"Set-DnsClientServerAddress -InterfaceIndex {idx} -ResetServerAddresses; ");
            else if (string.IsNullOrEmpty(sNorm))
                sb.Append($"Set-DnsClientServerAddress -InterfaceIndex {idx} -ServerAddresses @('{pNorm}'); ");
            else
                sb.Append($"Set-DnsClientServerAddress -InterfaceIndex {idx} -ServerAddresses @('{pNorm}','{sNorm}'); ");
        }
        sb.Append("} catch { Write-Output ('NAKERR:' + $_.Exception.Message); exit 1 }");

        var ps = RunPowerShell(sb.ToString(), 20000);
        if (ps.ExitCode == 0)
        {
            RunProcess("ipconfig.exe", "/flushdns", 8000);
            return new NetworkActionResult(true, "");
        }

        // 2. Фоллбэк на netsh по числовому InterfaceIndex (если модуль DnsClient недоступен)
        bool anyOk = false;
        string lastErr = ExtractPsError(ps.StdOut, ps.StdErr);
        foreach (int idx in interfaceIndices)
        {
            if (setDhcp)
            {
                var r = RunProcess("netsh.exe", $"interface ipv4 set dnsservers name={idx} source=dhcp", 10000);
                if (r.ExitCode == 0) anyOk = true;
                else lastErr = FirstUsefulLine(r.StdErr, r.StdOut);
            }
            else
            {
                var r1 = RunProcess("netsh.exe", $"interface ipv4 set dnsservers name={idx} source=static address={pNorm} validate=no", 10000);
                if (r1.ExitCode == 0)
                {
                    anyOk = true;
                    if (!string.IsNullOrEmpty(sNorm))
                        RunProcess("netsh.exe", $"interface ipv4 add dnsservers name={idx} address={sNorm} index=2 validate=no", 10000);
                }
                else
                {
                    lastErr = FirstUsefulLine(r1.StdErr, r1.StdOut);
                }
            }
        }

        if (anyOk)
        {
            RunProcess("ipconfig.exe", "/flushdns", 8000);
            return new NetworkActionResult(true, "");
        }

        return new NetworkActionResult(false, string.IsNullOrWhiteSpace(lastErr) ? "Access denied" : lastErr);
    }

    public static NetworkActionResult FlushDns()
    {
        var r = RunProcess("ipconfig.exe", "/flushdns", 10000);
        return new NetworkActionResult(r.ExitCode == 0, FirstUsefulLine(r.StdOut, r.StdErr));
    }

    public static NetworkActionResult RenewIp()
    {
        var r1 = RunProcess("ipconfig.exe", "/release", 15000);
        var r2 = RunProcess("ipconfig.exe", "/renew", 25000);
        bool ok = r2.ExitCode == 0;
        return new NetworkActionResult(ok, FirstUsefulLine(r2.StdErr, r2.StdOut, r1.StdErr));
    }

    public static NetworkActionResult ResetWinsock()
    {
        var r = RunProcess("netsh.exe", "winsock reset", 15000);
        return new NetworkActionResult(r.ExitCode == 0, FirstUsefulLine(r.StdErr, r.StdOut), NeedsReboot: r.ExitCode == 0);
    }

    public static NetworkActionResult ResetTcpIp()
    {
        var r = RunProcess("netsh.exe", "int ip reset", 15000);
        return new NetworkActionResult(r.ExitCode == 0, FirstUsefulLine(r.StdErr, r.StdOut), NeedsReboot: r.ExitCode == 0);
    }

    public static async Task<IReadOnlyList<PingNodeResult>> TestConnectionAsync(string? gatewayIp, CancellationToken ct)
    {
        var targets = new List<(string LabelKey, string Ip)>();
        if (!string.IsNullOrWhiteSpace(gatewayIp))
            targets.Add(("net_node_router", gatewayIp));
        targets.Add(("net_node_cf", "1.1.1.1"));
        targets.Add(("net_node_gg", "8.8.8.8"));

        var tasks = targets.Select(t => PingSeriesAsync(t.LabelKey, t.Ip, count: 6, ct)).ToArray();
        return await Task.WhenAll(tasks);
    }

    private static async Task<PingNodeResult> PingSeriesAsync(string labelKey, string ip, int count, CancellationToken ct)
    {
        var times = new List<int>(count);
        using var ping = new Ping();
        for (int i = 0; i < count; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var reply = await ping.SendPingAsync(ip, 1200);
                if (reply.Status == IPStatus.Success)
                    times.Add(Math.Max(1, (int)reply.RoundtripTime));
            }
            catch { }

            if (i + 1 < count)
            {
                try { await Task.Delay(140, ct); } catch { break; }
            }
        }

        int received = times.Count;
        int loss = count > 0 ? (int)Math.Round((count - received) * 100.0 / count) : 100;
        int avg = received > 0 ? (int)Math.Round(times.Average()) : 0;
        int jitter = 0;
        if (times.Count >= 2)
        {
            double diffSum = 0;
            for (int i = 1; i < times.Count; i++)
                diffSum += Math.Abs(times[i] - times[i - 1]);
            jitter = (int)Math.Round(diffSum / (times.Count - 1));
        }

        return new PingNodeResult(labelKey, ip, count, received, avg, jitter, loss);
    }

    private static async Task<int> ProbeUdpDnsAsync(IPAddress serverIp, int timeoutMs, CancellationToken ct)
    {
        // Стандартный DNS-запрос типа A (IN) для example.com
        ushort txId = (ushort)Random.Shared.Next(1, 65535);
        byte[] query =
        [
            (byte)(txId >> 8), (byte)(txId & 0xFF),
            0x01, 0x00, // Standard query, Recursion Desired
            0x00, 0x01, // QDCOUNT = 1
            0x00, 0x00, // ANCOUNT = 0
            0x00, 0x00, // NSCOUNT = 0
            0x00, 0x00, // ARCOUNT = 0
            7, (byte)'e', (byte)'x', (byte)'a', (byte)'m', (byte)'p', (byte)'l', (byte)'e',
            3, (byte)'c', (byte)'o', (byte)'m',
            0x00,
            0x00, 0x01, // QTYPE = A
            0x00, 0x01, // QCLASS = IN
        ];

        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Connect(serverIp, 53);

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linked.CancelAfter(timeoutMs);

            var sw = Stopwatch.StartNew();
            await udp.SendAsync(query, linked.Token);
            var resp = await udp.ReceiveAsync(linked.Token);
            sw.Stop();

            if (resp.Buffer.Length >= 12 &&
                resp.Buffer[0] == query[0] &&
                resp.Buffer[1] == query[1])
            {
                return Math.Max(1, (int)Math.Round(sw.Elapsed.TotalMilliseconds));
            }
        }
        catch { }

        return -1;
    }

    private static bool IsVirtualOrVpn(NetworkInterface ni)
    {
        if (ni.NetworkInterfaceType is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp)
            return true;

        string combined = (ni.Name + " " + ni.Description).ToLowerInvariant();
        foreach (var kw in VirtualKeywords)
        {
            if (combined.Contains(kw, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static (bool IsDhcp, List<string> DnsList) ReadRegistryDns(string adapterGuid)
    {
        var list = new List<string>();
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                $@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{adapterGuid}");
            if (key is null) return (true, list);

            var manual = key.GetValue("NameServer") as string;
            bool isDhcp = string.IsNullOrWhiteSpace(manual);
            string? raw = !isDhcp ? manual : key.GetValue("DhcpNameServer") as string;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                foreach (var part in raw.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (IsValidIpv4(part, out var ip) && !list.Contains(ip, StringComparer.Ordinal))
                        list.Add(ip);
                }
            }
            return (isDhcp, list);
        }
        catch
        {
            return (true, list);
        }
    }

    private static (int ExitCode, string StdOut, string StdErr) RunPowerShell(string script, int timeoutMs)
    {
        string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        return RunProcess("powershell.exe",
            $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}",
            timeoutMs, utf8: true);
    }

    private static (int ExitCode, string StdOut, string StdErr) RunProcess(string file, string args, int timeoutMs, bool utf8 = false)
    {
        try
        {
            var psi = new ProcessStartInfo(file, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            if (utf8)
            {
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
            }

            using var proc = Process.Start(psi);
            if (proc is null) return (-1, "", "Failed to start process.");

            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();

            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return (-2, "", "Operation timed out.");
            }

            return (proc.ExitCode, outTask.GetAwaiter().GetResult(), errTask.GetAwaiter().GetResult());
        }
        catch (Exception ex)
        {
            return (-1, "", ex.Message);
        }
    }

    private static string ExtractPsError(string? stdout, string? stderr)
    {
        if (!string.IsNullOrWhiteSpace(stdout))
        {
            foreach (var raw in stdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var s = raw.Trim();
                if (s.StartsWith("NAKERR:", StringComparison.Ordinal))
                    return s["NAKERR:".Length..].Trim();
            }
        }
        return FirstUsefulLine(stderr, stdout);
    }

    private static string FirstUsefulLine(params string?[] sources)
    {
        foreach (var text in sources)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var s = raw.Trim();
                if (s.Length == 0 || s.StartsWith("#< CLIXML", StringComparison.Ordinal) || s.StartsWith("<Objs ", StringComparison.Ordinal))
                    continue;
                return s;
            }
        }
        return "";
    }
}
