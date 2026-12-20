using System;

namespace GameStudio.App
{
    internal sealed record PhraseActionDto
    {
        public PhraseActionEnum Action { get; }
        public string Id { get; }
        public string Text { get; }
        public bool IsChecked { get; }

        public PhraseActionDto(PhraseActionEnum action, string id = "", string text = "", bool isChecked = false)
        {
            ArgumentNullException.ThrowIfNull(id);
            ArgumentNullException.ThrowIfNull(text);
            Action = action;
            Id = id;
            Text = text;
            IsChecked = isChecked;
        }
    }
}
