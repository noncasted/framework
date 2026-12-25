using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Internal;

public static class ColorGenerator
{
    public static string GeneratedFolder => FrameworkSettings.Content("Runtime/Catalogues/Colors");

    private const string GeneratedFileName = "Colors.cs";

    private static readonly ILog _log = Logs.Of(typeof(ColorGenerator));

    // The path is repeated by ColorCatalog.Refresh (runtime assembly).
    [MenuItem(FrameworkMenu.Codegen + "Colors", priority = FrameworkMenu.TrailingPriority)]
    public static void Generate()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        if (EditorApplication.isCompiling)
            return;

        if (EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += Generate;
            return;
        }

        if (HasCatalog() == false)
        {
            DeleteStale();
            _log.Info("Colors skipped: the project has no ColorCatalog asset.");
            return;
        }

        GenerateNow();
    }

    // The catalogue is optional: a project without a ColorCatalog asset has no Colors class.
    public static bool HasCatalog()
    {
        return AssetDatabase.FindAssets("t:ColorCatalog").Length > 0;
    }

    public static void DeleteStale()
    {
        var path = $"{GeneratedFolder}/{GeneratedFileName}";

        if (AssetDatabase.DeleteAsset(path))
            _log.Info("Deleted stale file: {Path}", path);
    }

    // Synchronous run for Tools/Framework/Codegen/Regenerate All, which checks Play mode and compilation itself.
    public static void GenerateNow()
    {
        var guids = AssetDatabase.FindAssets("t:ColorCatalog");

        if (guids.Length == 0)
            throw new InvalidOperationException("[ColorGenerator] ColorCatalog asset is missing");

        if (guids.Length != 1)
            throw new InvalidOperationException(
                $"[ColorGenerator] Expected exactly one ColorCatalog, found {guids.Length}");

        var path = AssetDatabase.GUIDToAssetPath(guids[0]);
        var catalog = AssetDatabase.LoadAssetAtPath<ColorCatalog>(path);

        if (catalog == null)
            throw new InvalidOperationException($"[ColorGenerator] Failed to load ColorCatalog at {path}");

        Generate(catalog);
    }

    public static void Generate(ColorCatalog catalog)
    {
        if (catalog == null)
            throw new ArgumentNullException(nameof(catalog));

        var source = BuildSource(catalog, out var groupCount);
        CatalogPaths.EnsureFolder(GeneratedFolder);
        GeneratedFile.WriteIfChanged($"{GeneratedFolder}/{GeneratedFileName}", source);
        _log.Info("Generated {Groups} color group(s).", groupCount);
    }

    internal static string BuildSource(ColorCatalog catalog, out int groupCount)
    {
        var groups = BuildGroups(catalog);
        groupCount = groups.Count;
        return BuildColorsClass(groups);
    }

    private static List<ColorGroupDefinition> BuildGroups(ColorCatalog catalog)
    {
        var groups = new List<ColorGroupDefinition>();
        var usedGroupNames = new HashSet<string>(StringComparer.Ordinal);
        var sourceGroups = catalog.Groups;

        if (sourceGroups == null)
            throw new InvalidOperationException("[ColorGenerator] ColorCatalog Groups list is null.");

        for (var i = 0; i < sourceGroups.Count; i++)
        {
            var source = sourceGroups[i];

            if (source == null)
                throw new InvalidOperationException($"[ColorGenerator] Color group at index {i} is null.");

            var groupName = ToIdentifier(source.Name);

            if (string.IsNullOrEmpty(groupName))
                throw new InvalidOperationException($"[ColorGenerator] Color group name is empty at index {i}.");

            if (usedGroupNames.Add(groupName) == false)
                throw new InvalidOperationException($"[ColorGenerator] Duplicate color group identifier '{groupName}' at index {i}.");

            var group = new ColorGroupDefinition(groupName, groupName + "Colors");

            if (source.Entries != null)
            {
                var usedEntryNames = new HashSet<string>(StringComparer.Ordinal);

                for (var entryIndex = 0; entryIndex < source.Entries.Count; entryIndex++)
                {
                    var entry = source.Entries[entryIndex];

                    if (entry == null)
                        throw new InvalidOperationException($"[ColorGenerator] Color entry at index {entryIndex} in group '{groupName}' is null.");

                    var entryName = ToIdentifier(entry.Name);

                    if (string.IsNullOrEmpty(entryName))
                        throw new InvalidOperationException($"[ColorGenerator] Color entry name is empty at index {entryIndex} in group '{groupName}'.");

                    if (usedEntryNames.Add(entryName) == false)
                        throw new InvalidOperationException($"[ColorGenerator] Duplicate color identifier '{entryName}' at index {entryIndex} in group '{groupName}'.");

                    group.AddEntry(new ColorEntryDefinition(entryName, entry.Value));
                }
            }

            if (group.Entries.Count == 0)
                continue;

            group.SortEntries();
            groups.Add(group);
        }

        groups.Sort((left, right) => string.Compare(left.Name, right.Name, StringComparison.Ordinal));
        return groups;
    }

    private static string BuildColorsClass(IReadOnlyList<ColorGroupDefinition> groups)
    {
        var builder = new StringBuilder();
        builder.AppendLine("// <auto-generated/>");
        builder.AppendLine("// Auto-generated by ColorGenerator. Do not edit manually.");
        builder.AppendLine("using Unity.Scripting.LifecycleManagement;");

        if (groups.Count > 0)
        {
            builder.AppendLine("using UnityEngine;");
        }

        builder.AppendLine();

        builder.AppendLine("namespace Internal {");
        builder.AppendLine("    [NoAutoStaticsCleanup]");
        builder.AppendLine("    public static class Colors {");

        var members = new IdentifierScope("Colors", Array.Empty<string>());

        foreach (var group in groups)
        {
            members.Declare(group.Name, $"Color group '{group.Name}'");
            builder.AppendLine($"        public static readonly {group.ClassName} {group.Name} = new();");
        }

        builder.AppendLine("    }");

        foreach (var group in groups)
        {
            builder.AppendLine();
            builder.AppendLine($"    public sealed class {group.ClassName} {{");

            var entries = new IdentifierScope(group.ClassName, CodeIdentifiers.InheritedMembers(typeof(object)));

            foreach (var entry in group.Entries)
            {
                entries.Declare(entry.Name, $"Color group '{group.Name}'");
                builder.AppendLine($"        public readonly Color {entry.Name} = {FormatColor(entry.Value)};");
            }

            builder.AppendLine("    }");
        }

        builder.AppendLine("}");
        return builder.ToString();
    }

    private static string FormatColor(Color color)
    {
        return
            $"new Color({FormatFloat(color.r)}, {FormatFloat(color.g)}, {FormatFloat(color.b)}, {FormatFloat(color.a)})";
    }

    private static string FormatFloat(float value)
    {
        if (value == 0f)
            return "0f";

        if (value == 1f)
            return "1f";

        return value.ToString("R", CultureInfo.InvariantCulture) + "f";
    }

    public static string ToIdentifier(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        var builder = new StringBuilder(name.Length);
        var startWord = true;

        foreach (var character in name)
        {
            if (char.IsLetterOrDigit(character) == false)
            {
                startWord = true;
                continue;
            }

            if (startWord)
            {
                builder.Append(char.ToUpperInvariant(character));
                startWord = false;
                continue;
            }

            builder.Append(character);
        }

        if (builder.Length == 0)
            return string.Empty;

        if (char.IsDigit(builder[0]))
            return "C" + builder;

        return builder.ToString();
    }

    private sealed class ColorGroupDefinition
    {
        public ColorGroupDefinition(string name, string className)
        {
            Name = name;
            ClassName = className;
        }

        private readonly List<ColorEntryDefinition> _entries = new();

        public string Name { get; }
        public string ClassName { get; }
        public IReadOnlyList<ColorEntryDefinition> Entries => _entries;

        public void AddEntry(ColorEntryDefinition entry)
        {
            _entries.Add(entry);
        }

        public void SortEntries()
        {
            _entries.Sort((left, right) => string.Compare(left.Name, right.Name, StringComparison.Ordinal));
        }
    }

    private sealed class ColorEntryDefinition
    {
        public ColorEntryDefinition(string name, Color value)
        {
            Name = name;
            Value = value;
        }

        public string Name { get; }
        public Color Value { get; }
    }
}