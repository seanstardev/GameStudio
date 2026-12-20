using System;
using System.Text.RegularExpressions;

namespace GameStudio.Engine
{
    public sealed class AgentPageDto
    {
        public string AgentId { get; }
        public string WebsiteUrl { get; }
        public string PageUrl { get; }

        public AgentPageDto(string agentId, string websiteUrl, string pageUrl)
        {
            if (agentId == null)
                throw new ArgumentNullException(nameof(agentId));
            if (Regex.IsMatch(agentId, "\\A[A-Za-z0-9_-]{1,64}\\z", RegexOptions.CultureInvariant) == false)
                throw new ArgumentException(
                    "A stable catalog agent ID is required.", nameof(agentId));

            AgentId = agentId;
            WebsiteUrl = Address(websiteUrl, nameof(websiteUrl));
            PageUrl = Address(pageUrl, nameof(pageUrl));
        }

        private static string Address(string value, string parameter)
        {
            if (value == null)
                throw new ArgumentNullException(parameter);
            if (value.Length > 8192 || Uri.TryCreate(value, UriKind.Absolute, out var address) == false
                || address.Scheme != Uri.UriSchemeHttps || address.Host.Length == 0 || address.UserInfo.Length != 0
                || address.AbsoluteUri.Length > 8192)
            {
                throw new ArgumentException(
                    "An absolute HTTPS page without embedded credentials is required (8192 characters maximum).", parameter);
            }

            return address.AbsoluteUri;
        }
    }
}
