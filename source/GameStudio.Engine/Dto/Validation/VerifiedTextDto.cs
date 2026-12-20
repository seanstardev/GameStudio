using System;

namespace GameStudio.Engine
{
    internal sealed class VerifiedTextDto<T> where T : class
    {
        internal string Input { get; }
        internal T Value { get; }

        internal VerifiedTextDto(string input, T value)
        {
            Input = input
                ?? throw new ArgumentNullException(nameof(input));

            Value = value
                ?? throw new ArgumentNullException(nameof(value));
        }
    }
}
