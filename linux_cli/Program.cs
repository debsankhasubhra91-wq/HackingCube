using System;
using System.Threading.Tasks;
using desktop_csharp.Services;

namespace desktop_csharp.LinuxCli
{
    internal static class Program
    {
        private static async Task<int> Main(string[] args)
        {
            var effectiveArgs = args.Length == 0 ? new[] { "--help" } : args;
            return await CliScanRunner.RunAsync(effectiveArgs);
        }
    }
}
