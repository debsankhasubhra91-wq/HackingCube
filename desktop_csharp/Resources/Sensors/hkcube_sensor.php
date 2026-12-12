<?php
/**
 * HackingCube 4.0 — AcuSensor / IAST PHP Telemetry Agent
 * 
 * Usage: Include this file at the top of your index.php or config.php:
 * require_once __DIR__ . '/hkcube_sensor.php';
 * 
 * It hooks into PHP execution to capture database queries and system calls
 * when HackingCube sends test probes, reporting exact source code lines back to HackingCube.
 */

if (!defined('HKCUBE_TELEMETRY_URL')) {
    define('HKCUBE_TELEMETRY_URL', 'http://127.0.0.1:8088/iast/telemetry');
}

function hkcube_record_sink($sinkType, $executedPayload) {
    // Check for HackingCube probe header
    $probeId = $_SERVER['HTTP_X_HACKINGCUBE_PROBE'] ?? '';
    
    // Also check query string or payload markers
    if (empty($probeId)) {
        if (preg_match('/HKCUBE[a-f0-9]{16,}/i', $executedPayload, $matches)) {
            $probeId = $matches[0];
        }
    }

    if (empty($probeId) && empty($_SERVER['HTTP_X_HACKINGCUBE_ACTIVE'])) {
        return; // Not an audit request
    }

    $backtrace = debug_backtrace(DEBUG_BACKTRACE_IGNORE_ARGS, 5);
    $caller = $backtrace[1] ?? ['file' => 'unknown', 'line' => 0];

    $payload = [
        'ProbeId' => $probeId ?: 'PROBE_' . substr(md5($executedPayload), 0, 8),
        'SinkType' => $sinkType,
        'SourceFile' => $caller['file'] ?? '',
        'LineNumber' => (int)($caller['line'] ?? 0),
        'ExecutedPayload' => substr($executedPayload, 0, 1000),
        'StackTrace' => json_encode(array_slice($backtrace, 1, 3))
    ];

    // Asynchronous or fast timeout post to local HackingCube listener
    $opts = [
        'http' => [
            'method'  => 'POST',
            'header'  => "Content-Type: application/json\r\n",
            'content' => json_encode($payload),
            'timeout' => 0.5
        ]
    ];
    $context = stream_context_create($opts);
    @file_get_contents(HKCUBE_TELEMETRY_URL, false, $context);
}

// Hook PDO query execution if PDO exists
if (class_exists('PDO', false)) {
    // Monitored via custom wrapper or explicit function call
}
