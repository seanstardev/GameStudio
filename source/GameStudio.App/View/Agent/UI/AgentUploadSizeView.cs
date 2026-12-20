using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GameStudio.Engine;

namespace GameStudio.App
{
    /// <summary>Shows how the selected upload limit and format affect the number of project parts.</summary>
    internal sealed class AgentUploadSizeView : StackPanel, IDisposable
    {
        private readonly Slider _slider = new() { Minimum = 0, TickFrequency = 1, IsSnapToTickEnabled = true, MinHeight = 32 };
        private readonly TextBlock _size = new() { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
        private readonly TextBlock _count = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = StudioTheme.Brush("#9EB5CF") };
        private readonly Canvas _markers = new() { Height = 48 };
        private readonly Canvas _notches = new() { Height = 8, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        private IReadOnlyList<int?> _steps = SourceUploadSize.Steps;
        private SourceExportDto? _source;
        private string? _project;
        private string? _sourceError;
        private string _format = AgentDiffFormats.DefaultFormat;
        private CancellationTokenSource? _work;
        private long _generation;
        private bool _disposed;

        public int? SelectedBytes
            => _steps[(int)Math.Round(_slider.Value)];

        public AgentUploadSizeView()
        {
            base.Spacing = 5;
            var title = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
            title.Children.Add(new TextBlock { Text = "Maximum project part size", FontSize = 12 });
            Grid.SetColumn(_size, 1);
            title.Children.Add(_size);
            base.Children.Add(title);
            _slider.Foreground = StudioTheme.Brush("#3FB6D3");

            _slider.TemplateApplied += (_, args) =>
            {
                if (args.NameScope.Find<Track>("PART_Track")?.Thumb is { } thumb)
                {
                    thumb.Background = StudioTheme.Brush("#3FB6D3");
                    thumb.BorderBrush = StudioTheme.Brush("#3FB6D3");
                }
            };

            AutomationProperties.SetAutomationId(_slider, "AgentProjectPartSize");
            AutomationProperties.SetName(_slider, "Maximum project part size; rightmost is Full file");
            AutomationProperties.SetAutomationId(_count, "AgentProjectPartCount");
            var track = new Grid();
            track.Children.Add(_notches);
            track.Children.Add(_slider);
            base.Children.Add(track);
            base.Children.Add(_markers);
            base.Children.Add(_count);
            _slider.ValueChanged += (_, _) => Refresh();
            _markers.SizeChanged += (_, _) => PositionMarkers();
            Select(null);
        }

        public void Select(int? bytes)
        {
            SourceUploadSize.Validate(bytes);

            _steps = SourceUploadSize.Steps.Concat(new[] { bytes }).Distinct()
                .OrderBy(value => value.GetValueOrDefault(int.MaxValue)).ToArray();

            _slider.Maximum = _steps.Count - 1;
            _markers.Children.Clear();

            _notches.Children.Clear();
            for (var index = 0; index < _steps.Count; index++)
            {
                var value = _steps[index];

                var text = value.HasValue
                    ? Math.Round(value.Value / 1024d) + "\nKiB"
                    : "Full\nfile";

                if (value == SourceUploadSize.RecommendedBytes)
                    text += "\nRecommended";
                AddMarker(index, text, HorizontalAlignment.Center);
                _notches.Children.Add(new Avalonia.Controls.Shapes.Rectangle
                {
                    Width = 1, Height = 8, Fill = StudioTheme.Brush("#708AA6"), Tag = index
                });
            }
            _slider.Value = _steps.ToList().IndexOf(bytes);
            Refresh();
        }

        public void SetSource(SourceExportDto? source, string? projectName)
        {
            _source = source;
            _sourceError = null;
            _project = projectName;
            Refresh();
        }

        public void SetError(string? name, string message)
        {
            _work?.Cancel();
            _generation++;
            _sourceError = name + " · Preview unavailable: " + message;
            _count.Text = _sourceError;
        }

        public void SetFormat(string format)
        {
            GameStudio.Core.Response.PatchFormat.Name(format);
            _format = format;
            Refresh();
        }

        public void Dispose()
        {
            _disposed = true;
            _generation++;
            _work?.Cancel();
            _work?.Dispose();
            _work = null;
            _source = null;
        }

        private void AddMarker(int column, string text, HorizontalAlignment alignment)
        {
            var marker = new TextBlock { Text = text, FontSize = 10, HorizontalAlignment = alignment,
                TextAlignment = TextAlignment.Center, Foreground = StudioTheme.Brush("#9EB5CF") };

            marker.Tag = column;
            _markers.Children.Add(marker);
            PositionMarkers();
        }

        private void PositionMarkers()
        {
            var width = _markers.Bounds.Width;
            if (width <= 0)
                return;

            foreach (var marker in _markers.Children.OfType<TextBlock>())
            {
                marker.Measure(new Avalonia.Size(double.PositiveInfinity, double.PositiveInfinity));
                var index = (int)marker.Tag!;
                var left = 8 + (width - 16) * index / (_steps.Count - 1) - marker.DesiredSize.Width / 2;
                if (index == 0)
                    left = 0;
                else if (index == _steps.Count - 1)
                    left = width - marker.DesiredSize.Width;
                Canvas.SetLeft(marker, Math.Max(0, left));
            }

            foreach (var notch in _notches.Children)
                Canvas.SetLeft(notch, Math.Round(8 + (width - 16) * (int)notch.Tag! / (_steps.Count - 1)));
        }

        private static string SizeCaption(int? bytes)
        {
            if (bytes.HasValue == false)
                return "Full file";

            var label = Math.Round(bytes.Value / 1024d) + " KiB";
            return label;
        }

        private async void Refresh()
        {
            if (_disposed)
                return;

            _work?.Cancel();
            _work?.Dispose();
            var work = new CancellationTokenSource();
            _work = work;
            var token = work.Token;
            var generation = ++_generation;
            var source = _source;
            var project = _project;
            var format = _format;
            var bytes = SelectedBytes;
            _size.Text = SizeCaption(bytes);
            if (source == null)
            {
                _count.Text = _sourceError
                    ?? (project == null
                    ? "Open a game to preview the number of project parts."
                    : project + " · Loading source…");

                return;
            }

            if (bytes.HasValue == false)
            {
                _count.Text = project + " · Upload: 1 project file";

                return;
            }

            _count.Text = project + " · Calculating project parts…";

            try
            {
                await Task.Delay(180, token);

                var count = await Task.Run(() => source.ProjectAttachments(format == "aider-explicit", bytes, token).Count, token);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (_disposed == false && generation == _generation)
                        _count.Text = project + " · Upload: " + (bytes.HasValue
                            ? CountText.Format(count, "project part file", "project part files")
                            : "1 project file");
                });
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception error)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (_disposed == false && generation == _generation)
                        _count.Text = "Part preview unavailable: " + error.Message;
                });
            }
        }
    }
}
