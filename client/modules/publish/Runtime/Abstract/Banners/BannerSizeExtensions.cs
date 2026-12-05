using System;
using UnityEngine;

namespace Global.Publisher
{
    public static class BannerSizeExtensions
    {
        public static Vector2Int Pixels(this BannerSize size)
        {
            return size switch
            {
                BannerSize.Leaderboard728x90 => new Vector2Int(728, 90),
                BannerSize.Medium300x250 => new Vector2Int(300, 250),
                BannerSize.Mobile320x50 => new Vector2Int(320, 50),
                BannerSize.Main468x60 => new Vector2Int(468, 60),
                BannerSize.LargeMobile320x100 => new Vector2Int(320, 100),
                _ => throw new ArgumentOutOfRangeException(nameof(size), size, "[Publisher] An unknown banner size")
            };
        }

        // "728x90": the size as the platforms name it.
        public static string Name(this BannerSize size)
        {
            var pixels = size.Pixels();
            return $"{pixels.x}x{pixels.y}";
        }
    }
}
