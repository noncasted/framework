using Internal;
using UnityEngine;

namespace Global.Resolution
{
    // The last level of the adaptive resolution in the local storage of the device: the next start begins with it, not with
    // seconds of late frames. A level belongs to the device, not to the player, so it is not in the saves that follow the player.
    public class AdaptiveResolutionMemory
    {
        // .2: the levels of the floor 1.25 and of the single step that did not pay (iPad 7 kept at DPR 1.8) are not kept.
        private const string Key = "Resolution.AdaptiveLevel.2";

        // The level of the last start, false on the first one.
        public bool TryGetLevel(out int level)
        {
            var key = LocalStorageKeys.Get(Key);
            level = PlayerPrefs.GetInt(key, 0);
            return PlayerPrefs.HasKey(key);
        }

        public void Remember(int level)
        {
            PlayerPrefs.SetInt(LocalStorageKeys.Get(Key), level);
            PlayerPrefs.Save();
        }
    }
}
