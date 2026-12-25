using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;

namespace GameStudio.App
{
    // Both actions share the active game draft.
    internal sealed class PromptControlsView : Border
    {
        private readonly ContentControl _post = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        private readonly ContentControl _plainPost = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };

        private readonly Grid _actions;
        private readonly Grid _content;
        private bool _inline;

        public PromptControlsView(PromptHistoryView history)
        {
            System.ArgumentNullException.ThrowIfNull(history);
            base.Background = StudioTheme.Brush("#142235");
            base.BorderBrush = StudioTabHeaderView.Outline(true);
            base.BorderThickness = new Thickness(1);
            base.CornerRadius = new CornerRadius(8, 8, 8, 0);
            base.Padding = new Thickness(10, 0, 10, 8);
            // Align the upload edge with the one-DIP prompt outline.
            var content = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Margin = new Thickness(0, -1, 0, 0) };
            _post.Height = PromptRequestStyle.ProjectHeight;
            content.Children.Add(_post);
            _plainPost.Height = PromptRequestStyle.PlainHeight;
            _plainPost.Margin = new Thickness(0, 6, 0, 0);
            Grid.SetRow(_plainPost, 1);
            content.Children.Add(_plainPost);

            var actions = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 7,
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 15)
            };

            actions.Children.Add(history.SaveButton);
            Grid.SetColumn(history.ClearButton, 1);
            actions.Children.Add(history.ClearButton);
            Grid.SetRow(actions, 2);
            content.Children.Add(actions);
            _actions = actions;
            _content = content;
            base.Child = content;
            AutomationProperties.SetAutomationId(this, "PromptControls");
        }

        public void SetInline(bool inline, PromptHistoryView history)
        {
            if (_inline == inline)
                return;
            _inline = inline;
            if (inline)
            {
                _actions.Children.Clear();
                _actions.IsVisible = false;
                _content.ColumnDefinitions = new ColumnDefinitions("*,*");
                _content.RowDefinitions = new RowDefinitions("*");
                _content.Margin = default;
                _content.ColumnSpacing = 8;
                _plainPost.Margin = default;
                Grid.SetRow(_plainPost, 0);
                Grid.SetColumn(_post, 1);
                _post.Height = _plainPost.Height = 48;
                base.Padding = default;
                base.BorderThickness = default;
                base.Background = null;
            }
            else
            {
                Grid.SetColumn(history.SaveButton, 0);
                Grid.SetRow(history.SaveButton, 0);
                Grid.SetRowSpan(history.ClearButton, 1);
                _actions.Children.Add(history.SaveButton);
                Grid.SetColumn(history.ClearButton, 1);
                _actions.Children.Add(history.ClearButton);
                _actions.IsVisible = true;
                _content.ColumnDefinitions = new ColumnDefinitions("*");
                _content.RowDefinitions = new RowDefinitions("Auto,Auto,*");
                _content.Margin = new Thickness(0, -1, 0, 0);
                _content.ColumnSpacing = 0;
                _plainPost.Margin = new Thickness(0, 6, 0, 0);
                Grid.SetRow(_plainPost, 1);
                Grid.SetColumn(_post, 0);
                _post.Height = PromptRequestStyle.ProjectHeight;
                _plainPost.Height = PromptRequestStyle.PlainHeight;
                base.Padding = new Thickness(10, 0, 10, 8);
                base.BorderThickness = new Thickness(1);
                base.Background = StudioTheme.Brush("#142235");
            }
            Present(_post);
            Present(_plainPost);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            if (_inline && double.IsFinite(availableSize.Width)
                && _plainPost.Content is ConfirmationButtonView { NormalContent: PromptUploadLabelView plain }
                && _post.Content is ConfirmationButtonView { NormalContent: PromptUploadLabelView project })
            {
                var width = availableSize.Width;
                var room = System.Math.Max(0, width - _content.ColumnSpacing);
                var difference = plain.MeasureAction(width) - project.MeasureAction(width);
                var first = System.Math.Clamp((room + difference) / 2, 0, room);
                _content.ColumnDefinitions[0].Width = new GridLength(first);
                var iconsOnly = width < ComposerLayoutStyle.IconUploadThreshold;
                project.SetButtonSize(true, room - first, iconsOnly);
                plain.SetButtonSize(true, first, iconsOnly);
            }

            return base.MeasureOverride(availableSize);
        }

        private void Present(ContentControl slot)
        {
            if (slot.Content is not Button button)
                return;
            var plain = slot == _plainPost;
            if (!_inline && button is ConfirmationButtonView { NormalContent: PromptUploadLabelView label })
                label.SetButtonSize(false, 0, false);

            button.Height = button.MinHeight = _inline
                ? 44
                : slot.Height;

            button.CornerRadius = _inline
                ? new CornerRadius(7)
                : new CornerRadius(0, 0, 8, 8);

            button.Padding = _inline
                ? new Thickness(2, 0)
                : new Thickness(plain
                    ? 16
                    : 8, 5);

            button.HorizontalAlignment = plain && !_inline
                ? HorizontalAlignment.Center
                : HorizontalAlignment.Stretch;
        }

        public void SetProjectAction(string title, bool creating)
        {
            if (_post.Content is ConfirmationButtonView { NormalContent: PromptUploadLabelView label } button)
            {
                label.SetProjectAction(title, creating);
                AutomationProperties.SetName(button, title);
            }
        }

        public void SetPostButton(PromptRequestModeEnum mode, Button? button)
        {
            var slot = mode == PromptRequestModeEnum.Project
                ? _post
                : _plainPost;

            slot.Content = button;
            Present(slot);
        }
    }
}
