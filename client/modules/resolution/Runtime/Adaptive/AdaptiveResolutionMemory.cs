using Internal;
using UnityEngine;

namespace Global.Resolution
{
    // The last level of the adaptive resolution in the local storage of the device: the next start begins with it, not with
    // seconds of late frames. A level belongs to the device, not to the player, so it is not in the saves that follow the player.
    public class AdaptiveResolutionMemory
    {
        private const string Key = "Resolution.AdaptiveLevel";

        public int Level => PlayerPrefs.GetInt(LocalStorageKeys.Get(Key), 0);

        public void Remember(int level)
        {
            PlayerPrefs.SetInt(LocalStorageKeys.Get(Key), level);
            PlayerPrefs.Save();
        }
    }
}
