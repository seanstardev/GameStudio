using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Avalonia.Controls;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GameStudio.App.NativeUiTests
{
    // Discover current source instead of maintaining a hand-picked list of button captions.
    internal static class ButtonSourceChecks
    {
        private static readonly Type Icons = Assembly.Load("GameStudio.App").GetType("GameStudio.App.StudioIcons")!;
        private static readonly Type Style = Icons.Assembly.GetType("GameStudio.App.ActionButtonStyle")!;

        private static readonly Dictionary<string, string> Glyphs = Icons.GetFields()
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .ToDictionary(field => field.Name, field => (string)field.GetRawConstantValue()!);

        private static readonly Lazy<IReadOnlyList<SourceButtonCaseDto>> Cases = new(Discover);

        internal static WrapPanel Gallery(string mode)
        {
            var gallery = new WrapPanel { ItemWidth = 320, ItemHeight = 48 };
            foreach (var item in Cases.Value)
            {
                object content = item.Icon.Length == 0
                    ? item.Caption
                    : (Control)Icons.GetMethod("Label")!.Invoke(null,
                        new object[] { item.Caption, item.Icon, item.Size, 8.0 })!;

                var button = new Button { Content = content, Height = 32 };
                if (mode != "default")
                    Style.GetMethod(mode == "compact"
                        ? "Compact"
                        : "Regular")!.Invoke(null, new object[] { button });

                ToolTip.SetTip(button, item.Source);
                gallery.Children.Add(button);
            }

            return gallery;
        }

        private static IReadOnlyList<SourceButtonCaseDto> Discover()
        {
            CheckNestedViews();
            var app = Path.Combine(FixtureFolders.Checkout, "source", "GameStudio.App");
            var inputs = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "app-sources.txt"));
            var (inventory, cases) = Analyse(ReadSources(app, inputs));

            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "button-source-inventory.json"), JsonSerializer.Serialize(inventory,
                new JsonSerializerOptions { WriteIndented = true }));

            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "button-source-pairings.json"), JsonSerializer.Serialize(cases,
                new JsonSerializerOptions { WriteIndented = true }));

            Console.WriteLine($"SOURCE: {inventory.Count} button construction sites across {inventory.Select(item => item.File).Distinct().Count()} files; {cases.Count} source icon/caption variants. Rich bodies and data-bound labels retain their actual-view layout tests.");

            return cases.DistinctBy(item => (item.Caption, item.Icon, item.Size)).ToArray();
        }

        private static SyntaxTree[] ReadSources(string root, IEnumerable<string> inputs)
        {
            var files = ProductionFiles(root)
                .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
                .Order(StringComparer.Ordinal).ToArray();

            var compiled = inputs.Select(path => path.Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
            if (files.SequenceEqual(compiled) == false)
            {
                var differences = files.Except(compiled).Concat(compiled.Except(files));

                throw new InvalidDataException(
                    "Button sources disagree with the App build. Rebuild NativeUi and check " + string.Join(", ", differences));
            }

            return files.Select(file => CSharpSyntaxTree.ParseText(
                File.ReadAllText(Path.Combine(root, file)), path: "source/GameStudio.App/" + file)).ToArray();
        }

        private static IEnumerable<string> ProductionFiles(string root)
        {
            foreach (var file in Directory.EnumerateFiles(root, "*.cs"))
                yield return file;

            foreach (var directory in new DirectoryInfo(root).EnumerateDirectories())
            {
                if (directory.Name is "bin" or "obj" or "artifacts" or ".Test" or ".Tools"
                    || directory.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    continue;

                foreach (var file in ProductionFiles(directory.FullName))
                    yield return file;
            }
        }

        private static void CheckNestedViews()
        {
            var root = Path.Combine(AppContext.BaseDirectory, "buttons-" + Guid.NewGuid().ToString("N"));

            try
            {
                const string first = "Views/Open/View.cs";
                const string second = "Views/Save/View.cs";
                Write(first, """using Avalonia.Controls; class OpenView { Button Open = new() { Content = "Open" }; }""");
                Write(second, """
                    using Avalonia.Controls;
                    namespace GameStudio.App;
                    class SaveButton : Button {}
                    class SaveView { Button Save = new SaveButton { Content = StudioIcons.Label("Save", StudioIcons.Chevron, 16) }; }
                    """);

                foreach (var folder in new[] { ".Test", ".Tools", "bin", "obj", "artifacts" })
                    Write(folder + "/View.cs", File.ReadAllText(Path.Combine(root, first)));

                var (sites, cases) = Analyse(ReadSources(root, [first, second]));
                if (sites.Count != 2 || cases.Count != 2
                    || sites[0].File != "source/GameStudio.App/" + first || sites[0].Type != "Button"
                    || sites[1].File != "source/GameStudio.App/" + second || sites[1].Type != "SaveButton"
                    || cases[0].Source != sites[0].File || cases[0].Caption != "Open"
                    || cases[1].Source != sites[1].File + ":4" || cases[1].Caption != "Save" || cases[1].Icon != Glyphs["Chevron"])
                    throw new InvalidOperationException(
                        "Nested button sources lost a construction site, path or caption pairing.");

                try
                {
                    ReadSources(root, [first]);
                }
                catch (InvalidDataException error) when (error.Message.Contains(second, StringComparison.Ordinal))
                {
                    return;
                }

                throw new InvalidOperationException(
                    "The missing nested button source was not reported.");
            }
            finally
            {
                FixtureFolders.Delete(root);
            }

            void Write(string relative, string text)
            {
                var path = Path.Combine(root, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, text);
            }
        }

        private static (List<SourceButtonSiteDto> Inventory, List<SourceButtonCaseDto> Cases) Analyse(SyntaxTree[] trees)
        {
            var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")
                ?? throw new InvalidOperationException("Runtime references are unavailable.")).Split(Path.PathSeparator);

            var references = platform.Concat(Directory.GetFiles(AppContext.BaseDirectory, "*.dll"))
                .Where(file => Path.GetFileName(file) is not ("GameStudio.App.dll" or "NativeUi.dll"))
                .Distinct(StringComparer.OrdinalIgnoreCase).Select(file => MetadataReference.CreateFromFile(file));

            var compilation = CSharpCompilation.Create("GameStudio.App", trees, references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            // The app generates this partial class under obj. Give Roslyn the exact
            // compiled constants so it can resolve real button/icon pairings.
            var constants = Glyphs.Select(pair => $"public const string {pair.Key} = {JsonSerializer.Serialize(pair.Value)};");
            var declarations = string.Join(Environment.NewLine, constants);

            compilation = compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText(
                $"namespace GameStudio.App {{ internal static partial class StudioIcons {{ {declarations} }} }}"));

            var callers = new Dictionary<ISymbol, List<SourceCallDto>>(SymbolEqualityComparer.Default);
            foreach (var tree in trees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var node in tree.GetRoot().DescendantNodes())
                {
                    var arguments = node switch
                    {
                        InvocationExpressionSyntax call => call.ArgumentList.Arguments,
                        BaseObjectCreationExpressionSyntax creation => creation.ArgumentList?.Arguments,
                        _ => null
                    };

                    if (arguments.HasValue == false || model.GetSymbolInfo(node).Symbol is not IMethodSymbol method)
                        continue;
                    if (callers.TryGetValue(method, out var sites) == false)
                        callers.Add(method, sites = new List<SourceCallDto>());
                    sites.Add(new SourceCallDto(model, arguments.Value));
                }
            }

            var inventory = new List<SourceButtonSiteDto>();
            var cases = new List<SourceButtonCaseDto>();
            foreach (var tree in trees)
            {
                var source = tree.GetRoot();
                var model = compilation.GetSemanticModel(tree);
                foreach (var creation in source.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>())
                {
                    var type = model.GetTypeInfo(creation).Type as INamedTypeSymbol;
                    var parent = type;
                    while (parent != null && parent.ToDisplayString() != "Avalonia.Controls.Button")
                        parent = parent.BaseType;
                    if (parent == null)
                        continue;

                    inventory.Add(new SourceButtonSiteDto(tree.FilePath, creation.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                        type!.Name, creation.Initializer?.Expressions.OfType<AssignmentExpressionSyntax>()
                            .FirstOrDefault(field => field.Left.ToString() == "Content")?.Right.ToString()
                            ?? "Factory/subclass content"));

                    var label = creation.Initializer?.Expressions.OfType<AssignmentExpressionSyntax>()
                        .FirstOrDefault(field => field.Left.ToString() == "Content")?.Right as LiteralExpressionSyntax;

                    if (label?.IsKind(SyntaxKind.StringLiteralExpression) == true && label.Token.ValueText.Length > 0)
                        cases.Add(new SourceButtonCaseDto(tree.FilePath, label.Token.ValueText, "", 0));

                    if (type!.Name is "ConfirmationButtonView" or "StudioDropdownView"
                        && creation.ArgumentList?.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax title
                        && title.IsKind(SyntaxKind.StringLiteralExpression))
                    {
                        var arguments = creation.ArgumentList.Arguments;

                        var iconIndex = type.Name == "ConfirmationButtonView"
                            ? 1
                            : 3;

                        var key = arguments.Count > iconIndex
                            ? arguments[iconIndex].Expression.ToString().Replace("StudioIcons.", "", StringComparison.Ordinal)
                            : "";

                        var glyph = Glyphs.GetValueOrDefault(key)
                            ?? (type.Name == "StudioDropdownView"
                                ? Glyphs["Chevron"]
                                : "");

                        var size = type.Name == "ConfirmationButtonView" && arguments.Count > 2
                            && double.TryParse(arguments[2].Expression.ToString(), out var explicitSize)
                                ? explicitSize
                                : type.Name == "ConfirmationButtonView"
                                    ? 15
                                    : 16;

                        cases.Add(new SourceButtonCaseDto(tree.FilePath, title.Token.ValueText, glyph, size));
                    }

                }

                foreach (var call in source.DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    if (call.Expression is not MemberAccessExpressionSyntax member || member.Expression.ToString() != "StudioIcons"
                        || member.Name.Identifier.ValueText != "Label")
                        continue;

                    var arguments = call.ArgumentList.Arguments;

                    var caption = arguments[0].Expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression)
                        ? literal.Token.ValueText
                        : "Dynamic caption";

                    var resolved = ResolveGlyphs(arguments[1].Expression, model, 0).Distinct().ToArray();

                    var icons = resolved.Length > 0
                        ? resolved
                        : Glyphs.Values.ToArray();

                    var size = arguments.Count > 2 && double.TryParse(arguments[2].Expression.ToString(), out var number)
                        ? number
                        : 16;

                    var location = tree.FilePath + ":" + (call.GetLocation().GetLineSpan().StartLinePosition.Line + 1);
                    foreach (var glyph in icons)
                        cases.Add(new SourceButtonCaseDto(location, caption, glyph, size));
                }
            }
            IEnumerable<string> ResolveGlyphs(ExpressionSyntax expression, SemanticModel model, int depth)
            {
                if (depth > 5)
                    yield break;
                if (model.GetConstantValue(expression) is { HasValue: true, Value: string value })
                {
                    if (Glyphs.ContainsValue(value) || value.TrimStart().StartsWith("M", StringComparison.OrdinalIgnoreCase))
                        yield return value;
                    yield break;
                }
                if (expression is ConditionalExpressionSyntax conditional)
                {
                    foreach (var glyph in ResolveGlyphs(conditional.WhenTrue, model, depth + 1)
                        .Concat(ResolveGlyphs(conditional.WhenFalse, model, depth + 1)))
                        yield return glyph;
                    yield break;
                }
                var symbol = model.GetSymbolInfo(expression).Symbol;
                if (symbol is IParameterSymbol parameter && parameter.ContainingSymbol is IMethodSymbol owner)
                {
                    if (callers.TryGetValue(owner, out var sites))
                    {
                        foreach (var site in sites.Where(site => site.Arguments.Count > parameter.Ordinal))
                        {
                            foreach (var glyph in ResolveGlyphs(site.Arguments[parameter.Ordinal].Expression, site.Model, depth + 1))
                                yield return glyph;
                        }
                    }
                }
                if (symbol is IMethodSymbol method)
                {
                    foreach (var reference in method.DeclaringSyntaxReferences)
                    {
                        var declaration = reference.GetSyntax();
                        var returnModel = compilation.GetSemanticModel(declaration.SyntaxTree);
                        foreach (var returned in declaration.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
                        {
                            if (returnModel.GetConstantValue(returned) is { HasValue: true, Value: string glyph }
                                && Glyphs.ContainsValue(glyph))
                                yield return glyph;
                        }
                    }
                }
            }

            if (inventory.Count == 0 || cases.Count == 0)
                throw new InvalidOperationException(
                    "Source button discovery produced empty coverage.");

            return (inventory, cases);
        }

        private sealed record SourceCallDto(SemanticModel Model, SeparatedSyntaxList<ArgumentSyntax> Arguments);
        private sealed record SourceButtonCaseDto(string Source, string Caption, string Icon, double Size);
        private sealed record SourceButtonSiteDto(string File, int Line, string Type, string Content);
    }
}
