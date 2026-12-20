using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using SkiaSharp;
using Shape = Avalonia.Controls.Shapes.Shape;

namespace GameStudio.App.NativeUiTests
{
    internal static class ComposedAlignmentChecks
    {
        public static void Run(bool actualOnly = false)
        {
            var root = Path.Combine(AppContext.BaseDirectory, "composed-alignment-" + Guid.NewGuid().ToString("N"));
            FixtureFolders.Use(root);
            var main = (Window)Program.Create("MainWindowView");
            var layout = (Control)main.Content!;
            main.Content = null;
            var tabs = Program.Field(main, "_gameTabs");
            tabs.GetType().GetMethod("SetEnabled")!.Invoke(tabs, new object[] { true });

            var window = new Window
            {
                Content = layout, Width = 1920, Height = 1080, Position = new PixelPoint(-3000, 30),
                ShowActivated = false, FontFamily = main.FontFamily, FontSize = main.FontSize,
                Foreground = main.Foreground, Background = main.Background
            };

            window.Show();

            try
            {
                Program.Pump(Task.Delay(100));
                var toolbar = (Control)Program.Field(main, "_toolbarFrame");
                Capture(toolbar, "actual-toolbar.png");
                var failures = Audit(toolbar, "toolbar");
                failures += CheckActualControls(window);
                if (actualOnly == false)
                {
                    failures += CheckContracts(window);
                    failures += CheckSourceButtons(window);
                }
                if (failures > 0)
                    throw new InvalidOperationException($"{failures} composed icon/caption mismatches.");
            }
            finally
            {
                window.Close();
                ((IDisposable)Program.Field(main, "_clipboard")).Dispose();
                ((IDisposable)Program.Field(main, "_applicationCover")).Dispose();
                FixtureFolders.Delete(root);
            }
        }

        public static int Audit(Control root, string context, double tolerance = 0.5)
        {
            if (double.IsFinite(tolerance) == false || tolerance < 0)
                throw new ArgumentOutOfRangeException(nameof(tolerance));

            Control surface = TopLevel.GetTopLevel(root)
                ?? root;

            var pairs = new List<AlignmentPairDto>();
            foreach (var row in root.GetVisualDescendants().OfType<Panel>())
            {
                foreach (var caption in row.Children.OfType<TextBlock>().Where(control => control.IsVisible && string.IsNullOrWhiteSpace(control.Text) == false))
                {
                    var peers = row.Children.Where(control => ReferenceEquals(control, caption) == false && control.IsVisible)
                        .SelectMany(control => control is Viewbox glyph
                            ? new[] { glyph }
                            : control is Panel panel
                                ? panel.Children.OfType<Viewbox>()
                                : Enumerable.Empty<Viewbox>());

                    foreach (var icon in peers.Where(control => control.IsVisible && control.Bounds.Width > 0))
                    {
                        var position = icon.TranslatePoint(default, row)!.Value;

                    var beside = position.X + icon.Bounds.Width <= caption.Bounds.Left + 0.1
                            || position.X >= caption.Bounds.Right - 0.1;

                        if (beside && row.Bounds.Width > 0 && row.Bounds.Height > 0)
                            pairs.Add(new AlignmentPairDto(icon, caption));
                    }
                }
            }
            foreach (var button in root.GetVisualDescendants().OfType<Button>().Where(button => button.Content is string))
            {
                var caption = button.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(text => string.IsNullOrWhiteSpace(text.Text) == false);
                if (caption != null)
                    pairs.Add(new AlignmentPairDto(null, caption, button));
            }
            bool Painted(Control control)
            {
                if (control.GetVisualAncestors().Any(parent => parent.IsVisible == false))
                    return false;
                var bounds = PaintedBounds(control, surface);
                if (bounds.Left < 0 || bounds.Top < 0 || bounds.Right > surface.Bounds.Width || bounds.Bottom > surface.Bounds.Height)
                    return false;
                foreach (var ancestor in control.GetVisualAncestors().OfType<Control>().Where(parent => parent.ClipToBounds))
                {
                    var clip = PaintedBounds(ancestor, surface);
                    if (bounds.Left < clip.Left || bounds.Top < clip.Top || bounds.Right > clip.Right || bounds.Bottom > clip.Bottom)
                        return false;
                }

                return true;
            }

            var clipped = pairs.RemoveAll(pair => Painted(pair.Caption) == false || (pair.Icon != null && Painted(pair.Icon) == false));
            if (clipped > 0)
                Console.WriteLine($"CLIPPED {context}: {clipped} offscreen/hidden pairs; use source pagination and real-view scrolling for coverage.");
            if (context == "patch-format" && pairs.Count != 2)
                throw new InvalidOperationException("Expected both patch format labels.");
            if (pairs.Count == 0)
                throw new InvalidOperationException("No composed rows were checked: " + context);

            if (context == "panel-headings" && pairs.Count != 3 || context == "overlay-headings" && pairs.Count != 12)
                throw new InvalidOperationException("Incomplete heading coverage for " + context + ": " + pairs.Count);

            var dropdown = context.StartsWith("dropdown-heading-", StringComparison.Ordinal);
            if (dropdown && pairs.Count != 1)
                throw new InvalidOperationException("Expected exactly one title and icon in " + context);

            var captions = pairs.Select(pair => pair.Caption).Distinct().ToArray();
            if (context == "panel-headings")
            {
                var baselines = captions.Select(item => item.TranslatePoint(new Point(0,
                    (double)item.GetType().GetProperty("RenderedBaseline")!.GetValue(item)!), surface)!.Value.Y).ToArray();

                if (baselines.Max() - baselines.Min() > 0.5)
                    throw new InvalidOperationException("Panel labels must share one painted baseline.");
            }
            var paths = pairs.Select(pair => pair.Icon).OfType<Viewbox>().Distinct().SelectMany(icon => icon.GetVisualDescendants().OfType<Shape>()).Distinct().ToArray();
            var badges = pairs.Select(pair => pair.Icon).OfType<Viewbox>().Distinct().SelectMany(icon => icon.GetVisualDescendants().OfType<Border>()).Distinct().ToArray();

            var faded = root.GetVisualDescendants().Prepend(root).Where(visual => visual.Opacity < 1)
                .Select(visual => new OpacitySnapshotDto(visual, visual.Opacity)).ToArray();

            var oldText = captions.Select(caption => caption.Foreground).ToArray();
            var oldStroke = paths.Select(path => path.Stroke).ToArray();
            var oldFill = paths.Select(path => path.Fill).ToArray();
            var oldBadge = badges.Select(badge => badge.Background).ToArray();
            var failures = 0;

            try
            {
                foreach (var item in faded)
                    item.Visual.SetCurrentValue(Visual.OpacityProperty, 1);
                foreach (var caption in captions)
                    caption.SetCurrentValue(TextBlock.ForegroundProperty, Brushes.Black);
                foreach (var path in paths)
                {
                    if (path.Stroke != null)
                        path.SetCurrentValue(Shape.StrokeProperty, Brushes.Black);
                    if (path.Fill != null)
                        path.SetCurrentValue(Shape.FillProperty, Brushes.Black);
                }
                foreach (var badge in badges)
                    badge.SetCurrentValue(Border.BackgroundProperty, Brushes.Black);

                var height = surface.Bounds.Height;

                var dimensions = new PixelSize((int)Math.Ceiling(surface.Bounds.Width), (int)Math.Ceiling(height + 2));
                Program.Pump(Task.Delay(25));
                using var dark = Raster(surface, dimensions);
                foreach (var caption in captions)
                    caption.SetCurrentValue(TextBlock.ForegroundProperty, Brushes.White);
                foreach (var path in paths)
                {
                    if (path.Stroke != null)
                        path.SetCurrentValue(Shape.StrokeProperty, Brushes.White);
                    if (path.Fill != null)
                        path.SetCurrentValue(Shape.FillProperty, Brushes.White);
                }
                foreach (var badge in badges)
                    badge.SetCurrentValue(Border.BackgroundProperty, Brushes.White);
                Program.Pump(Task.Delay(25));
                using var pixels = Raster(surface, dimensions);
                foreach (var pair in pairs)
                {
                    var caption = pair.Caption;
                    var icon = pair.Icon;
                    var baselineProperty = caption.GetType().GetProperty("RenderedBaseline");
                    if (baselineProperty == null)
                    {
                        Console.WriteLine($"BYPASS {context}/{caption.Text}: caption bypasses the shared renderer.");
                        failures++;

                        continue;
                    }

                    var iconBounds = icon == null
                        ? PaintedBounds(pair.Button!, surface)
                        : PaintedBounds(icon, surface);

                    var textBounds = PaintedBounds(caption, surface);
                    var baseline = caption.TranslatePoint(new Point(0, (double)baselineProperty.GetValue(caption)!), surface)!.Value.Y;
                    var sharedBaseline = Equals(caption.GetType().GetProperty("SharedBaseline")?.GetValue(caption), true);
                    var heading = context == "panel-headings" || Equals(caption.GetType().GetProperty("IsHeading")?.GetValue(caption), true);

                    var iconCentre = icon == null
                        ? iconBounds.Center.Y
                        : TaggedCentre(dark, pixels, iconBounds.Position, iconBounds.Size, pixels.Height);

                    // Measure a capital separately so ascenders and descenders cannot move the reference.
                    var overlay = dropdown || heading && context != "panel-headings";

                    var expectsHeading = dropdown || context is "overlay-headings" or "panel-headings"
                        || context == "heading" && icon != null;

                    if (expectsHeading && !heading || heading && !sharedBaseline)
                        throw new InvalidOperationException("Missing shared heading baseline: " + caption.Text);

                    var sample = overlay
                        ? new Size(caption.FontSize * 0.55, textBounds.Height)
                        : textBounds.Size;

                    var textCentre = TaggedCentre(dark, pixels, textBounds.Position, sample, heading && !overlay
                        ? pixels.Height
                        : (int)Math.Ceiling(baseline));

                    if (caption.FindAncestorOfType<Button>() is Button action && Avalonia.Automation.AutomationProperties.GetName(action) is "Clear draft" or "Save draft")
                    {
                        var centre = PaintedBounds(action, surface).Center.Y;
                        Console.WriteLine($"CENTRE {caption.Text} enabled={action.IsEnabled} button={centre} icon={iconCentre} text={textCentre}");
                        if (Math.Abs(iconCentre - centre) > 0.5 || Math.Abs(textCentre - centre) > 0.5)
                            failures++;
                    }

                    if (dropdown || context is "toolbar" or "panel-prompt" or "panel-headings" or "overlay-headings" || Math.Abs(iconCentre - textCentre) > tolerance)
                        Console.WriteLine($"ACTUAL {context}/{caption.Text}: icon={iconCentre}; text={textCentre}; font={caption.FontFamily}/{caption.FontSize}/{caption.FontWeight}; size={icon?.Width}; axes={iconBounds.Center.Y}/{textBounds.Center.Y}; baseline={baseline}");
                    if (context == "panel-headings" || overlay)
                    {
                        var cap = TaggedCentre(dark, pixels, textBounds.Position, sample, (int)Math.Ceiling(baseline));
                        if (dropdown)
                        {
                            var full = TaggedCentre(dark, pixels, textBounds.Position, textBounds.Size, pixels.Height);
                            Console.WriteLine($"Dropdown {caption.Text} full ink {full}, capital {cap}, icon {iconCentre}");
                        }
                        if (Math.Abs(iconCentre - cap) > 0.5 || Math.Abs(iconCentre - textCentre) > 1 || Math.Abs(iconCentre - iconBounds.Center.Y) > 0.5)
                            failures++;
                    }
                    else if (Math.Abs(iconCentre - textCentre) > tolerance)
                        failures++;
                }
            }
            finally
            {
                foreach (var item in faded)
                    item.Visual.SetCurrentValue(Visual.OpacityProperty, item.Opacity);
                for (var index = 0; index < captions.Length; index++)
                    captions[index].SetCurrentValue(TextBlock.ForegroundProperty, oldText[index]);
                for (var index = 0; index < paths.Length; index++)
                {
                    paths[index].SetCurrentValue(Shape.StrokeProperty, oldStroke[index]);
                    paths[index].SetCurrentValue(Shape.FillProperty, oldFill[index]);
                }
                for (var index = 0; index < badges.Length; index++)
                    badges[index].SetCurrentValue(Border.BackgroundProperty, oldBadge[index]);
            }
            Capture(root, context + "-actual.png");
            Console.WriteLine($"COMPOSED {context}: checked {pairs.Count} icon/caption pairs; {failures} mismatches.");

            return failures;
        }

        internal static double HeadingBaseline(TextBlock caption, Control surface)
        {
            if (!Equals(caption.GetType().GetProperty("IsHeading")?.GetValue(caption), true)
                || !Equals(caption.GetType().GetProperty("SharedBaseline")?.GetValue(caption), true))
                throw new InvalidOperationException("Expected shared heading baseline: " + caption.Text);

            var baseline = (double)caption.GetType().GetProperty("RenderedBaseline")!.GetValue(caption)!;

            return caption.TranslatePoint(new Point(0, baseline), surface)!.Value.Y;
        }

        internal static void CheckOverlayTitle(Window surface, Control icon, TextBlock caption)
        {
            using var pixels = Raster(surface, new PixelSize((int)surface.Bounds.Width, (int)surface.Bounds.Height));
            using var dark = new SKBitmap(pixels.Width, pixels.Height);
            dark.Erase(SKColors.Black);

            var glyph = PaintedBounds(icon, surface);
            var text = PaintedBounds(caption, surface);
            var iconCentre = TaggedCentre(dark, pixels, glyph.Position, glyph.Size, pixels.Height);
            HeadingBaseline(caption, surface);
            // Measure the initial capital independently of descenders in the rest of the title.
            var capCentre = TaggedCentre(dark, pixels, text.Position, new Size(caption.FontSize * 0.55, text.Height), pixels.Height);
            Console.WriteLine($"{caption.Text} painted icon {iconCentre}, capital {capCentre}");
            if (Math.Abs(iconCentre - capCentre) > 0.5)
                throw new InvalidOperationException("Overlay title is misaligned with its icon: " + caption.Text);
        }

        internal static void CheckTabInk(Control frame, string name, params Control[] parts)
        {
            var surface = (Control)TopLevel.GetTopLevel(frame)!;
            using var pixels = Raster(surface, new PixelSize((int)surface.Bounds.Width, (int)surface.Bounds.Height));
            using var dark = new SKBitmap(pixels.Width, pixels.Height);
            dark.Erase(SKColors.Black);

            var border = frame is Border tab
                ? tab.BorderThickness
                : ((Button)frame).BorderThickness;

            var centre = PaintedBounds(frame, surface).Deflate(border).Center.Y;
            var worst = 0.0;
            foreach (var part in parts)
            {
                var bounds = PaintedBounds(part, surface);
                var ink = TaggedCentre(dark, pixels, bounds.Position, bounds.Size, pixels.Height);
                if (part is TextBlock caption && Equals(caption.GetType().GetProperty("IsHeading")?.GetValue(caption), true))
                {
                    // A shared baseline keeps the capitals level. Descenders extend only below it.
                    var baseline = HeadingBaseline(caption, surface);

                    var cap = TaggedCentre(dark, pixels, bounds.Position, new Size(caption.FontSize * 0.55, bounds.Height),
                        (int)Math.Ceiling(baseline));

                    Console.WriteLine($"{name} full ink {ink}, capital {cap}, baseline {baseline}");
                    if (ink < cap - 0.5 || ink - cap > (bounds.Bottom - baseline) / 2 + 0.5)
                        throw new InvalidOperationException("Tab lettering outside the shared line: " + name);

                    ink = cap;
                }
                Console.WriteLine($"{name} {part.GetType().Name} centre {ink}, header {centre}");
                worst = Math.Max(worst, Math.Abs(ink - centre));
            }
            if (worst > 0.5)
                throw new InvalidOperationException($"{name} ink misses the heading centre by {worst}px");
        }

        private static SKBitmap Raster(Control root, PixelSize dimensions)
        {
            using var bitmap = new RenderTargetBitmap(dimensions);
            bitmap.Render(root);
            using var bytes = new MemoryStream();
            bitmap.Save(bytes);
            bytes.Position = 0;

            return SKBitmap.Decode(bytes);
        }

        private static Rect PaintedBounds(Control control, Control root)
        {
            var first = control.TranslatePoint(default, root)!.Value;
            var second = control.TranslatePoint(new Point(control.Bounds.Width, control.Bounds.Height), root)!.Value;

            return new Rect(Math.Min(first.X, second.X), Math.Min(first.Y, second.Y),
                Math.Abs(first.X - second.X), Math.Abs(first.Y - second.Y));
        }

        private static double TaggedCentre(SKBitmap dark, SKBitmap pixels, Point origin, Size size, int baseline)
        {
            var top = pixels.Height;
            var bottom = -1;
            for (var y = Math.Max(0, (int)Math.Floor(origin.Y)); y < Math.Min(baseline, Math.Min(pixels.Height, (int)Math.Ceiling(origin.Y + size.Height))); y++)
            {
                for (var x = Math.Max(0, (int)Math.Floor(origin.X)); x < Math.Min(pixels.Width, (int)Math.Ceiling(origin.X + size.Width)); x++)
                {
                    var light = pixels.GetPixel(x, y);
                    var black = dark.GetPixel(x, y);
                    if (Math.Max(light.Red - black.Red, Math.Max(light.Green - black.Green, light.Blue - black.Blue)) < 128)
                        continue;
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
            }
            if (bottom < 0)
                throw new InvalidOperationException("Missing painted caption/icon at " + origin);

            return (top + bottom + 1) / 2.0;
        }

        private sealed record OpacitySnapshotDto(Visual Visual, double Opacity);

        private sealed record AlignmentPairDto(Viewbox? Icon, TextBlock Caption, Button? Button = null);

        internal static int CheckActualControls(Window window)
        {
            var root = new StackPanel { Spacing = 12 };
            var mode = System.Reflection.Assembly.Load("GameStudio.App").GetType("GameStudio.App.ActivityPresentationEnum")!;
            var activities = (Control)Program.Create("ActivitiesView", Enum.Parse(mode, "Board"));
            var history = (Control)Program.Create("HistoryView");
            var library = Program.Create("PromptLibraryModel");
            library.GetType().GetMethod("Record")!.Invoke(library, new object[] { "Move the trees and preserve the bridge." });
            library.GetType().GetMethod("Record")!.Invoke(library, new object[] { "Improve the lighting and character animation." });
            var prompts = (Control)Program.Create("PromptHistoryView", new TextBox(), library);
            root.Children.Add(activities);
            root.Children.Add(history);
            root.Children.Add(prompts);
            var capInput = new TextBox { Text = "Actual prompt upload controls" };
            var capHistory = Program.Create("PromptHistoryView", capInput);
            var workspace = (Control)Program.Create("PromptWorkspaceView", capInput, capHistory);
            workspace.Height = 220;
            var posting = (Control)Program.Create("PostingBarView", Program.Create("SourceContextView"), Program.Create("StudioCheckBoxUI"));
            posting.GetType().GetMethod("AttachWorkspace")!.Invoke(posting, new object[] { workspace });
            root.Children.Add(posting);
            root.Children.Add(workspace);
            var pickers = UploadPickers();
            var uploads = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12 };
            foreach (var picker in pickers)
                uploads.Children.Add(picker);
            root.Children.Add(uploads);
            window.Content = root;
            window.Width = 1280;
            window.Height = 850;
            Program.Pump(Task.Delay(100));
            foreach (var button in root.GetVisualDescendants().OfType<Button>())
                button.IsEnabled = true;
            Program.Pump(Task.Delay(200));
            Capture(root, "actual-panel-prompt-buttons.png");
            var result = Audit(root, "panel-prompt");
            foreach (var state in new[] { "hover", "pressed", "disabled" })
            {
                foreach (var button in root.GetVisualDescendants().OfType<Button>())
                {
                    button.IsEnabled = state != "disabled";
                    ((IPseudoClasses)button.Classes).Set(":pointerover", state is "hover" or "pressed");
                    ((IPseudoClasses)button.Classes).Set(":pressed", state == "pressed");
                }
                Program.Pump(Task.Delay(200));
                result += Audit(root, "panel-prompt-" + state);
            }
            foreach (var button in root.GetVisualDescendants().OfType<Button>())
            {
                button.IsEnabled = true;
                ((IPseudoClasses)button.Classes).Set(":pointerover", false);
                ((IPseudoClasses)button.Classes).Set(":pressed", false);
            }
            foreach (var field in new[] { "_open", "_savedOpen", "_phraseOpen" })
            {
                var trigger = (Button)Program.Field(prompts, field);
                trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Program.Pump(Task.Delay(80));
                var popup = (Popup)Program.Field(trigger, "_popup");
                if (popup.Child is not Control menu || menu.Bounds.Width <= 0)
                    throw new InvalidOperationException("A prompt dropdown did not open: " + field);
                result += Audit(menu, "menu" + field);
                Capture(menu, "menu" + field + ".png");
                trigger.GetType().GetMethod("CloseMenu")!.Invoke(trigger, null);
            }
            foreach (var picker in pickers)
            {
                var trigger = (Button)Program.Field(picker, "_open");
                trigger.GetType().GetMethod("OpenMenu")!.Invoke(trigger, null);
                Program.Pump(Task.Delay(200));
                var popup = (Popup)Program.Field(trigger, "_popup");
                if (popup.Child is not Control menu || menu.Bounds.Width <= 0)
                    throw new InvalidOperationException("An upload dropdown did not open.");
                result += Audit(menu, "upload-menu-" + picker.GetType().Name);
                trigger.GetType().GetMethod("CloseMenu")!.Invoke(trigger, null);
                picker.GetType().GetMethod("Reset")?.Invoke(picker, null);
            }
            ((IDisposable)activities).Dispose();
            prompts.GetType().GetMethod("Reset")!.Invoke(prompts, null);

            return result;
        }

        internal static Control[] UploadPickers()
            =>
            [
                (Control)Program.Create("SnapshotPickerView"),
                (Control)Program.Create("ResourcePickerView"),
                (Control)Program.Create("SourceContextView")
            ];

        private static int CheckSourceButtons(Window window)
        {
            var failures = 0;
            foreach (var mode in new[] { "default", "regular" })
            {
                var gallery = ButtonSourceChecks.Gallery(mode);
                var buttons = gallery.Children.ToArray();
                gallery.Children.Clear();
                window.Content = gallery;
                window.Width = 1280;
                window.Height = 900;
                for (var offset = 0; offset < buttons.Length; offset += 48)
                {
                    gallery.Children.Clear();
                    foreach (var button in buttons.Skip(offset).Take(48))
                        gallery.Children.Add(button);
                    Program.Pump(Task.Delay(200));
                    failures += Audit(gallery, "source-" + mode + "-" + offset / 48);
                }
            }

            return failures;
        }

        private static int CheckContracts(Window window)
        {
            var failures = 0;
            foreach (var mode in new[] { "default", "regular", "compact", "font10", "font13", "font14", "font15", "font16", "font18", "heading" })
            {
                var gallery = Gallery(mode);
                window.Content = gallery;
                window.Width = 1000;
                window.Height = 650;
                var literal = gallery.Children.OfType<Button>().Single(button => Equals(button.Content, "Literal caption"));
                Program.Pump(Task.Delay(60));
                foreach (var button in gallery.Children.OfType<Button>())
                {
                    if (button.Content is Control content && button.GetVisualDescendants().Contains(content) == false)
                        throw new InvalidOperationException("Button template replaced actual control content.");
                }
                if (literal.GetVisualDescendants().OfType<TextBlock>().Any(text => text.Text == "Literal caption" && text.GetType().Name == "StudioCaptionView") == false)
                    throw new InvalidOperationException("Plain button captions bypass the shared caption renderer.");
                Capture(gallery, "actual-" + mode + ".png");
                failures += Audit(gallery, mode);
            }

            return failures;
        }

        internal static WrapPanel Gallery(string mode)
        {
            var icons = System.Reflection.Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioIcons")!;
            var style = icons.Assembly.GetType("GameStudio.App.ActionButtonStyle")!;
            var gallery = new WrapPanel { ItemWidth = 190, ItemHeight = 44 };
            foreach (var field in icons.GetFields().Where(field => field.IsLiteral && field.FieldType == typeof(string)))
            {
                var content = mode == "heading"
                    ? (Control)icons.GetMethod("Title")!.Invoke(null, new object[] { field.Name, field.GetRawConstantValue()!, 22.0 })!
                    : (Control)icons.GetMethod("Label")!.Invoke(null, new object[] { field.Name, field.GetRawConstantValue()!, 16.0, 8.0 })!;

                if (mode == "heading")
                    gallery.Children.Add(content);
                else
                {
                    var button = new Button { Content = content, Height = 32 };
                    if (mode == "regular")
                        style.GetMethod("Regular")!.Invoke(null, new object[] { button });
                    if (mode.StartsWith("font", StringComparison.Ordinal))
                        button.FontSize = double.Parse(mode[4..], System.Globalization.CultureInfo.InvariantCulture);
                    if (mode == "compact")
                    {
                        style.GetMethod("Compact")!.Invoke(null, new object[] { button });
                    }
                    gallery.Children.Add(button);
                }
            }
            gallery.Children.Add(new Button { Content = "Literal caption", Height = 32 });
            gallery.Children.Add(new ToggleButton { Content = "Toggle caption", Height = 32 });
            gallery.Children.Add(new CheckBox { Content = "Checkbox caption", Height = 32 });

            return gallery;
        }

        private static void Capture(Control control, string name)
        {
            // Cropping the composed surface retains text alignment and the actual pixel origin.
            Control surface = TopLevel.GetTopLevel(control)
                ?? control;

            Program.Pump(Task.Delay(20));
            using var pixels = Raster(surface, new PixelSize((int)Math.Ceiling(surface.Bounds.Width), (int)Math.Ceiling(surface.Bounds.Height)));
            var bounds = PaintedBounds(control, surface);

            var region = new SKRectI(
                Math.Max(0, (int)Math.Floor(bounds.Left)), Math.Max(0, (int)Math.Floor(bounds.Top)),
                Math.Min(pixels.Width, (int)Math.Ceiling(bounds.Right)), Math.Min(pixels.Height, (int)Math.Ceiling(bounds.Bottom)));

            using var crop = new SKBitmap();
            if (pixels.ExtractSubset(crop, region) == false)
                throw new InvalidOperationException(
                    "The composed capture is outside its rendered surface.");

            using var image = SKImage.FromBitmap(crop);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            using var output = File.Create(Path.Combine(AppContext.BaseDirectory, name));
            encoded.SaveTo(output);
        }
    }
}
