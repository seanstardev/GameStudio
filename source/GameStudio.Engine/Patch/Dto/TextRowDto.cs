using System;

namespace GameStudio.Engine
{
    internal sealed class TextRowDto
    {
        internal string Text { get; }
        internal string Ending { get; }

        internal TextRowDto(string text, string ending)
        {
            Text = text
                ?? throw new ArgumentNullException(nameof(text));

            Ending = ending
                ?? throw new ArgumentNullException(nameof(ending));
        }
    }
}
