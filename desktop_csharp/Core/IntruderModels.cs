using System;
using System.Collections.Generic;

namespace desktop_csharp.Core
{
    public enum IntruderAttackType
    {
        Sniper,
        BatteringRam,
        Pitchfork,
        ClusterBomb
    }

    public class IntruderConfig
    {
        public string Url { get; set; } = string.Empty;
        public string Method { get; set; } = "GET";
        public string Headers { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public IntruderAttackType AttackType { get; set; } = IntruderAttackType.Sniper;
        public PayloadEncoding Encoding { get; set; } = PayloadEncoding.None;
        public List<string> PayloadList1 { get; set; } = new();
        public List<string> PayloadList2 { get; set; } = new();
        public int MaxConcurrency { get; set; } = 10;
        public int DelayMs { get; set; } = 0;
        public int TimeoutMs { get; set; } = 8000;
    }

    public class IntruderResult
    {
        public int RequestId { get; set; }
        public string Position { get; set; } = string.Empty;
        public string Payload { get; set; } = string.Empty;
        public int StatusCode { get; set; }
        public string StatusReason { get; set; } = string.Empty;
        public long ResponseLength { get; set; }
        public long ResponseTimeMs { get; set; }
        public bool IsError { get; set; }
        public string ErrorMessage { get; set; } = string.Empty;
        public string ResponseHeaders { get; set; } = string.Empty;
        public string ResponseSnippet { get; set; } = string.Empty;
    }

    public class IntruderProgress
    {
        public int Completed { get; set; }
        public int Total { get; set; }
        public int SuccessCount { get; set; }
        public int ErrorCount { get; set; }
        public double RequestsPerSecond { get; set; }
    }

    public enum PayloadEncoding
    {
        None,
        UrlEncode,
        Base64,
        HtmlEntity
    }
}
