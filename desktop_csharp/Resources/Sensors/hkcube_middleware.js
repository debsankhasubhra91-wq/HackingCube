/**
 * HackingCube 4.0 — AcuSensor / IAST Node.js Express Middleware
 * 
 * Usage:
 * const hkcubeSensor = require('./hkcube_middleware');
 * app.use(hkcubeSensor);
 */

const http = require('http');

module.exports = function hkcubeMiddleware(req, res, next) {
    const probeId = req.headers['x-hackingcube-probe'] || req.headers['x-hkcube-probe'];

    if (probeId) {
        req.hkcubeProbeId = probeId;
        req.recordSink = function(sinkType, executedPayload) {
            const err = new Error();
            const stackLines = (err.stack || '').split('\n');
            const callerLine = stackLines[2] || '';
            
            // Extract file and line
            const match = callerLine.match(/\((.*?):(\d+):(\d+)\)/) || callerLine.match(/at (.*?):(\d+):(\d+)/);
            const sourceFile = match ? match[1] : 'unknown';
            const lineNumber = match ? parseInt(match[2], 10) : 0;

            const postData = JSON.stringify({
                ProbeId: probeId,
                SinkType: sinkType,
                SourceFile: sourceFile,
                LineNumber: lineNumber,
                ExecutedPayload: String(executedPayload).substring(0, 1000),
                StackTrace: stackLines.slice(2, 5).join('\n')
            });

            const options = {
                hostname: '127.0.0.1',
                port: 8088,
                path: '/iast/telemetry',
                method: 'POST',
                headers: {
                    'Content-Type': 'application/json',
                    'Content-Length': Buffer.byteLength(postData)
                },
                timeout: 500
            };

            const reportReq = http.request(options);
            reportReq.on('error', () => {});
            reportReq.write(postData);
            reportReq.end();
        };
    }

    next();
};
