using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GameStudio.App;

namespace GameStudio.Gallery
{
    /// <summary>Presents sample correction actions for inspection without posting a real request.</summary>
    internal sealed class CorrectionReviewView : Grid
    {
        public CorrectionReviewView()
        {
            base.ColumnDefinitions = new ColumnDefinitions("Auto,*");
            base.ColumnSpacing = 20;
            base.Margin = new Thickness(8);
            var bottom = new StackPanel { Spacing = 8 };
            var side = new StackPanel { Spacing = 8 };
            var row = new StackPanel { Height = 157, Orientation = Orientation.Horizontal, Spacing = 8 };
            bottom.Children.Add(Heading("Bottom panel"));
            bottom.Children.Add(row);
            side.Children.Add(Heading("Side panel"));
            Grid.SetColumn(side, 1);
            base.Children.Add(bottom);
            base.Children.Add(side);
            var activity = ControlExamples.Activity("rejected");
            foreach (var fault in activity.Failures)
            {
                AddCard(row, new ActivityFailureView("game", activity, fault, ActivityPresentationEnum.Board));
                AddCard(side, new ActivityFailureView("game", activity, fault, ActivityPresentationEnum.Vertical));
            }
        }

        private static StudioCaptionView Heading(string text)
            => new StudioCaptionView { Text = text, FontSize = 14, FontWeight = FontWeight.SemiBold };

        private static void AddCard(Panel parent, ActivityFailureView card)
        {
            card.DetachedFromVisualTree += (_, _) => card.Dispose();
            parent.Children.Add(card);
        }
    }
}
