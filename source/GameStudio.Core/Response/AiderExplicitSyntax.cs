using System;

namespace GameStudio.Core.Response
{
    /// <summary>Recognises the explicit Aider envelope before the patch body is parsed.</summary>
    public static class AiderExplicitSyntax
    {
        public const string Header = "GAMESTUDIO_PATCH_FORMAT:aider-explicit";

        public static bool LooksLike(string text)
        {
            if (text == null)
                throw new ArgumentNullException(nameof(text));

            foreach (var line in PatchResponse.Normalize(text).Split('\n'))
            {
                var value = line.Trim();
                if (value.Length == 0 || value.StartsWith("```", StringComparison.Ordinal))
                    continue;

                return value.StartsWith("GAMESTUDIO_PATCH_FORMAT:", StringComparison.Ordinal);
            }

            return false;
        }
    }
}
