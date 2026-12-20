using System;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using GameStudio.App;
using Microsoft.Web.WebView2.Core;

namespace GameStudio.Gallery
{
    /// <summary>Builds browser examples for the developer Gallery.</summary>
    internal static class BrowserExamples
    {
        public static string Source(string name)
            => name switch
        {
            "Click Send" => nameof(SendReminderView),
            "Uploading" => nameof(UploadProgressView),
            "Loading preview" => nameof(ResourcePreviewProgressView),
            _ => nameof(PostNoticeView)
        };

        public static Control Backdrop()
        {
            var page = new StackPanel { Spacing = 18 };
            page.Children.Add(new TextBlock { Text = "Atlas    /    Harbour lighting", FontWeight = FontWeight.SemiBold, Foreground = Brushes.Black });
            page.Children.Add(new TextBlock { Text = ControlExamples.Brief, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.SlateGray });
            page.Children.Add(new TextBlock { Text = ControlExamples.Story, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Black });

            return new Border { Padding = new Thickness(24), Background = Brushes.WhiteSmoke, Child = page };
        }

        public static Control Create(string name)
        {
            var host = new Grid();
            var warning = new PostNoticeView();

            Popup popup = name switch
            {
                "Click Send" => new SendReminderView(),
                "Uploading" => new UploadProgressView(),
                "Loading preview" => new ResourcePreviewProgressView(),
                _ => new Popup { Child = warning, Placement = PlacementMode.BottomEdgeAlignedLeft }
            };

            if (popup is UploadProgressView progress)
                progress.SetStatus("Attaching the project and snap…");
            if (popup.Child == warning)
                warning.Show(ControlExamples.Problem);
            host.Children.Add(Backdrop());
            if (Program.Headless)
            {
                var child = popup.Child!;
                popup.Child = null;

                child.VerticalAlignment = popup is SendReminderView || child == warning
                    ? VerticalAlignment.Bottom
                    : VerticalAlignment.Center;

                if (popup is ResourcePreviewProgressView)
                    child.HorizontalAlignment = HorizontalAlignment.Center;
                if (child == warning)
                    child.Margin = new Thickness(8);
                host.Children.Add(child);

                return host;
            }

            var browser = new BrowserView("Gallery");
            host.Children.Add(browser);
            host.Children.Add(popup);

            host.Loaded += async (_, _) =>
            {
                try
                {
                    await browser.WhenInitialized.WaitAsync(TimeSpan.FromSeconds(10));
                    if (!host.IsLoaded)
                        return;
                    var field = typeof(BrowserView).GetField("_controller", BindingFlags.NonPublic | BindingFlags.Instance);
                    if (field?.GetValue(browser) is not CoreWebView2Controller controller)
                        throw new InvalidOperationException("No browser controller.");
                    controller.CoreWebView2.NavigateToString("<style>body{font:15px Segoe UI;margin:24px;background:whitesmoke}</style><b>Atlas / Harbour lighting</b><p>" + ControlExamples.Brief + "</p>" + ControlExamples.Story);
                    switch (popup)
                    {
                        case SendReminderView reminder: reminder.Show(browser); break;
                        case UploadProgressView upload: upload.Show(browser); break;
                        case ResourcePreviewProgressView preview: preview.Show(browser); break;
                        default:
                            popup.PlacementTarget = browser;
                            popup.Width = browser.Bounds.Width - 16;
                            popup.HorizontalOffset = 8;
                            popup.VerticalOffset = -108;
                            warning.ClearedEvt += popup.Close;
                            popup.Open();
                            break;
                    }
                }
                catch (Exception error)
                {
                    if (host.IsLoaded)
                    {
                        browser.IsVisible = false;
                        host.Children.Add(new TextBlock { Text = error.Message, Background = Brushes.Maroon, VerticalAlignment = VerticalAlignment.Bottom });
                    }
                }
            };

            host.DetachedFromVisualTree += (_, _) =>
            {
                if (popup is SendReminderView reminder)
                    reminder.Hide();
                popup.Close();
                browser.CloseBrowser();
            };

            return host;
        }
    }
}
