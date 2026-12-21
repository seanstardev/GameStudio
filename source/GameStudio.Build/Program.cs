using System;
using System.IO;
using static GameStudio.Build.BuildFiles;

namespace GameStudio.Build
{
    /// <summary>MSBuild invokes this tool from source, with project-specific absolute output paths.</summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length != 2 || Directory.Exists(BuildRoot) == false)
                    throw new ArgumentException("Run from source with an operation and output path.");

                var path = Path.GetFullPath(args[1]);
                switch (args[0])
                {
                    case "api":
                        Write(path, new BrowserLibrary().Api);
                        break;
                    case "explorer":
                        Write(path, ExplorerPage.Generate());
                        break;
                    case "app":
                        Write(Path.Combine(path, "StudioIcons.g.cs"), new Artwork().NativeIcons());
                        Write(Path.Combine(path, "engine-bridge.html"), ShellPage.Bridge());
                        var template = Read(BuildRoot + "/Highlighting/resource-preview.html");
                        Write(Path.Combine(path, "resource-preview.html"), template.Replace("/* worker */", Quote(BrowserLibrary.Worker())));
                        break;
                    case "icons":
                        WindowsIcons.Generate(path);
                        break;
                    case "content":
                        new ContentPackage().Generate(path);
                        break;
                    case "shell":
                        Write(path, ShellPage.Editor(new Artwork()));
                        break;
                    default:
                        throw new ArgumentException("Unknown build operation " + args[0]);
                }

                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("GameStudio.Build error: " + error.Message);

                return 1;
            }
        }
    }
}
