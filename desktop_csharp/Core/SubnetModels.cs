using System;
using System.Collections.Generic;

namespace desktop_csharp.Core
{
    public class DiscoveredHost
    {
        public string IpAddress { get; set; } = string.Empty;
        public string Hostname { get; set; } = string.Empty;
        public bool IsAlive { get; set; }
        public long ResponseTimeMs { get; set; }
        public List<int> OpenPorts { get; set; } = new();
        public string OpenPortsString => OpenPorts.Count > 0 ? string.Join(", ", OpenPorts) : "None";
        public Dictionary<int, string> ServiceBanners { get; set; } = new();
        public string PrimaryService => ServiceBanners.Count > 0 ? string.Join("; ", ServiceBanners.Select(kv => $"{kv.Key}: {kv.Value}")) : "Unknown";
    }

    public class SubnetScanConfig
    {
        public string TargetCidr { get; set; } = "192.168.1.0/24";
        public List<int> Ports { get; set; } = new() { 21, 22, 23, 25, 80, 110, 139, 443, 445, 1433, 3306, 3389, 5432, 6379, 8080, 8443 };
        public int MaxConcurrency { get; set; } = 30;
        public int TimeoutMs { get; set; } = 400;
    }

    public class SubnetScanProgress
    {
        public int ScannedHosts { get; set; }
        public int TotalHosts { get; set; }
        public int AliveHosts { get; set; }
        public string CurrentIp { get; set; } = string.Empty;
        public int PercentComplete { get; set; }
    }
}
