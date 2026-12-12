using System;

namespace desktop_csharp.Core
{
    public enum IastSinkType
    {
        SqlExecution,
        CommandExecution,
        FileRead,
        FileWrite,
        SsrfOutbound,
        ReflectedInput
    }

    public class IastTelemetryEvent
    {
        public string ProbeId { get; set; } = string.Empty;
        public IastSinkType SinkType { get; set; }
        public string SourceFile { get; set; } = string.Empty;
        public int LineNumber { get; set; }
        public string ExecutedPayload { get; set; } = string.Empty;
        public string StackTrace { get; set; } = string.Empty;
        public string RemoteIp { get; set; } = string.Empty;
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    }
}
