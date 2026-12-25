using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Internal;

[ProjectToolsTab(200)]
public class CurrentSceneTab : ProjectToolsTab
{
    private Label _summaryLabel;

    public override string Title => "Current Scene";

    public override void OnEnable()
    {
        EditorSceneManager.sceneOpened += OnSceneOpened;
        EditorSceneManager.sceneClosed += OnSceneClosed;
        EditorSceneManager.activeSceneChangedInEditMode += OnActiveSceneChanged;
        EditorSceneManager.newSceneCreated += OnNewSceneCreated;
    }

    public override void OnDisable()
    {
        EditorSceneManager.sceneOpened -= OnSceneOpened;
        EditorSceneManager.sceneClosed -= OnSceneClosed;
        EditorSceneManager.activeSceneChangedInEditMode -= OnActiveSceneChanged;
        EditorSceneManager.newSceneCreated -= OnNewSceneCreated;
    }

    protected override void BuildContent(VisualElement parent)
    {
        var section = BuildSubSection("Object Bindings");

        _summaryLabel = new Label();
        section.Add(_summaryLabel);

        var button = new Button(OnRegenerateClicked) { text = "Regenerate All Bindings" };
        button.AddToClassList("assets-run-all-button");
        section.Add(button);

        parent.Add(section);
        Refresh();
    }

    private void OnSceneOpened(Scene scene, OpenSceneMode mode)
    {
        Refresh();
    }

    private void OnSceneClosed(Scene scene)
    {
        Refresh();
    }

    private void OnActiveSceneChanged(Scene previous, Scene current)
    {
        Refresh();
    }

    private void OnNewSceneCreated(Scene scene, NewSceneSetup setup, NewSceneMode mode)
    {
        Refresh();
    }

    private void Refresh()
    {
        if (_summaryLabel == null)
            return;

        var scene = SceneManager.GetActiveScene();
        _summaryLabel.text = $"Scene '{scene.name}': {HierarchyBindingsBatch.Count(scene)} bindings";
    }

    // Regeneration restarts compilation, so unsaved scene edits have to be
    // committed beforehand: binding after the domain reload works with what is on disk.
    private void OnRegenerateClicked()
    {
        var scene = SceneManager.GetActiveScene();

        if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo() == false)
        {
            Host.SetStatus("Regeneration cancelled: the scene has unsaved changes", true);
            return;
        }

        var message = HierarchyBindingsBatch.RegenerateScene(scene);
        Host.SetStatus(message, message.StartsWith("Regenerating") == false);
        Refresh();
    }
}