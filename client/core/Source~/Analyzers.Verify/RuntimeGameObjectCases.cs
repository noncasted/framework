using System;
using Microsoft.CodeAnalysis;

namespace Framework.Analyzers.Verify;

// FWR013: runtime new GameObject, GameObject.Find*, Object.FindObject*, Resources.Load* (client runtime only).
internal static class RuntimeGameObjectCases
{
    public static void Run(Harness harness)
    {
        var unityRef = Harness.Library("UnityEngine.CoreModule", """
            namespace UnityEngine
            {
                public class Object
                {
                    public static T FindObjectOfType<T>() where T : Object => null;
                    public static T[] FindObjectsOfType<T>() where T : Object => null;
                    public static T FindFirstObjectByType<T>() where T : Object => null;
                    public static T FindAnyObjectByType<T>() where T : Object => null;
                    public static T[] FindObjectsByType<T>() where T : Object => null;
                    public static T Instantiate<T>(T original) where T : Object => original;
                }
                public class GameObject : Object
                {
                    public GameObject() { }
                    public GameObject(string name) { }
                    public static GameObject Find(string name) => null;
                    public static GameObject FindWithTag(string tag) => null;
                    public static GameObject FindGameObjectWithTag(string tag) => null;
                    public static GameObject[] FindGameObjectsWithTag(string tag) => null;
                }
                public static class Resources
                {
                    public static T Load<T>(string path) where T : Object => null;
                    public static Object[] LoadAll(string path) => null;
                    public static void UnloadAsset(Object asset) { }
                }
            }
            """);

        var positiveSource = new[]
        {
            new Source("Runtime/Spawner.cs", """
                using UnityEngine;
                public class Spawner
                {
                    public void Run(GameObject prefab)
                    {
                        var go = new GameObject("x");
                        _ = GameObject.Find("a");
                        _ = GameObject.FindWithTag("b");
                        _ = GameObject.FindGameObjectWithTag("c");
                        _ = GameObject.FindGameObjectsWithTag("d");
                        _ = Object.FindObjectOfType<GameObject>();
                        _ = Object.FindObjectsOfType<GameObject>();
                        _ = Object.FindFirstObjectByType<GameObject>();
                        _ = Object.FindAnyObjectByType<GameObject>();
                        _ = Object.FindObjectsByType<GameObject>();
                        _ = Resources.Load<GameObject>("p");
                        _ = Resources.LoadAll("p");
                        _ = Object.Instantiate(prefab);
                        Resources.UnloadAsset(prefab);
                    }
                }
                """)
        };

        harness.Case("FWR013 client runtime violations reported, Instantiate and UnloadAsset allowed", positiveSource, new[]
        {
            "FWR013@6", "FWR013@7", "FWR013@8", "FWR013@9", "FWR013@10",
            "FWR013@11", "FWR013@12", "FWR013@13", "FWR013@14", "FWR013@15",
            "FWR013@16", "FWR013@17"
        }, references: new[] { unityRef });

        harness.Case("FWR013 Editor assembly skipped", positiveSource, Array.Empty<string>(),
            assemblyName: "Game.Editor", references: new[] { unityRef });

        harness.Case("FWR013 Editor folder skipped", new[]
        {
            new Source("Editor/Tool.cs", positiveSource[0].Text)
        }, Array.Empty<string>(), references: new[] { unityRef });

        harness.Case("FWR013 Tests assembly skipped", positiveSource, Array.Empty<string>(),
            assemblyName: "Game.Tests", references: new[] { unityRef });

        harness.Case("FWR013 Third-party Plugins skipped", new[]
        {
            new Source("Assets/Plugins/Vendor.cs", positiveSource[0].Text)
        }, Array.Empty<string>(), references: new[] { unityRef });
    }
}
