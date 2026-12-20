using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace GameStudio.App
{
    /// <summary>Builds the shared Avalonia styles used by Studio and the UI Gallery.</summary>
    internal static class StudioStyles
    {
        public static Styles Create()
        {
            var styles = new Styles();
            AddHighlights(styles);
            AddDisabledState(styles);
            StudioBranding.AddWindowStyle(styles);
            StudioMenuView.AddStyle(styles);

            // Native surfaces keep true transparency when available; opaque fallbacks must match the theme.
            styles.Add(new Style(selector => selector.Is<TopLevel>())
            {
                Setters = { new Setter(TopLevel.TransparencyBackgroundFallbackProperty, StudioTheme.Brush("#0B121D")) }
            });

            // Reserve scrollbar space in viewers and in controls whose templates host viewers.
            styles.Add(new Style(selector => selector.Is<Control>())
            {
                Setters =
                {
                    new Setter(ScrollViewer.AllowAutoHideProperty, false)
                }
            });

            foreach (var orientation in new[] { Orientation.Horizontal, Orientation.Vertical })
            {
                var horizontal = orientation == Orientation.Horizontal;

                var sizeProperty = horizontal
                    ? Layoutable.HeightProperty
                    : Layoutable.WidthProperty;

                var minimumProperty = horizontal
                    ? Layoutable.MinHeightProperty
                    : Layoutable.MinWidthProperty;

                var maximumProperty = horizontal
                    ? Layoutable.MaxHeightProperty
                    : Layoutable.MaxWidthProperty;

                styles.Add(new Style(selector => selector.OfType<ScrollBar>().PropertyEquals(ScrollBar.OrientationProperty, orientation))
                {
                    Setters =
                    {
                        new Setter(sizeProperty, 6d),
                        new Setter(minimumProperty, 6d),
                        new Setter(maximumProperty, 6d),
                        new Setter(TemplatedControl.TemplateProperty, ThinScrollView.CreateTemplate(orientation, true)),
                        new Setter(ScrollBar.AllowAutoHideProperty, false),
                        new Setter(Layoutable.MarginProperty, horizontal
                            ? new Thickness(0, 4, 0, 0)
                            : new Thickness(4, 0, 0, 0))
                    }
                });
            }

            styles.Add(new Style(selector => selector.OfType<Button>())
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, StudioTheme.Brush("#182437")),
                    new Setter(TemplatedControl.BorderBrushProperty, StudioTheme.Brush("#33465F")),
                    new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                    new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Brush("#DCE7F7")),
                    new Setter(Button.CornerRadiusProperty, new CornerRadius(8)),
                    new Setter(TemplatedControl.FontSizeProperty, 12.0),
                    new Setter(TemplatedControl.FontWeightProperty, FontWeight.Medium),
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(12, 7)),
                    new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Center),
                    new Setter(ContentControl.VerticalContentAlignmentProperty, VerticalAlignment.Center)
                }
            });

            styles.Add(new Style(selector => selector.OfType<Button>().Class("uploadMenuOpen").Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
            {
                Setters =
                {
                    new Setter(ContentPresenter.BackgroundProperty, StudioTheme.Brush("#183544")),
                    new Setter(ContentPresenter.BorderBrushProperty, StudioTheme.Brush("#4AA5CE"))
                }
            });

            styles.Add(new Style(selector => selector.Is<Button>())
            {
                Setters =
                {
                    new Setter(ContentControl.ContentTemplateProperty, new StudioButtonContentTemplate()),
                    new Setter(InputElement.CursorProperty, new Cursor(StandardCursorType.Hand))
                }
            });

            styles.Add(new Style(selector => selector.Is<ToolTip>())
            {
                Setters =
                {
                    new Setter(InputElement.IsHitTestVisibleProperty, false),
                    new Setter(ToolTipInputBehavior.EnabledProperty, true)
                }
            });

            styles.Add(new Style(selector => selector.OfType<TextBox>())
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, StudioTheme.Brush("#0D1725")),
                    new Setter(TemplatedControl.BorderBrushProperty, StudioTheme.Brush("#34465F")),
                    new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Brush("#E2EBF8")),
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(12, 10)),
                    new Setter(TextBox.CornerRadiusProperty, new CornerRadius(9)),
                    new Setter(TemplatedControl.FontSizeProperty, 13.0)
                }
            });

            styles.Add(new Style(selector => selector.OfType<ComboBox>())
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, StudioTheme.Brush("#0D1725")),
                    new Setter(TemplatedControl.BorderBrushProperty, StudioTheme.Brush("#34465F")),
                    new Setter(TemplatedControl.ForegroundProperty, StudioTheme.Brush("#E2EBF8")),
                    new Setter(InputElement.CursorProperty, new Cursor(StandardCursorType.Hand))
                }
            });

            styles.Add(new Style(selector => selector.OfType<ComboBox>().Class(":disabled"))
            {
                Setters = { new Setter(InputElement.CursorProperty, new Cursor(StandardCursorType.Arrow)) }
            });

            // Scrollbar buttons are also buttons: keep these exceptions after the generic hand cursor.
            foreach (var selector in new System.Func<Selector?, Selector>[]
            {
                value => value.Is<ScrollBar>(),
                value => value.Is<ScrollBar>().Template().Is<InputElement>(),
                value => value.Is<ScrollBar>().Descendant().Is<InputElement>(),
                value => value.Is<ScrollBar>().Template().Is<Control>().Descendant().Is<InputElement>(),
                value => value.Is<ScrollBar>().Template().Is<TemplatedControl>().Template().Is<InputElement>()
            })
            {
                styles.Add(new Style(selector)
                {
                    Setters = { new Setter(InputElement.CursorProperty, new Cursor(StandardCursorType.Arrow)) }
                });
            }

            return styles;
        }

        private static void AddHighlights(Styles styles)
        {
            var hover = StudioTheme.Brush("#20354B");
            var selected = StudioTheme.Brush("#204866");
            var active = StudioTheme.Brush("#28597B");
            var pressed = StudioTheme.Brush("#316689");
            var accent = StudioTheme.Brush("#65C6ED");

            SetResources(styles, hover, "SystemControlHighlightListLowBrush", "ComboBoxItemBackgroundPointerOver",
                "ComboBoxBackgroundPointerOver", "TextControlBackgroundPointerOver");
            SetResources(styles, selected, "SystemControlHighlightListAccentLowBrush", "ComboBoxItemBackgroundSelected",
                "SystemControlHighlightListMediumBrush", "ComboBoxItemBackgroundPressed", "ComboBoxBackgroundPressed");
            SetResources(styles, active, "SystemControlHighlightListAccentMediumBrush", "ComboBoxItemBackgroundSelectedPointerOver");
            SetResources(styles, pressed, "SystemControlHighlightListAccentHighBrush", "ComboBoxItemBackgroundSelectedPressed");
            SetResources(styles, accent, "TextControlBorderBrushFocused", "ComboBoxBorderBrushPressed",
                "ComboBoxBackgroundBorderBrushFocused");
            SetResources(styles, StudioTheme.Brush("#537C9A"), "TextControlBorderBrushPointerOver", "ComboBoxBorderBrushPointerOver");
            styles.Resources["TextControlBackgroundFocused"] = StudioTheme.Brush("#0B1625");

            foreach (var state in new[] { "Checked", "Indeterminate" })
            {
                var fill = "CheckBoxCheckBackgroundFill" + state;
                var stroke = "CheckBoxCheckBackgroundStroke" + state;
                var glyph = "CheckBoxCheckGlyphForeground" + state;
                SetResources(styles, selected, fill);
                SetResources(styles, active, fill + "PointerOver");
                SetResources(styles, pressed, fill + "Pressed");
                SetResources(styles, accent, stroke, stroke + "PointerOver", stroke + "Pressed");
                SetResources(styles, Brushes.White, glyph, glyph + "PointerOver", glyph + "Pressed");
            }

            styles.Add(new Style(selector => selector.Is<TextBox>())
            {
                Setters = { new Setter(TextBox.SelectionBrushProperty, pressed), new Setter(TextBox.SelectionForegroundBrushProperty, Brushes.White) }
            });
            styles.Add(new Style(selector => selector.Is<SelectableTextBlock>())
            {
                Setters = { new Setter(SelectableTextBlock.SelectionBrushProperty, pressed), new Setter(SelectableTextBlock.SelectionForegroundBrushProperty, Brushes.White) }
            });
            styles.Add(new Style(selector => selector.OfType<ProgressBar>())
            {
                Setters = { new Setter(TemplatedControl.ForegroundProperty, accent) }
            });
        }

        private static void AddDisabledState(Styles styles)
        {
            var background = StudioTheme.Brush("#101E2D");
            var border = StudioTheme.Brush("#30475E");
            var foreground = StudioTheme.Brush("#8298AF");
            var selected = StudioTheme.Brush("#183544");
            var selectedBorder = StudioTheme.Brush("#426879");

            var buttonAndInputPrefixes = new[]
            {
                "Button", "AccentButton", "RepeatButton", "ToggleButton", "SplitButton", "ComboBox",
                "TextControl", "CalendarDatePicker", "DatePickerButton", "TimePickerButton"
            };

            foreach (var prefix in buttonAndInputPrefixes)
            {
                styles.Resources[prefix + "BackgroundDisabled"] = background;
                styles.Resources[prefix + "BorderBrushDisabled"] = border;
                styles.Resources[prefix + "ForegroundDisabled"] = foreground;
            }
            foreach (var prefix in new[] { "ToggleButton", "SplitButton" })
            {
                foreach (var state in new[] { "Checked", "Indeterminate" })
                {
                    styles.Resources[prefix + "Background" + state + "Disabled"] = selected;
                    styles.Resources[prefix + "BorderBrush" + state + "Disabled"] = selectedBorder;
                    styles.Resources[prefix + "Foreground" + state + "Disabled"] = foreground;
                }
            }
            foreach (var state in new[] { "Checked", "Indeterminate", "Unchecked" })
            {
                styles.Resources["CheckBoxBackground" + state + "Disabled"] = Brushes.Transparent;
                styles.Resources["CheckBoxBorderBrush" + state + "Disabled"] = border;
                styles.Resources["CheckBoxForeground" + state + "Disabled"] = foreground;
                styles.Resources["CheckBoxCheckBackgroundFill" + state + "Disabled"] = selected;
                styles.Resources["CheckBoxCheckBackgroundStroke" + state + "Disabled"] = selectedBorder;
                styles.Resources["CheckBoxCheckGlyphForeground" + state + "Disabled"] = foreground;
            }
            SetResources(styles, foreground,
                "ComboBoxDropDownGlyphForegroundDisabled", "TextControlPlaceholderForegroundDisabled",
                "CalendarDatePickerTextForegroundDisabled", "CalendarDatePickerCalendarGlyphForegroundDisabled",
                "MenuFlyoutItemForegroundDisabled", "MenuFlyoutItemKeyboardAcceleratorTextForegroundDisabled",
                "MenuFlyoutSubItemChevronDisabled", "TabItemHeaderForegroundDisabled", "RadioButtonForegroundDisabled",
                "RadioButtonCheckGlyphFillDisabled", "RadioButtonCheckGlyphStrokeDisabled",
                "ToggleSwitchHeaderForegroundDisabled", "ToggleSwitchKnobFillOffDisabled", "ToggleSwitchKnobFillOnDisabled");
            SetResources(styles, background,
                "TabItemHeaderBackgroundDisabled", "RadioButtonOuterEllipseFillDisabled", "ToggleSwitchFillOffDisabled");
            SetResources(styles, Brushes.Transparent, "RadioButtonBackgroundDisabled");
            SetResources(styles, border,
                "RadioButtonBorderBrushDisabled", "RadioButtonOuterEllipseStrokeDisabled", "ToggleSwitchStrokeOffDisabled");
            SetResources(styles, selected, "RadioButtonOuterEllipseCheckedFillDisabled", "ToggleSwitchFillOnDisabled");
            SetResources(styles, selectedBorder, "RadioButtonOuterEllipseCheckedStrokeDisabled", "ToggleSwitchStrokeOnDisabled");

            styles.Add(new Style(selector => selector.Is<Button>().Class(":disabled"))
            {
                Setters = { new Setter(InputElement.CursorProperty, new Cursor(StandardCursorType.Arrow)) }
            });

            styles.Add(new Style(selector => selector.Is<Button>().Class(":disabled").Descendant().Is<Viewbox>())
            {
                Setters = { new Setter(Visual.OpacityProperty, 0.58) }
            });

            styles.Add(new Style(selector => selector.Is<Button>().Class(":disabled").Descendant().Is<Image>())
            {
                Setters = { new Setter(Visual.OpacityProperty, 0.58) }
            });
        }

        private static void SetResources(Styles styles, IBrush brush, params string[] keys)
        {
            foreach (var key in keys)
                styles.Resources[key] = brush;
        }
    }
}
