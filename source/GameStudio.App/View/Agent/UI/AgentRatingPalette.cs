using System;
using Avalonia;
using Avalonia.Media;

namespace GameStudio.App
{
    internal static class AgentRatingPalette
    {
        public static IBrush Create(int rank)
            => rank switch
            {
                1 => Gradient("#FF4038", "#DA1919"),
                2 => Gradient("#FFAD25", "#EF7900"),
                3 => Gradient("#FFE33A", "#E8BD00"),
                4 => Gradient("#A3DD2A", "#70B718"),
                5 => Gradient("#2CD253", "#139B36"),
                _ => throw new ArgumentOutOfRangeException(nameof(rank))
            };

        private static IBrush Gradient(string top, string bottom)
            => new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = new GradientStops
                {
                    new(Color.Parse(top), 0),
                    new(Color.Parse(bottom), 1)
                }
            };
    }
}
