using System;

namespace GameStudio.App
{
    internal sealed record PatchLineDto
    {
        public string Text { get; }
        public string Instruction { get; }

        public PatchLineDto(string text, string instruction)
        {
            ArgumentNullException.ThrowIfNull(text);
            ArgumentNullException.ThrowIfNull(instruction);
            Text = text;
            Instruction = instruction;
        }
    }
}
