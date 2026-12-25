#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Internal.Playtest.UGUI;

// Automatic Layer 1 uGUI adapter: addresses interactive Button/Toggle elements by nearest ObjectBindings path.
public sealed class UguiPlaytestAdapter : IPlaytestUiAdapter
{
    public string Kind => "ugui";

    public void CollectInteractive(List<PlaytestUiNode> output)
    {
        // Playtest adapter locates live uGUI elements in the scene (editor/development builds only).
#pragma warning disable FWR013
        var buttons = Object.FindObjectsByType<Button>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
#pragma warning restore FWR013

        for (var i = 0; i < buttons.Length; i++)
        {
            var button = buttons[i];

            if (button == null || button.isActiveAndEnabled == false)
                continue;

            output.Add(new PlaytestUiNode(
                BuildSemanticId(button.transform),
                Kind,
                ReadLabel(button.gameObject),
                button.interactable));
        }

#pragma warning disable FWR013
        var toggles = Object.FindObjectsByType<Toggle>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
#pragma warning restore FWR013

        for (var i = 0; i < toggles.Length; i++)
        {
            var toggle = toggles[i];

            if (toggle == null || toggle.isActiveAndEnabled == false)
                continue;

            output.Add(new PlaytestUiNode(
                BuildSemanticId(toggle.transform),
                Kind,
                ReadLabel(toggle.gameObject),
                toggle.interactable));
        }
    }

    public bool TryClick(string semanticId, out string error)
    {
        // Playtest adapter locates live uGUI elements in the scene (editor/development builds only).
#pragma warning disable FWR013
        var buttons = Object.FindObjectsByType<Button>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
#pragma warning restore FWR013

        for (var i = 0; i < buttons.Length; i++)
        {
            var button = buttons[i];

            if (button == null || button.isActiveAndEnabled == false)
                continue;

            if (string.Equals(BuildSemanticId(button.transform), semanticId, StringComparison.OrdinalIgnoreCase) == false)
                continue;

            if (button.interactable == false)
            {
                error = $"Button '{semanticId}' is not interactable.";
                return false;
            }

            button.onClick.Invoke();
            error = null;
            return true;
        }

#pragma warning disable FWR013
        var toggles = Object.FindObjectsByType<Toggle>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
#pragma warning restore FWR013

        for (var i = 0; i < toggles.Length; i++)
        {
            var toggle = toggles[i];

            if (toggle == null || toggle.isActiveAndEnabled == false)
                continue;

            if (string.Equals(BuildSemanticId(toggle.transform), semanticId, StringComparison.OrdinalIgnoreCase) == false)
                continue;

            if (toggle.interactable == false)
            {
                error = $"Toggle '{semanticId}' is not interactable.";
                return false;
            }

            toggle.isOn = !toggle.isOn;
            error = null;
            return true;
        }

        error = null;
        return false;
    }

    public static string BuildSemanticId(Transform target)
    {
        var segments = new List<string>();
        var current = target;

        while (current != null)
        {
            var bindings = current.GetComponent<ObjectBindings>();

            if (bindings != null)
            {
                segments.Add(bindings.GetType().Name);
                break;
            }

            segments.Add(current.name);
            current = current.parent;
        }

        segments.Reverse();
        var builder = new StringBuilder();

        for (var i = 0; i < segments.Count; i++)
        {
            if (i > 0)
                builder.Append('/');

            builder.Append(segments[i]);
        }

        return builder.ToString();
    }

    private static string ReadLabel(GameObject root)
    {
        var legacyText = root.GetComponentInChildren<Text>(includeInactive: false);

        if (legacyText != null && string.IsNullOrWhiteSpace(legacyText.text) == false)
            return legacyText.text.Trim();

        // Read TMP_Text without forcing a hard dependency on Unity.TextMeshPro.
        var components = root.GetComponentsInChildren<Component>(includeInactive: false);

        for (var i = 0; i < components.Length; i++)
        {
            var comp = components[i];

            if (comp == null)
                continue;

            var type = comp.GetType();

            if (type.Name != "TextMeshProUGUI" && type.Name != "TMP_Text")
                continue;

            var textProp = type.GetProperty("text", BindingFlags.Public | BindingFlags.Instance);

            if (textProp?.GetValue(comp) is string text && string.IsNullOrWhiteSpace(text) == false)
                return text.Trim();
        }

        return root.name;
    }
}
#endif
