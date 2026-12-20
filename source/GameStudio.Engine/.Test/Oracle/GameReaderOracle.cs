using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    // One base64 image per line. Never navigate to or run fixture content.
    internal static class GameReaderOracle
    {
        internal static void Run(bool rebuild = false)
        {
            while (Console.ReadLine() is { } line)
            {
                var bytes = Convert.FromBase64String(line);

                if (rebuild)
                    Console.WriteLine(Rebuild(bytes));
                else
                    Console.WriteLine(JsonSerializer.Serialize(Inspect(bytes)));
            }
        }

        private static string Rebuild(byte[] bytes)
        {
            try
            {
                var game = ContainerCodec.Read(new UTF8Encoding(false, true).GetString(bytes));
                var html = ContainerCodec.WriteUncached(game);

                return Convert.ToBase64String(Encoding.UTF8.GetBytes(html));
            }
            catch (PatchRejectedException error)
            {
                return "rejected:" + error.Diagnostic.Path;
            }
            catch (InvalidDataException)
            {
                return "invalid";
            }
        }

        private static object Inspect(byte[] bytes)
        {
            var stage = "open";

            try
            {
                var game = ContainerCodec.Read(new UTF8Encoding(false, true).GetString(bytes));

                stage = "data";

                var data = AuthoredDocumentStore.List(game).Select(record => new
                {
                    key = record.Key,
                    revision = record.Revision
                }).ToArray();

                var inventory = game.Resources.Select(entry => new
                {
                    uid = entry.Uid,
                    path = entry.Path,
                    mediaType = entry.MediaType,
                    hash = ContentIdentity.Hash(Encoding.UTF8.GetBytes(entry.Text))
                }).ToArray();

                return new
                {
                    hash = ContentIdentity.Hash(bytes),
                    gameUid = game.GameUid,
                    inventory,
                    data
                };
            }
            catch (Exception error) when (error is InvalidDataException or JsonException or ArgumentException or FormatException)
            {
                return new { error = stage };
            }
        }
    }
}
