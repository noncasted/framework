using System;
using System.Collections.Generic;
using UnityEngine;

namespace Internal;

// The first phase of the generation: the object is scanned, its code is written, the request waits for the reload.
internal static class HierarchyBindingsPreparation
{
    private const string LogTag = "HierarchyBindingsGenerator";

    private static readonly ILog _log = Logs.Of(typeof(HierarchyBindingsPreparation));

    // Code is written separately from triggering compilation: batch regeneration writes all the
    // classes and only then calls Refresh once - otherwise the domain would reload mid-traversal.
    // bindUnchanged = false skips the binding phase when the generated code did not change (Regenerate All:
    // the same code means the same structure, and binding would re-save every prefab). An object that is stale
    // or holds an empty reference is bound anyway.
    public static bool Prepare(
        GameObject root,
        string bindingsName,
        string namespaceName,
        bool isSceneService,
        bool isEntityComponent,
        out bool changed,
        bool bindUnchanged = true)
    {
        changed = false;
        namespaceName ??= string.Empty;

        var typeName = HierarchyBindingsGeneratedTypes.ToTypeName(bindingsName);

        if (string.IsNullOrEmpty(typeName))
        {
            _log.Error("'{Name}' is not a C# identifier.", bindingsName);
            return false;
        }

        if (string.IsNullOrEmpty(namespaceName) == false && CodeIdentifiers.IsNamespace(namespaceName) == false)
        {
            _log.Error("'{Namespace}' is not a C# namespace.", namespaceName);
            return false;
        }

        if (HierarchyBindingsTarget.TryDescribe(root, out var assetPath, out var objectPath, out var isPrefab,
                out var describeError) ==
            false)
        {
            // Editor generator passes Unity Object context so clicking the console entry pings the root object.
#pragma warning disable FWR012
            Debug.LogError($"[{LogTag}] {describeError}", root);
#pragma warning restore FWR012
            return false;
        }

        var errors = new List<string>();
        string code = null;
        string structureHash = null;
        string boundHash = null;
        var emptyReferences = 0;

        using (var target = HierarchyBindingsTarget.OpenForScan(root, assetPath, objectPath, isPrefab,
                   out var openError))
        {
            if (target == null)
            {
                // Editor generator passes Unity Object context so clicking the console entry pings the root object.
#pragma warning disable FWR012
                Debug.LogError($"[{LogTag}] {openError}", root);
#pragma warning restore FWR012
                return false;
            }

            // The node holds references to objects of the loaded contents, so the code is built
            // before they are unloaded.
            var node = Scan(target.Root, typeName, namespaceName, assetPath, isPrefab, isSceneService,
                isEntityComponent, errors);

            if (node != null)
            {
                structureHash = HierarchyBindingsStructure.ComputeHash(node);
                var bound = HierarchyBindingsGeneratedTypes.FindBindings(target.Root, typeName, namespaceName);
                boundHash = bound?.StructureHash;
                emptyReferences = CountEmptyReferences(bound);
                code = HierarchyBindingsCodeGenerator.Build(
                        node,
                        namespaceName,
                        structureHash,
                        isSceneService,
                        isEntityComponent
                    );
            }
        }

        if (code == null)
        {
            // Editor generator passes Unity Object context so clicking the console entry pings the root object.
#pragma warning disable FWR012
            foreach (var error in errors)
                Debug.LogError($"[{LogTag}] {error}", root);
#pragma warning restore FWR012

            return false;
        }

        var folder = HierarchyBindingsPaths.ResolveGeneratedFolder(root, assetPath);
        var filePath = HierarchyBindingsPaths.ToFilePath(folder, typeName);
        var fileConflict = HierarchyBindingsFileConflicts.Find(filePath, typeName, namespaceName);

        if (fileConflict != null)
        {
            // Editor generator passes Unity Object context so clicking the console entry pings the root object.
#pragma warning disable FWR012
            Debug.LogError($"[{LogTag}] {fileConflict}", root);
#pragma warning restore FWR012
            return false;
        }

        // The code is written before the request is queued: a failed write throws and leaves no request waiting
        // for a reload that never comes. Changed means written, so a reload follows.
        CatalogPaths.EnsureFolder(folder);
        changed = GeneratedFile.WriteIfChanged(filePath, code);

        // Same code but a stale hash on the object: an earlier binding failed or never ran (the object was
        // saved with old references). Bind again, otherwise the object never catches up with its code.
        // Same code and the same hash but an empty reference: what it pointed at was replaced by an object of the
        // same name and content (a child turned into a prefab instance), which neither the code nor the hash sees.
        var isBoundStale = boundHash != structureHash || emptyReferences > 0;

        if (emptyReferences > 0)
        {
            // Editor generator passes Unity Object context so clicking the console entry pings the root object.
#pragma warning disable FWR012
            Debug.LogWarning(
                $"[{LogTag}] {typeName} on '{root.name}' in {assetPath} holds {emptyReferences} empty " +
                "references: binding again.", root);
#pragma warning restore FWR012
        }

        if (changed || bindUnchanged || isBoundStale)
        {
            HierarchyBindingsQueue.Enqueue(new HierarchyBindingsRequest
            {
                AssetPath = assetPath,
                ObjectPath = objectPath,
                ObjectNames = HierarchyBindingsTarget.NamePath(root),
                TypeName = typeName,
                Namespace = namespaceName,
                IsPrefabAsset = isPrefab,
                IsSceneService = isSceneService,
                IsEntityComponent = isEntityComponent,
                StructureHash = structureHash
            });
        }

        return true;
    }

    private static int CountEmptyReferences(ObjectBindings bound)
    {
        if (bound == null)
            return 0;

        var empty = new List<string>();
        HierarchyBindingsEmptyReferences.Collect(bound, HierarchyBindingsGeneratedTypes.ResolveGeneratedType(bound),
            empty, new List<string>());
        return empty.Count;
    }

    private static HierarchyBindingsNode Scan(
        GameObject root,
        string typeName,
        string namespaceName,
        string assetPath,
        bool isPrefab,
        bool isSceneService,
        bool isEntityComponent,
        List<string> errors)
    {
        if (ValidateLayer(root, typeName, namespaceName, assetPath, errors) == false)
            return null;

        var layer = HierarchyBindingsLayer.Resolve(assetPath, isPrefab);
        return HierarchyBindingsScanner.Scan(root, typeName, layer, errors, isSceneService, isEntityComponent);
    }

    // Bindings already on the object under this name are regenerated only in the asset where they
    // were declared. Base bindings seen from a variant would otherwise be written into the variant as
    // overrides of every reference, and prefab bindings seen from a scene - as overrides of the instance.
    private static bool ValidateLayer(
        GameObject root,
        string typeName,
        string namespaceName,
        string assetPath,
        List<string> errors)
    {
        foreach (var bindings in root.GetComponents<ObjectBindings>())
        {
            if (HierarchyBindingsGeneratedTypes.IsGeneratedAs(bindings, typeName, namespaceName) == false)
                continue;

            var declaringAsset = HierarchyBindingsLayer.ResolveDeclaringAsset(bindings, assetPath);

            if (declaringAsset == assetPath)
                continue;

            errors.Add($"{typeName} on '{root.name}' is declared in {declaringAsset}. Open it and regenerate there.");
            return false;
        }

        return true;
    }
}
