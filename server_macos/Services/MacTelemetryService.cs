using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using MacControlServer.Models;

namespace MacControlServer.Services;

public sealed class MacTelemetryService : BackgroundService
{
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";
    private const int HOST_CPU_LOAD_INFO = 3;
    private const int HOST_CPU_LOAD_INFO_COUNT = 4;
    private const int HOST_VM_INFO64 = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct host_cpu_load_info_data_t
    {
        public uint user;
        public uint system;
        public uint idle;
        public uint nice;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct vm_statistics64_data_t
    {
        public uint free_count;
        public uint active_count;
        public uint inactive_count;
        public uint wire_count;
        public ulong zero_fill_count;
        public ulong reactivations;
        public ulong pageins;
        public ulong pageouts;
        public ulong faults;
        public ulong cow_faults;
        public ulong lookups;
        public ulong hits;
        public ulong purges;
        public uint purgeable_count;
        public uint speculative_count;
        public ulong decompressions;
        public ulong compressions;
        public ulong swapins;
        public ulong swapouts;
        public uint compressor_page_count;
        public uint throttled_count;
        public uint external_page_count;
        public uint internal_page_count;
        public ulong total_uncompressed_pages_in_compressor;
    }

    [DllImport(LibSystem)]
    private static extern uint mach_host_self();

    [DllImport(LibSystem)]
    private static extern int host_page_size(uint host, out nuint pageSize);

    [DllImport(LibSystem)]
    private static extern int host_statistics(
        uint host_priv,
        int flavor,
        out host_cpu_load_info_data_t host_info_out,
        ref int host_info_outCnt);

    [DllImport(LibSystem)]
    private static extern int host_statistics64(
        uint host_priv,
        int flavor,
        out vm_statistics64_data_t host_info64_out,
        ref int host_info64_outCnt);

    [DllImport(LibSystem)]
    private static extern int sysctlbyname(
        string name,
        out ulong oldp,
        ref nuint oldlenp,
        IntPtr newp,
        nuint newlen);

    private readonly WebSocketConnectionManager _wsManager;

    private uint _prevUser;
    private uint _prevSystem;
    private uint _prevIdle;
    private uint _prevNice;
    private bool _hasCpuBaseline;

    private long _prevRxBytes;
    private long _prevTxBytes;
    private long _prevNetTimestamp;
    private bool _hasNetBaseline;

    private ulong _cachedTotalRamBytes;

    public MacTelemetryService(WebSocketConnectionManager wsManager)
    {
        _wsManager = wsManager;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1000));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (!_wsManager.HasConnectedClients)
            {
                _hasCpuBaseline = false;
                _hasNetBaseline = false;
                continue;
            }

            TelemetryMessage snapshot = CollectTelemetry();
            await _wsManager.BroadcastAsync(snapshot, stoppingToken);
        }
    }

    private TelemetryMessage CollectTelemetry()
    {
        double cpu = OperatingSystem.IsMacOS() ? SampleMacCpuPercent() : 0.0;
        var (ramUsed, ramTotal, ramPct) = OperatingSystem.IsMacOS() ? SampleMacMemory() : (0.0, 0.0, 0.0);
        var (downKbps, upKbps) = SampleNetworkKbps();

        return new TelemetryMessage
        {
            CpuPercent = Math.Round(cpu, 1),
            RamUsedGb = Math.Round(ramUsed, 2),
            RamTotalGb = Math.Round(ramTotal, 2),
            RamPercent = Math.Round(ramPct, 1),
            NetDownKbps = Math.Round(downKbps, 1),
            NetUpKbps = Math.Round(upKbps, 1)
        };
    }

    private double SampleMacCpuPercent()
    {
        try
        {
            uint host = mach_host_self();
            int count = HOST_CPU_LOAD_INFO_COUNT;
            int kr = host_statistics(host, HOST_CPU_LOAD_INFO, out host_cpu_load_info_data_t cpuInfo, ref count);
            if (kr != 0)
            {
                return 0.0;
            }

            if (!_hasCpuBaseline)
            {
                _prevUser = cpuInfo.user;
                _prevSystem = cpuInfo.system;
                _prevIdle = cpuInfo.idle;
                _prevNice = cpuInfo.nice;
                _hasCpuBaseline = true;
                return 0.0;
            }

            ulong userDiff = cpuInfo.user - _prevUser;
            ulong sysDiff = cpuInfo.system - _prevSystem;
            ulong idleDiff = cpuInfo.idle - _prevIdle;
            ulong niceDiff = cpuInfo.nice - _prevNice;

            _prevUser = cpuInfo.user;
            _prevSystem = cpuInfo.system;
            _prevIdle = cpuInfo.idle;
            _prevNice = cpuInfo.nice;

            ulong totalTicks = userDiff + sysDiff + idleDiff + niceDiff;
            if (totalTicks == 0)
            {
                return 0.0;
            }

            double used = (double)(userDiff + sysDiff + niceDiff) / totalTicks * 100.0;
            return Math.Clamp(used, 0.0, 100.0);
        }
        catch
        {
            return 0.0;
        }
    }

    private (double UsedGb, double TotalGb, double Percent) SampleMacMemory()
    {
        try
        {
            if (_cachedTotalRamBytes == 0)
            {
                nuint size = (nuint)sizeof(ulong);
                if (sysctlbyname("hw.memsize", out ulong memSize, ref size, IntPtr.Zero, 0) == 0 && memSize > 0)
                {
                    _cachedTotalRamBytes = memSize;
                }
            }

            if (_cachedTotalRamBytes == 0)
            {
                return (0.0, 0.0, 0.0);
            }

            uint host = mach_host_self();
            if (host_page_size(host, out nuint pageSize) != 0 || pageSize == 0)
            {
                pageSize = (nuint)Environment.SystemPageSize;
            }

            int count = Marshal.SizeOf<vm_statistics64_data_t>() / sizeof(int);
            if (host_statistics64(host, HOST_VM_INFO64, out vm_statistics64_data_t vm, ref count) != 0)
            {
                return (0.0, 0.0, 0.0);
            }

            ulong usedPages = (ulong)vm.active_count + vm.wire_count + vm.compressor_page_count;
            ulong usedBytes = Math.Min(_cachedTotalRamBytes, usedPages * (ulong)pageSize);

            const double bytesPerGiB = 1024.0 * 1024.0 * 1024.0;
            double totalGb = _cachedTotalRamBytes / bytesPerGiB;
            double usedGb = usedBytes / bytesPerGiB;
            double pct = (double)usedBytes / _cachedTotalRamBytes * 100.0;

            return (usedGb, totalGb, Math.Clamp(pct, 0.0, 100.0));
        }
        catch
        {
            return (0.0, 0.0, 0.0);
        }
    }

    private (double DownKbps, double UpKbps) SampleNetworkKbps()
    {
        long totalRx = 0;
        long totalTx = 0;

        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
                {
                    continue;
                }

                if (nic.Name.StartsWith("utun", StringComparison.OrdinalIgnoreCase) ||
                    nic.Name.StartsWith("awdl", StringComparison.OrdinalIgnoreCase) ||
                    nic.Name.StartsWith("llw", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                IPInterfaceStatistics stats = nic.GetIPStatistics();
                totalRx += stats.BytesReceived;
                totalTx += stats.BytesSent;
            }
        }
        catch
        {
            return (0.0, 0.0);
        }

        long nowTicks = Stopwatch.GetTimestamp();
        if (!_hasNetBaseline)
        {
            _prevRxBytes = totalRx;
            _prevTxBytes = totalTx;
            _prevNetTimestamp = nowTicks;
            _hasNetBaseline = true;
            return (0.0, 0.0);
        }

        double elapsedSeconds = (double)(nowTicks - _prevNetTimestamp) / Stopwatch.Frequency;
        long rxDiff = Math.Max(0L, totalRx - _prevRxBytes);
        long txDiff = Math.Max(0L, totalTx - _prevTxBytes);

        _prevRxBytes = totalRx;
        _prevTxBytes = totalTx;
        _prevNetTimestamp = nowTicks;

        if (elapsedSeconds <= 0.001)
        {
            return (0.0, 0.0);
        }

        return (rxDiff / 1024.0 / elapsedSeconds, txDiff / 1024.0 / elapsedSeconds);
    }
}
