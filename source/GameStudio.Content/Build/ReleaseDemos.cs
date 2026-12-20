#:property PublishAot=false
#:project ../../GameStudio.Engine/GameStudio.Engine.csproj

using System.Security.Cryptography;
using System.Text.Json;
using GameStudio.Engine;

if (args is ["--pack"])
{
    var bytes = Convert.FromBase64String(Console.In.ReadToEnd());
    Console.Write(Convert.ToBase64String(GameArchive.Pack(bytes)));

    return 0;
}

// Build-only reader. Keep the portable Content assembly independent of Engine.
var releases = new List<object>();
foreach (var project in JsonSerializer.Deserialize<string[]>(Console.In.ReadToEnd())!)
{
    try
    {
        var store = new CheckpointStore(project);
        var selected = store.List().FirstOrDefault(item => item.Tag == "release");
        if (selected == null)
            continue;

        var game = store.ReadStoredGame(selected.Folder);
        var snap = store.ReadPreview(selected.Folder);

        releases.Add(new
        {
            project,
            folder = selected.Folder,
            game = Convert.ToHexStringLower(SHA256.HashData(game)),
            snap = Convert.ToHexStringLower(SHA256.HashData(snap))
        });
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"Cannot export {Path.GetFileName(project)}. {error.Message}");
        return 1;
    }
}

Console.WriteLine(JsonSerializer.Serialize(releases));
return 0;

