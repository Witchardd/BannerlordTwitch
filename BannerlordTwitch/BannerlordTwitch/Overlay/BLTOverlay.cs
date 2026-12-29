using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Principal;
using BannerlordTwitch.Util;
using Microsoft.AspNet.SignalR;
using Microsoft.Owin.Cors;
using Microsoft.Owin.Hosting;
using Microsoft.Owin.Logging;
using Microsoft.Owin.StaticFiles;
using Owin;
using TaleWorlds.Library;

namespace BLTOverlay
{
    public static class BLTOverlay
    {
        private static readonly object Sync = new object();
        private static IDisposable overlayHost;
        private static bool overlayStarting;
        private static readonly string OverlayInstance = Guid.NewGuid().ToString("N");

        private static string WebRoot => Path.Combine(
            Path.GetDirectoryName(typeof(BLTOverlay).Assembly.Location) ?? ".",
            "..", "..", "web");

        private const int Port = 8087;

        public static string UrlRoot => $"http://{Dns.GetHostName()}:{Port}";
        private static string UrlBinding => $"http://*:{Port}/";

        private const string JSExtension =
#if DEBUG
                "js"
#else
                "min.js"
#endif
            ;

        public static void Start()
        {
            lock (Sync)
            {
                if (overlayHost != null || overlayStarting)
                {
                    return;
                }

                overlayStarting = true;
            }

            IDisposable startedHost = null;
            string indexTemplate = File.ReadAllText(Path.Combine(WebRoot, "index-template.html"));

            ConsoleFeedHub.Register();

            overlayProviders.Sort((l, r) => l.order.CompareTo(r.order));

            indexTemplate = indexTemplate.Replace("$custom_styles$",
                string.Join("\n", overlayProviders
                    .Where(o => !string.IsNullOrWhiteSpace(o.css))
                    .Select(o => $"<style type=\"text/css\">\n{o.css}\n</style>")));
            indexTemplate = indexTemplate.Replace("$custom_body$",
                string.Join("\n", overlayProviders
                    .Where(o => !string.IsNullOrWhiteSpace(o.body))
                    .Select(o => o.body)));
            indexTemplate = indexTemplate.Replace("$custom_scripts$",
                string.Join("\n", overlayProviders
                    .Where(o => !string.IsNullOrWhiteSpace(o.script))
                    .Select(o => $"<script type=\"text/javascript\">\n{o.script}\n</script>")));

            indexTemplate = indexTemplate.Replace("$url_root$", UrlRoot);
            indexTemplate = indexTemplate.Replace("$min_js$", JSExtension);
            indexTemplate = indexTemplate.Replace("$version$", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            indexTemplate = indexTemplate.Replace("$overlay_instance$", OverlayInstance);

            File.WriteAllText(Path.Combine(WebRoot, "index.html"), indexTemplate);

            try
            {
                var httpListener = new HttpListener();
                httpListener.Prefixes.Add(UrlBinding);
                httpListener.Start();
                httpListener.Stop();
            }
            catch (HttpListenerException)
            {
                lock (Sync)
                {
                    overlayStarting = false;
                }

                OpenPort();
                return;
            }

            GlobalHost.Configuration.ConnectionTimeout = TimeSpan.FromDays(1);
            GlobalHost.Configuration.DisconnectTimeout = TimeSpan.FromDays(1);

            try
            {
                startedHost = WebApp.Start(UrlBinding, app =>
                {
                    app.SetLoggerFactory(new LoggerFactory());
                    app.UseCors(CorsOptions.AllowAll);
                    app.MapSignalR();
                    var physicalFileSystem = new PhysicalFileSystemEx(WebRoot);
                    var options = new FileServerOptions
                    {
                        EnableDefaultFiles = true,
                        FileSystem = physicalFileSystem,
                        StaticFileOptions = { FileSystem = physicalFileSystem, ServeUnknownFileTypes = true },
                        DefaultFilesOptions = { DefaultFileNames = new[] { "index.html" } }
                    };
                    app.UseStaticFiles();
                    app.UseFileServer(options);
                });
            }
            finally
            {
                lock (Sync)
                {
                    if (startedHost != null)
                    {
                        overlayHost = startedHost;
                    }

                    overlayStarting = false;
                }
            }

            // Process.Start(UrlRoot);
        }

        public static void Stop()
        {
            IDisposable host;
            lock (Sync)
            {
                host = overlayHost;
                overlayHost = null;
                overlayStarting = false;
            }

            try
            {
                DashboardTunnelService.Stop();
                host?.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }
            catch (HttpListenerException)
            {
            }
            catch (Exception ex)
            {
                Log.Trace($"[Overlay] Stop ignored exception: {ex.Message}");
            }
        }

        private static void OpenPort()
        {
            InformationManager.ShowInquiry(
                new("{=fmjzDasd}BLT Overlay".Translate(),
                    "{=Kgi2isWy}For the BLT Overlay Browser Source to work it needs to reserve port {Port}, and allow it via the Windows Firewall. This requires administrator privileges, which will be requested after you press Ok. If successful, you won't see this popup again.".Translate(("Port", Port)),
                    true, false, "{=yXwMSbr4}Okay".Translate(), null,
                    () =>
                    {
                        // To remove them again:

                        // netsh http delete urlacl url={UrlBinding}
                        // netsh advfirewall firewall delete rule name=BLTOverlay

                        // netsh http delete urlacl url=http://*:8087/ & netsh advfirewall firewall delete rule name=BLTOverlay

                        try
                        {
                            // Get the translated version of the "everyone" user account
                            var sid = new SecurityIdentifier(WellKnownSidType.WorldSid, null);
                            string everyone = sid?.Translate(typeof(NTAccount))?.Value ?? "everyone";

                            string aclCmd = $"netsh http add urlacl url={UrlBinding} user=\"{everyone}\"";
                            Log.Info($"Adding Url ACL with command {aclCmd}");
                            string firewallCmd = $"netsh advfirewall firewall add rule name=BLTOverlay dir=in action=allow protocol=TCP localport={Port}";
                            Log.Info($"Adding firewall rule with command {firewallCmd}");

                            var proc = Process.Start(new ProcessStartInfo("cmd.exe")
                            {
                                Arguments =
                                    "/c " +
                                    aclCmd +
                                    " & " +
                                    firewallCmd,
                                UseShellExecute = true,
                                Verb = "runas"
                            });
                            proc?.WaitForExit(5000);
                            InformationManager.ShowInquiry(
                                new("{=fmjzDasd}BLT Overlay".Translate(),
                                    "{=6ucf05tp}Configuration Successful! You can now access the overlay at {UrlRoot}. You can find this link again on the Authorize tab in the BLT Configure window."
                                        .Translate(("UrlRoot", UrlRoot)),
                                    true, false, "Okay", null,
                                    Start, () => { }), true);
                        }
                        catch (Exception e)
                        {
                            InformationManager.ShowInquiry(
                                new("{=fmjzDasd}BLT Overlay".Translate(),
                                    "{=usADfORe}Configuration FAILED:\n  \"{e.Message}\"\nYou may not be able to access the overlay.\nReport this problem in the discord."
                                        .Translate(("e.Message", e.Message)),
                                    true, false, "Okay", null,
                                    () => { }, () => { }), true);
                            Log.Exception($"{nameof(BLTOverlay)}.{nameof(OpenPort)}", e, noRethrow: true);
                        }
                    }, () => { }), true);
        }

        private class OverlayProvider
        {
            public string id;
            public int order;
            public string css;
            public string body;
            public string script;
        }

        private static readonly List<OverlayProvider> overlayProviders = new();

        public static void Register(string id, int order, string css, string body, string script)
        {
            lock (Sync)
            {
                overlayProviders.RemoveAll(o => string.Equals(o.id, id, StringComparison.OrdinalIgnoreCase));
                overlayProviders.Add(new()
                {
                    id = id,
                    order = order,
                    css = css,
                    body = body,
                    script = script,
                });
            }
        }
    }
}
