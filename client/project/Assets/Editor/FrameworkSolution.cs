using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEditor;
using UnityEngine;

namespace Internal.Editor
{
    public static class FrameworkSolution
    {
        [InitializeOnLoadMethod]
        private static void OnReload()
        {
            // Batch tests also run in a partial checkout without the backend.
            if (!Application.isBatchMode)
                Generate();
        }

        [MenuItem("Tools/Framework/Regenerate Rider Solution")]
        public static void Generate()
        {
            var assets = Application.dataPath;
            var project = Path.GetDirectoryName(assets);
            var root = Path.GetFullPath("../..", project);
            var solution = XElement.Load(Path.Combine(root, "framework.slnx"));

            // In the Unity root Rider applies legacy Unity language detection even to backend projects.
            // Link just the SDK inputs under Rider/Library/MSBuild. Each solution needs its own obj and bin.
            var rider = Path.Combine(project, "Rider");
            LinkPackageSettings(project, rider);
            string ProjectPath(string path) => Path.GetRelativePath(rider, path).Replace('\\', '/');

            foreach (var entry in solution.Descendants("Project"))
            {
                var path = entry.Attribute("Path");
                path.Value = ProjectPath(Path.GetFullPath(path.Value, root));
            }

            // Unity's own solution can be filtered to the last player build, omitting editor and test projects.
            var packages = XElement.Load(Path.Combine(rider,
                "Library/MSBuild/GeneratedPropsTargets/EntryPoint/PackageProjectReferences.targets"));
            var projects = packages.Descendants("ProjectReference")
                .Where(reference => (bool?)reference.Element("IsLocalPackage") == true)
                .Select(reference => Path.GetFullPath(reference.Attribute("Include").Value, project))
                .Concat(Directory.EnumerateFiles(assets, "*.gen.csproj", SearchOption.AllDirectories))
                .OrderBy(ProjectPath, StringComparer.Ordinal);

            foreach (var group in projects.GroupBy(path => SolutionFolder(Path.GetRelativePath(root, path))))
            {
                solution.Add(new XElement("Folder", new XAttribute("Name", group.Key),
                    group.Select(path => new XElement("Project", new XAttribute("Path", ProjectPath(path))))));
            }

            var output = Path.Combine(rider, "framework-all.slnx");
            var contents = solution + Environment.NewLine;
            if (!File.Exists(output) || File.ReadAllText(output) != contents)
                File.WriteAllText(output, contents);
        }

        // Unity writes package identity, version defines and IL postprocessor imports per assembly.
        private static void LinkPackageSettings(string project, string rider)
        {
            const string obj = "Library/MSBuild/obj";
            foreach (var directory in Directory.EnumerateDirectories(Path.Combine(project, obj)))
            {
                var source = Path.Combine(directory, "Generated");
                if (!Directory.Exists(source))
                    continue;

                var destination = Path.Combine(rider, obj, Path.GetFileName(directory));
                var link = Path.Combine(destination, "Generated");
                if (Directory.Exists(link))
                    continue;

                Directory.CreateDirectory(destination);
                Directory.CreateSymbolicLink(link, Path.GetRelativePath(destination, source));
            }
        }

        private static string SolutionFolder(string path)
        {
            var parts = path.Split(Path.DirectorySeparatorChar);
            if (parts[0] != "client")
                return "/client/shared/";

            return parts[1] switch
            {
                "modules" or "platforms" => $"/client/{parts[1]}/{parts[2]}/",
                _ => $"/client/{parts[1]}/"
            };
        }
    }
}
