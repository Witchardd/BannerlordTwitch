using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using BannerlordTwitch.Util;

namespace BLTOverlay
{
    public static class DashboardTunnelService
    {
        private const string LocalDashboardUrl = "http://localhost:8087";
        private static readonly Regex TryCloudflareUrlRegex = new Regex(
            @"https://[a-zA-Z0-9-]+\.trycloudflare\.com",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly object Sync = new object();
        private static Process process;
        private static string publicUrl;
        private static string lastError;

        public static string PublicUrl
        {
            get
            {
                lock (Sync)
                {
                    return IsProcessRunningLocked() ? publicUrl : null;
                }
            }
        }

        public static string LastError
        {
            get
            {
                lock (Sync)
                {
                    return lastError;
                }
            }
        }

        public static bool IsStarting
        {
            get
            {
                lock (Sync)
                {
                    return IsProcessRunningLocked() && string.IsNullOrWhiteSpace(publicUrl);
                }
            }
        }

        public static void EnsureStarted(string executablePath = null)
        {
            lock (Sync)
            {
                if (IsProcessRunningLocked())
                {
                    return;
                }

                publicUrl = null;
                lastError = null;
                var resolvedExecutable = ResolveExecutablePath(executablePath);

                try
                {
                    var startInfo = new ProcessStartInfo
                    {
                        FileName = resolvedExecutable,
                        Arguments = $"tunnel --url {LocalDashboardUrl} --no-autoupdate",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };

                    process = new Process
                    {
                        StartInfo = startInfo,
                        EnableRaisingEvents = true
                    };
                    process.OutputDataReceived += (_, args) => CaptureLine(args.Data);
                    process.ErrorDataReceived += (_, args) => CaptureLine(args.Data);
                    process.Exited += (_, __) => OnProcessExited();

                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    Log.LogFeedSystem("[Dashboard] Public tunnel starting...");
                }
                catch (Exception ex)
                {
                    process?.Dispose();
                    process = null;
                    lastError = ex.Message;
                    Log.Info($"[Dashboard] Public tunnel could not start: {ex.Message}");
                }
            }
        }

        public static void Stop()
        {
            lock (Sync)
            {
                try
                {
                    if (IsProcessRunningLocked())
                    {
                        process.Kill();
                    }
                }
                catch (Exception ex)
                {
                    Log.Trace($"[Dashboard] Tunnel stop ignored exception: {ex.Message}");
                }
                finally
                {
                    process?.Dispose();
                    process = null;
                    publicUrl = null;
                }
            }
        }

        private static string ResolveExecutablePath(string executablePath)
        {
            if (!string.IsNullOrWhiteSpace(executablePath))
            {
                return executablePath.Trim();
            }

            var candidates = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "cloudflared", "cloudflared.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "cloudflared", "cloudflared.exe"),
                "cloudflared.exe",
                "cloudflared"
            };

            foreach (var candidate in candidates)
            {
                if (!candidate.Contains("\\") || File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return "cloudflared.exe";
        }

        private static void CaptureLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return;
            }

            Log.Trace("[DashboardTunnel] " + line);

            var match = TryCloudflareUrlRegex.Match(line);
            if (!match.Success)
            {
                return;
            }

            lock (Sync)
            {
                if (publicUrl == match.Value)
                {
                    return;
                }

                publicUrl = match.Value;
                lastError = null;
            }

            Log.LogFeedSystem("[Dashboard] Public dashboard link ready: " + match.Value + "/dashboard.html");
        }

        private static void OnProcessExited()
        {
            lock (Sync)
            {
                if (string.IsNullOrWhiteSpace(publicUrl))
                {
                    lastError = "Tunnel process exited before creating a public URL.";
                }

                process?.Dispose();
                process = null;
                publicUrl = null;
            }

            Log.Info("[Dashboard] Public tunnel stopped.");
        }

        private static bool IsProcessRunningLocked()
        {
            try
            {
                return process != null && !process.HasExited;
            }
            catch
            {
                return false;
            }
        }
    }
}
