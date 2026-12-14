using UnityEngine.Events;
using UnityEngine.UI;

namespace Internal;

// The click of a uGUI button on a lifetime: the common entry point of the buttons, it attaches the emitter of
// ButtonSounds.
public static class ButtonLifetimeExtensions
{
    extension(Button button)
    {
        public void ListenClick(UnityAction listener)
        {
            var lifetime = button.GetObjectLifetime();
            ButtonSounds.Attach(button);
            button.onClick.AddListener(listener);
            lifetime.Listen(() => button.onClick.RemoveListener(listener));
        }

        public void ListenClick(IReadOnlyLifetime lifetime, UnityAction listener)
        {
            ButtonSounds.Attach(button);
            button.onClick.AddListener(listener);
            lifetime.Listen(() => button.onClick.RemoveListener(listener));
        }
    }
}
