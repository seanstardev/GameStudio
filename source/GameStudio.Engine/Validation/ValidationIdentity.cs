using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace GameStudio.Engine
{
    /// <summary>Computes the identities used to decide when validation results can be reused.</summary>
    internal static class ValidationIdentity
    {
        // Process-local receipts cannot survive a binary/policy change. Keep modes/context in each key too.
        internal const string Policy = "engine-validation-v2/js";

        internal static string Text(string domain, string text)
            => Policy + "/" + domain + ":" + ContentIdentity.Hash(Encoding.UTF8.GetBytes(text));

        internal static string Resource(GameResourceDto resource)
        {
            var identity = new StringBuilder();
            Field(identity, resource.Path);
            Field(identity, resource.MediaType);
            Field(identity, Text("content", resource.Text));

            return Text("resource", identity.ToString());
        }

        internal static string Project(IEnumerable<string> resourceKeys)
        {
            var identity = new StringBuilder();

            foreach (var key in resourceKeys)
                Field(identity, key);

            return Text("module-project", identity.ToString());
        }

        internal static bool SameResource(GameResourceDto left, GameResourceDto right)
            => left.Path == right.Path && left.MediaType == right.MediaType && left.Text == right.Text;

        internal static long ResourceBytes(GameResourceDto resource)
            => 512L + resource.Path.Length * 2L + resource.MediaType.Length * 2L + resource.Uid.Length * 2L
                + resource.Text.Length * 4L + resource.Lines.Count * 32L;

        private static void Field(StringBuilder target, string value)
        {
            target.Append(value.Length.ToString(CultureInfo.InvariantCulture));
            target.Append(':');
            target.Append(value);
        }
    }
}
