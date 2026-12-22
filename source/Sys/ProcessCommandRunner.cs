using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using DnsSwitcher.Core;

namespace DnsSwitcher.Sys
{
    /// <summary>Runs netsh / ipconfig from the Windows system folder with a validated argument list. No shell, no user text.</summary>
    public sealed class ProcessCommandRunner : ICommandRunner
    {
        public int Run(CommandStep step)
        {
            var file = Path.Combine(Environment.SystemDirectory, step.Tool == Tool.Netsh ? "netsh.exe" : "ipconfig.exe");
            var info = new ProcessStartInfo(file, CommandLine.Join(step.Args))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            try
            {
                using (var p = Process.Start(info))
                {
                    // Output is read and thrown away: it can contain adapter names, and only the exit code is shown.
                    p.OutputDataReceived += (s, e) => { };
                    p.ErrorDataReceived += (s, e) => { };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    if (!p.WaitForExit(20000))
                    {
                        try { p.Kill(); } catch (InvalidOperationException) { }
                        return -1;
                    }
                    p.WaitForExit();
                    return p.ExitCode;
                }
            }
            catch (Win32Exception) { return -1; }
        }
    }
}
