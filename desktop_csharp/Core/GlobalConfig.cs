using System.Collections.Generic;

namespace desktop_csharp.Core
{
    public static class GlobalConfig
    {
        public static string? CustomWordlistPath { get; set; }
        public static int MaxConcurrentRequests { get; set; } = 25;
        public static int RequestDelayMs { get; set; } = 0;
        public static string GlobalHeaders { get; set; } = string.Empty;
        public static string GlobalCookies { get; set; } = string.Empty;

        public static Dictionary<string, string> GetParsedHeaders()
        {
            var headers = new Dictionary<string, string>();
            if (!string.IsNullOrWhiteSpace(GlobalHeaders))
            {
                var lines = GlobalHeaders.Split(new[] { '\r', '\n' }, System.StringSplitOptions.RemoveEmptyEntries);
                foreach (var line in lines)
                {
                    var idx = line.IndexOf(':');
                    if (idx > 0)
                    {
                        var key = line.Substring(0, idx).Trim();
                        var val = line.Substring(idx + 1).Trim();
                        headers[key] = val;
                    }
                }
            }
            return headers;
        }
    }
}
