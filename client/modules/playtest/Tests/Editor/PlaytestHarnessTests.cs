using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Global.UI;
using Internal.Playtest.Editor;
using Internal.Playtest.UGUI;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Internal.Playtest.Tests;

public sealed class PlaytestHarnessTests
{
    private readonly List<Object> _created = new();

    [TearDown]
    public void TearDown()
    {
        for (var i = _created.Count - 1; i >= 0; i--)
        {
            if (_created[i] != null)
                Object.DestroyImmediate(_created[i]);
        }

        _created.Clear();
    }

    [Test]
    public void UpdaterStepFrame_AdvancesUpdateAndOptionalFixedWhilePaused()
    {
        var go = Track(new GameObject("TestUpdater"));
        var updater = go.AddComponent<Updater>();
        var lifetime = new Lifetime();

        try
        {
            var probe = new CountingUpdatable();
            updater.Add(lifetime, (IUpdatable)probe);
            updater.Add(lifetime, (IFixedUpdatable)probe);
            updater.Add(lifetime, (ILateUpdatable)probe);

            updater.Pause();
            Assert.IsTrue(updater.IsPaused);
            Assert.AreEqual(0f, updater.Speed.Value);

            updater.StepFrame(0.25f, includeFixed: false);
            Assert.AreEqual(1, probe.Updates);
            Assert.AreEqual(1, probe.LateUpdates);
            Assert.AreEqual(0, probe.FixedUpdates);
            Assert.AreEqual(0.25f, probe.LastDelta, 0.0001f);

            updater.StepFrame(0.05f, includeFixed: true);
            Assert.AreEqual(2, probe.Updates);
            Assert.AreEqual(2, probe.LateUpdates);
            Assert.AreEqual(1, probe.FixedUpdates);
            Assert.AreEqual(0.05f, probe.LastFixedDelta, 0.0001f);

            updater.Continue();
            Assert.IsFalse(updater.IsPaused);
        }
        finally
        {
            lifetime.Terminate();
        }
    }

    [Test]
    public void UguiAdapter_BuildsBindingsAnchoredIdAndClicksButton()
    {
        var root = Track(new GameObject("MenuRoot"));
        root.AddComponent<TestMenuBindings>();

        var panel = new GameObject("Panel");
        panel.transform.SetParent(root.transform, false);

        var buttonGo = new GameObject("PlayButton");
        buttonGo.transform.SetParent(panel.transform, false);
        var button = buttonGo.AddComponent<Button>();

        var clicked = 0;
        button.onClick.AddListener(() => clicked++);

        var adapter = new UguiPlaytestAdapter();
        var nodes = new List<PlaytestUiNode>();
        adapter.CollectInteractive(nodes);

        var expectedId = "TestMenuBindings/Panel/PlayButton";
        Assert.IsTrue(nodes.Any(n => n.Id == expectedId && n.Enabled));

        var ok = adapter.TryClick(expectedId, out var error);
        Assert.IsTrue(ok, error);
        Assert.AreEqual(1, clicked);

        button.interactable = false;
        var blocked = adapter.TryClick(expectedId, out var blockedError);
        Assert.IsFalse(blocked);
        Assert.IsNotEmpty(blockedError);
        Assert.AreEqual(1, clicked);
    }

    [Test]
    public void UiStateMachine_GetStackSnapshotReturnsBaseAndActiveStack()
    {
        var lifetime = new Lifetime();

        try
        {
            var constraints = new InputConstraintsStorage();
            var machine = new UIStateMachine(constraints, lifetime);

            var initial = machine.GetStackSnapshot();
            Assert.AreEqual(1, initial.Count);
            Assert.AreSame(machine.Base, initial[0]);

            var childLifetime = lifetime.Child();
            var childState = new DummyUiState();
            machine.CreateStackChild(childLifetime, machine.Base, childState);

            var stacked = machine.GetStackSnapshot();
            Assert.AreEqual(2, stacked.Count);
            Assert.AreSame(childState, stacked[1]);

            childLifetime.Terminate();
            Assert.AreEqual(1, machine.GetStackSnapshot().Count);
        }
        finally
        {
            lifetime.Terminate();
        }
    }

    [Test]
    public void ImageDiff_DetectsChangesAndIgnoresWithinTolerance()
    {
        var baseline = Track(MakeSolidTexture(16, 16, new Color32(100, 120, 140, 255)));
        var same = Track(MakeSolidTexture(16, 16, new Color32(102, 121, 138, 255)));
        var different = Track(MakeSolidTexture(16, 16, new Color32(200, 120, 140, 255)));
        var wrongSize = Track(MakeSolidTexture(8, 8, new Color32(100, 120, 140, 255)));

        var withinTol = PlaytestImageDiff.Compare(baseline, same, channelTolerance: 6);
        Assert.IsFalse(withinTol.SizeMismatch);
        Assert.AreEqual(0f, withinTol.ChangedPixelRatio, 0.0001f);

        var diff = PlaytestImageDiff.Compare(baseline, different, channelTolerance: 6);
        Assert.IsFalse(diff.SizeMismatch);
        Assert.AreEqual(1f, diff.ChangedPixelRatio, 0.0001f);
        Assert.Greater(diff.Rmse, 0.1f);

        var mismatch = PlaytestImageDiff.Compare(baseline, wrongSize, channelTolerance: 6);
        Assert.IsTrue(mismatch.SizeMismatch);
    }

    [Test]
    public void CameraCapture_RendersOffFocusPngAndComputesBaselineDiff()
    {
        var camGo = Track(new GameObject("PlaytestCam"));
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.blue;
        cam.cullingMask = 0;

        var tempDir = Path.Combine(Path.GetTempPath(), "framework_playtest_test_" + Guid.NewGuid().ToString("N"));

        try
        {
            var basePath = Path.Combine(tempDir, "base.png");
            var samePath = Path.Combine(tempDir, "same.png");
            var diffShotPath = Path.Combine(tempDir, "changed.png");

            var first = PlaytestCameraCapture.CaptureToFile(cam, basePath, width: 64, height: 64);
            Assert.IsTrue(File.Exists(first.Path));
            Assert.IsFalse(first.HasDiff);

            var second = PlaytestCameraCapture.CaptureToFile(cam, samePath, width: 64, height: 64, baselinePath: basePath);
            Assert.IsTrue(second.HasDiff);
            Assert.IsFalse(second.Changed);
            Assert.IsNull(second.DiffPath);

            var redBaselinePath = Path.Combine(tempDir, "red_baseline.png");
            var redTex = Track(MakeSolidTexture(64, 64, new Color32(255, 0, 0, 255)));
            File.WriteAllBytes(redBaselinePath, redTex.EncodeToPNG());

            var third = PlaytestCameraCapture.CaptureToFile(cam, diffShotPath, width: 64, height: 64, baselinePath: redBaselinePath);
            Assert.IsTrue(third.HasDiff);
            Assert.IsTrue(third.Changed);
            Assert.IsNotNull(third.DiffPath);
            Assert.IsTrue(File.Exists(third.DiffPath));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public void PlayerAssemblyFilter_StripsPlaytestAssembliesOnlyInReleaseBuilds()
    {
        var filter = new PlayerAssemblyFilter();
        var input = new[]
        {
            "Library/ScriptAssemblies/Internal.dll",
            "Library/ScriptAssemblies/Internal.Playtest.dll",
            "Library/ScriptAssemblies/Internal.Playtest.UGUI.dll",
            "Library/ScriptAssemblies/MCPForUnity.Runtime.dll"
        };

        var release = filter.OnFilterAssemblies(BuildOptions.None, input);
        Assert.AreEqual(new[] { "Library/ScriptAssemblies/Internal.dll" }, release);

        var dev = filter.OnFilterAssemblies(BuildOptions.Development, input);
        Assert.AreEqual(
            new[]
            {
                "Library/ScriptAssemblies/Internal.dll",
                "Library/ScriptAssemblies/Internal.Playtest.dll",
                "Library/ScriptAssemblies/Internal.Playtest.UGUI.dll"
            },
            dev);
    }

    [Test]
    public void McpTools_SnapshotReturnsStructuredSuccess()
    {
        var response = JObject.FromObject(PlaytestSnapshotTool.HandleCommand(new JObject()));
        Assert.IsTrue(response["success"]!.Value<bool>());
        Assert.AreEqual(1, response["data"]!["SchemaVersion"]!.Value<int>());
    }

    private T Track<T>(T obj) where T : Object
    {
        _created.Add(obj);
        return obj;
    }

    private static Texture2D MakeSolidTexture(int width, int height, Color32 color)
    {
        var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
        var pixels = new Color32[width * height];
        Array.Fill(pixels, color);
        tex.SetPixels32(pixels);
        tex.Apply(false, false);
        return tex;
    }

    private sealed class TestMenuBindings : ObjectBindings
    {
    }

    private sealed class CountingUpdatable : IUpdatable, IFixedUpdatable, ILateUpdatable
    {
        public int Updates { get; private set; }
        public int FixedUpdates { get; private set; }
        public int LateUpdates { get; private set; }
        public float LastDelta { get; private set; }
        public float LastFixedDelta { get; private set; }

        public void OnUpdate(float delta)
        {
            Updates++;
            LastDelta = delta;
        }

        public void OnFixedUpdate(float delta)
        {
            FixedUpdates++;
            LastFixedDelta = delta;
        }

        public void OnLateUpdate(float delta)
        {
            LateUpdates++;
        }
    }

    private sealed class DummyUiState : IUIState
    {
        public IUIConstraints Constraints { get; } = new UIConstraints(new Dictionary<InputConstraints, bool>());
        public string Name => "Dummy";
    }
}
