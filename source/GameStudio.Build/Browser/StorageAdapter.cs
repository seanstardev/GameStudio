using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Acornima;
using Acornima.Ast;
using static GameStudio.Build.BuildFiles;

namespace GameStudio.Build
{
    /// <summary>Links the private player modules into the public storage SDK. No JavaScript is executed.</summary>
    internal sealed class StorageAdapter
    {
        private readonly Dictionary<string, (string Name, List<string> Exports)> _linked = new();
        private readonly HashSet<string> _visiting = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> _parts = [];

        internal string Package(string sdk)
        {
            var entry = Link(Path.GetFullPath(Shell + "/player-store.js"));

            var binding = new Parser().ParseModule(sdk).Body.OfType<ImportDeclaration>()
                .Single(item => item.Source.Value == "./player-store.js");

            if (entry.Exports.Contains("openPlayerStore") == false)
                throw new InvalidDataException("Missing player adapter.");

            return sdk[..binding.Start] + "import * as storageValues from './storage-values.js';\n"
                + "const openPlayerStore = (() => {\n" + string.Join('\n', _parts)
                + "\nreturn " + entry.Name + ".openPlayerStore;\n})();" + sdk[binding.End..];
        }

        private (string Name, List<string> Exports) Link(string file)
        {
            if (_linked.TryGetValue(file, out var known))
                return known;

            if (_visiting.Add(file) == false)
                throw new InvalidDataException("Circular player module dependency at " + file);

            var code = Read(file);
            var imports = new List<string>();
            var exports = new List<string>();
            var body = new List<string>();
            foreach (var statement in new Parser().ParseModule(code).Body)
            {
                if (statement is ImportDeclaration import)
                {
                    Bind(import, Path.GetDirectoryName(file)!, imports);
                    continue;
                }

                Node node = statement;
                if (statement is ExportNamedDeclaration export)
                {
                    node = export.Declaration
                        ?? throw new InvalidDataException("Expected a named player declaration.");

                    if (node is VariableDeclaration variables)
                        exports.AddRange(variables.Declarations.Select(item => ((Identifier)item.Id).Name));
                    else if (node is FunctionDeclaration function)
                        exports.Add(function.Id!.Name);
                    else if (node is ClassDeclaration type)
                        exports.Add(type.Id!.Name);
                    else
                        throw new InvalidDataException("Unsupported player export in " + file);
                }

                body.Add(code[node.Start..node.End]);
            }

            var name = "module" + _linked.Count;
            _visiting.Remove(file);
            _linked.Add(file, (name, exports));
            _parts.Add("const " + name + " = (() => {");
            _parts.AddRange(imports);
            _parts.AddRange(body);
            _parts.Add("return {" + string.Join(',', exports) + "};");
            _parts.Add("})();");

            return (name, exports);
        }

        private void Bind(ImportDeclaration import, string directory, List<string> imports)
        {
            var path = Path.GetFullPath(import.Source.Value!, directory);
            if (path == Path.GetFullPath(Shell + "/storage-values.js"))
            {
                var storage = (ImportNamespaceSpecifier)import.Specifiers.Single();
                imports.Add("const " + storage.Local.Name + " = storageValues;");
                return;
            }

            var dependency = Link(path);
            foreach (ImportSpecifier spec in import.Specifiers)
            {
                var member = ((Identifier)spec.Imported).Name;
                if (dependency.Exports.Contains(member) == false)
                    throw new InvalidDataException("Missing player import " + member);

                imports.Add("const " + spec.Local.Name + " = " + dependency.Name + "." + member + ";");
            }
        }
    }
}
