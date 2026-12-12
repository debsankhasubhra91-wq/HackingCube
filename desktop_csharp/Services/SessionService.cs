using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using desktop_csharp.Core;

namespace desktop_csharp.Services
{
    public class SessionData
    {
        public string TargetUrl { get; set; } = string.Empty;
        public DateTime SavedAt { get; set; } = DateTime.Now;
        public string AppVersion { get; set; } = "5.0";
        public List<VulnerabilityReport> Findings { get; set; } = new();
        public List<string> DiscoveredUrls { get; set; } = new();
        public string DetectedWebServer { get; set; } = string.Empty;
        public string DetectedFramework { get; set; } = string.Empty;
        public int TotalRequestsSent { get; set; }
    }

    public static class SessionService
    {
        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public static void Save(SessionData data, string filePath)
        {
            string json = JsonSerializer.Serialize(data, JsonOpts);
            File.WriteAllText(filePath, json);
        }

        public static SessionData? Load(string filePath)
        {
            if (!File.Exists(filePath)) return null;
            string json = File.ReadAllText(filePath);
            return JsonSerializer.Deserialize<SessionData>(json, JsonOpts);
        }
    }
}
