using System;
using UnityEngine;

namespace Global.Publisher.CrazyGames
{
    // A banner of SDK.banner.requestOverlayBanners as its JSON (JsonUtility: the names of the fields are the keys, so
    // they are not _camelCase, and not readonly: Unity does not serialize readonly fields). The SDK places the banner
    // over the frame W x H at the anchor (0..1, y up) plus the position in units of a frame 922 wide, shifted by the
    // pivot (0..1 of the banner); the game gives the centre of the banner as the anchor, the pivot in the middle and no
    // position, so the numbers are the same on any frame and DPR.
    [Serializable]
    public struct CrazyGamesBannerRequest
    {
        public CrazyGamesBannerRequest(string id, BannerSize size, Vector2 center)
        {
            this.id = id;
            this.size = size.Name();
            position = Vector2.zero;
            anchor = center;
            pivot = new Vector2(0.5f, 0.5f);
        }

        [SerializeField] private string id;
        [SerializeField] private string size;
        [SerializeField] private Vector2 position;
        [SerializeField] private Vector2 anchor;
        [SerializeField] private Vector2 pivot;

        public string Id => id;

        // The array the SDK takes: JsonUtility writes no top-level array.
        public static string ToJson(CrazyGamesBannerRequest[] banners)
        {
            var items = new string[banners.Length];

            for (var i = 0; i < banners.Length; i++)
                items[i] = JsonUtility.ToJson(banners[i]);

            return "[" + string.Join(",", items) + "]";
        }
    }
}
