using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using PcControlServer.Models;

namespace PcControlServer.Services;

public sealed class TelemetryService : BackgroundService
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;

        public ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    private readonly WebSocketConnectionManager _wsManager;

    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasCpuBaseline;

    private long _prevRxBytes;
    private long _prevTxBytes;
    private long _prevNetTimestamp;
    private bool _hasNetBaseline;

    public TelemetryService(WebSocketConnectionManager wsManager)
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
        double cpuPercent = SampleCpuPercent();
        var (ramUsedGb, ramTotalGb, ramPercent) = SampleMemory();
        var (netDownKbps, netUpKbps) = SampleNetworkKbps();

        return new TelemetryMessage
        {
            CpuPercent = Math.Round(cpuPercent, 1),
            RamUsedGb = Math.Round(ramUsedGb, 2),
            RamTotalGb = Math.Round(ramTotalGb, 2),
            RamPercent = Math.Round(ramPercent, 1),
            NetDownKbps = Math.Round(netDownKbps, 1),
            NetUpKbps = Math.Round(netUpKbps, 1)
        };
    }

    private double SampleCpuPercent()
    {
        if (!GetSystemTimes(out FILETIME idleFt, out FILETIME kernelFt, out FILETIME userFt))
        {
            return 0.0;
        }

        ulong idle = idleFt.ToUInt64();
        ulong kernel = kernelFt.ToUInt64();
        ulong user = userFt.ToUInt64();

        if (!_hasCpuBaseline)
        {
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasCpuBaseline = true;
            return 0.0;
        }

        ulong idleDiff = idle - _prevIdle;
        ulong kernelDiff = kernel - _prevKernel;
        ulong userDiff = user - _prevUser;

        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        ulong totalSys = kernelDiff + userDiff;
        if (totalSys == 0 || idleDiff >= totalSys)
        {
            return 0.0;
        }

        double busy = (double)(totalSys - idleDiff) / totalSys * 100.0;
        return Math.Clamp(busy, 0.0, 100.0);
    }

    private static (double UsedGb, double TotalGb, double Percent) SampleMemory()
    {
        var mem = new MEMORYSTATUSEX
        {
            dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>()
        };

        if (!GlobalMemoryStatusEx(ref mem) || mem.ullTotalPhys == 0)
        {
            return (0.0, 0.0, 0.0);
        }

        const double bytesPerGiB = 1024.0 * 1024.0 * 1024.0;
        ulong usedBytes = mem.ullTotalPhys > mem.ullAvailPhys
            ? mem.ullTotalPhys - mem.ullAvailPhys
            : 0UL;

        double totalGb = mem.ullTotalPhys / bytesPerGiB;
        double usedGb = usedBytes / bytesPerGiB;
        double percent = (double)usedBytes / mem.ullTotalPhys * 100.0;

        return (usedGb, totalGb, Math.Clamp(percent, 0.0, 100.0));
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

        double downKbps = rxDiff / 1024.0 / elapsedSeconds;
        double upKbps = txDiff / 1024.0 / elapsedSeconds;
        return (downKbps, upKbps);
    }
}
