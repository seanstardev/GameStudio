using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using GameStudio.Engine;

namespace GameStudio.EngineTests
{
    internal static class ContractChecks
    {
        internal static void Run()
        {
            var assembly = typeof(ProjectSession).Assembly;
            var target = assembly.GetCustomAttribute<TargetFrameworkAttribute>();

            Program.Check(target?.FrameworkName == ".NETStandard,Version=v2.0", "Production engine is actually built for .NET Standard 2.0");
            var references = assembly.GetReferencedAssemblies().Select(item => item.Name!).ToArray();

            Program.Check(references.Contains("GameStudio.Core"), "Engine uses existing response owner");
            Program.Check(references.All(name => name is "netstandard" or "System.Text.Json" or "System.Text.Encodings.Web" or "System.Memory"
                or "GameStudio.Core" or "GameStudio.History"), "Engine portable assembly references: " + string.Join(", ", references));

            Program.Check(!references.Contains("Acornima") && !references.Contains("FracturedJson"),
                "Module validation and Data formatting have no native fallback");

            var nativeImports = assembly.GetTypes().SelectMany(type => type.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                .Where(method => method.GetCustomAttribute<DllImportAttribute>() != null).ToArray();

            Program.Check(nativeImports.Length == 0, "Engine contains no P/Invoke entry points");

            foreach (var type in assembly.GetExportedTypes().Where(type => type.Name.EndsWith("Dto", StringComparison.Ordinal)))
            {
                Program.Check(type.IsSealed, "Published DTO is sealed: " + type.Name);
                Program.Check(type.GetProperties().All(property => property.SetMethod?.IsPublic != true), "Published DTO has no public setters: " + type.Name);
                Program.Check(type.GetFields().All(field => field.IsLiteral || field.IsInitOnly), "Published DTO has no mutable public fields: " + type.Name);
            }

            Program.Check(!assembly.GetManifestResourceNames().Contains("GameStudio.Engine.Runtime.loader.js"),
                "The portable Engine does not embed a second loader");
            var game = ContainerChecks.Fixture();
            var html = ContainerCodec.WriteUncached(game);

            Program.Check(html.Contains("async function decodeCatalog("), "JavaScript publisher embeds the maintained runtime decoder");
            var bridge = ContainerCodec.Bridge;

            try
            {
                ContainerCodec.Bridge = null;
                Program.Expect<System.IO.IOException>(() => ContainerCodec.Write(game));
                Program.Expect<System.IO.IOException>(() => ContainerCodec.WriteUncached(game));
            }
            finally
            {
                ContainerCodec.Bridge = bridge;
            }
        }
    }
}
