using System;

namespace GameStudio.App
{
    /// <summary>Distinguishes agent pages from the trusted Studio origin when routing browser operations.</summary>
    internal static class BrowserSourcePolicy
    {
        public static bool IsAiSource(string? source)
        {
            return Uri.TryCreate(source, UriKind.Absolute, out var uri)
                && uri.Scheme == "https" && uri.UserInfo.Length == 0
                && uri.Host is "chatgpt.com" or "gemini.google.com" or "claude.ai"
                    or "aistudio.google.com" or "arena.ai"
                    or "chat.qwen.ai" or "qwen.ai"
                    or "grok.com" or "copilot.microsoft.com" or "copilot.com" or "m365.cloud.microsoft"
                    or "chat.deepseek.com"
                    or "kimi.ai" or "www.kimi.ai" or "kimi.com" or "www.kimi.com"
                    or "agent.minimax.io" or "meta.ai" or "www.meta.ai"
                    or "chat.z.ai";
        }

        public static bool IsStudioSource(Uri expected, string source)
        {
            ArgumentNullException.ThrowIfNull(expected);

            return expected.IsAbsoluteUri && expected.Scheme == "https"
                && expected.Host.StartsWith("studio-", StringComparison.Ordinal)
                && expected.Host.EndsWith(".invalid", StringComparison.Ordinal)
                && Guid.TryParseExact(expected.Host.Substring(7, expected.Host.Length - 15), "N", out _)
                && expected.IsDefaultPort && expected.UserInfo.Length == 0
                && Uri.TryCreate(source, UriKind.Absolute, out var uri)
                && uri.GetLeftPart(UriPartial.Authority) == expected.GetLeftPart(UriPartial.Authority)
                && uri.UserInfo.Length == 0 && uri.AbsolutePath == "/index.html";
        }
    }
}
