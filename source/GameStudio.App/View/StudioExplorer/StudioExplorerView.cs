using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia.Controls;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.App
{
    /// <summary>Hosts Studio Explorer and connects its document requests to the native catalogue.</summary>
    internal static class StudioExplorerView
    {
        public static async Task ShowAsync(Control owner, string root, ProjectSessionView? project, AgentDefinitionDto? agent)
        {
            ArgumentNullException.ThrowIfNull(owner);
            ArgumentException.ThrowIfNullOrWhiteSpace(root);

            using var overlay = ReadOnlyDetailsView.Begin(owner, "GS - Studio Explorer", "StudioExplorer",
                fullPage: true, logoKey: StudioBranding.ExplorerLogoKey);

            if (overlay == null)
                return;

            var area = new Grid();

            var status = new TextBlock
            {
                Text = "Reading the workspace…", TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };

            area.Children.Add(status);
            await overlay.PresentAsync("", area, scrollInformation: false);
            BrowserView? browser = null;

            try
            {
                var engine = project is { Closing: false, Files.State.HasProject: true }
                    ? project.Files.Engine
                    : null;

                var name = engine == null
                    ? null
                    : project?.Name;

                var snapshot = Task.Run(() =>
                {
                    Func<Task<byte[]>>? readActive = engine == null
                        ? null
                        : () => engine.Session.ReadSavedHtmlAsync();

                    var catalog = new ExplorerCatalog(root, name, readActive);

                    return (Page: Snapshot(catalog, agent), Catalog: catalog);
                });

                var page = await snapshot.WaitAsync(TimeSpan.FromSeconds(30));
                if (overlay.IsClosed)
                    return;

                status.Text = "Opening Studio Explorer…";
                browser = new BrowserView("studio-explorer");
                area.Children.Add(browser);
                await browser.WhenInitialized.WaitAsync(TimeSpan.FromSeconds(20));

                if (!overlay.IsClosed)
                    await browser.OpenStudioExplorerAsync(page.Page, page.Catalog);
            }
            catch (Exception error)
            {
                if (!overlay.IsClosed)
                {
                    if (browser != null)
                        area.Children.Remove(browser);
                    status.Text = "Could not open Studio Explorer. " + error.Message;
                }
            }
            finally
            {
                await overlay.Completion;
                browser?.CloseBrowser();
            }
        }

        private static byte[] Snapshot(ExplorerCatalog catalog, AgentDefinitionDto? agent)
        {
            ArgumentNullException.ThrowIfNull(catalog);

            using var stream = typeof(StudioExplorerView).Assembly.GetManifestResourceStream("GameStudio.StudioExplorer.html")
                ?? throw new InvalidOperationException("Studio Explorer is missing.");

            using var reader = new StreamReader(stream);
            var page = reader.ReadToEnd();
            var start = page.IndexOf("<style>", StringComparison.Ordinal);
            var end = page.IndexOf("</style>", StringComparison.Ordinal);
            if (start < 0 || end <= start)
                throw new InvalidDataException("Studio Explorer styles are missing.");

            page = page[..start] + StudioTheme.Css(page[start..end]) + page[end..];

            page = page.Replace("connect-src 'none'", "connect-src 'self'", StringComparison.Ordinal);

            var data = JsonSerializer.Serialize(new
            {
                entries = catalog.Entries,
                graphite = StudioTheme.UsesDefaultPalette,
                format = AgentDiffFormats.Resolve(agent?.DiffFormat
                    ?? AgentDiffFormatEnum.Default)
            });

            return Encoding.UTF8.GetBytes(page.Replace("/* HOST_SNAPSHOT */null", data, StringComparison.Ordinal));
        }

        public static async Task NavigateAsync(CoreWebView2 core, byte[] page, ExplorerCatalog catalog)
        {
            ArgumentNullException.ThrowIfNull(core);
            ArgumentNullException.ThrowIfNull(page);
            ArgumentNullException.ThrowIfNull(catalog);

            var address = "https://explorer-" + Guid.NewGuid().ToString("N") + ".invalid/";
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.NavigationStarting += (_, args) => args.Cancel = args.Uri != address;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);

            core.WebResourceRequested += async (_, args) =>
            {
                var prefix = address + "item/";
                if (args.Request.Method == "GET" && args.Request.Uri.StartsWith(prefix, StringComparison.Ordinal)
                    && catalog.Read(args.Request.Uri[prefix.Length..]) is { } read)
                {
                    var deferral = args.GetDeferral();

                    try
                    {
                        var bytes = await read.WaitAsync(TimeSpan.FromSeconds(20));

                        args.Response = core.Environment.CreateWebResourceResponse(new MemoryStream(bytes, false), 200, "OK",
                            "Content-Type: application/octet-stream; charset=binary\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
                    }
                    catch (Exception error) when (error is COMException || BrowserView.IsClosedController(error))
                    {
                        // The Explorer window can close while a file is being read.
                    }
                    catch (Exception)
                    {
                        try
                        {
                            args.Response = core.Environment.CreateWebResourceResponse(null, 404, "Unavailable", "Cache-Control: no-store");
                        }
                        catch (Exception error) when (error is COMException || BrowserView.IsClosedController(error))
                        {
                            // The controller has already closed.
                        }
                    }
                    finally
                    {
                        try { deferral.Dispose(); }
                        catch (Exception error) when (error is COMException || BrowserView.IsClosedController(error))
                        {
                            // A closed controller cannot receive the completion.
                        }
                    }

                    return;
                }

                var allowed = args.Request.Uri == address && args.Request.Method == "GET";

                var body = allowed
                    ? page
                    : Array.Empty<byte>();

                args.Response = core.Environment.CreateWebResourceResponse(
                    new MemoryStream(body, false),
                    allowed
                        ? 200
                        : 403,
                    allowed
                        ? "OK"
                        : "Forbidden",
                    "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\n" +
                    "Content-Security-Policy: default-src 'none'; script-src 'unsafe-inline' blob:; style-src 'unsafe-inline'; img-src data: blob:; media-src data: blob:; font-src data:; connect-src 'self'; worker-src blob:; frame-src 'self'; base-uri 'none'");
            };

            var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs args)
            {
                if (args.IsSuccess)
                    loaded.TrySetResult(true);
                else
                    loaded.TrySetException(new IOException("Navigation failed. " + args.WebErrorStatus));
            }

            core.NavigationCompleted += Completed;

            try
            {
                core.Navigate(address);
                await loaded.Task.WaitAsync(TimeSpan.FromSeconds(15));
            }
            finally
            {
                core.NavigationCompleted -= Completed;
            }
        }
    }
}
