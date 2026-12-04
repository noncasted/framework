using Internal;
using UnityEngine;

namespace Global.Publisher
{
    // Banners of the platform drawn by its page over the frame of the game (CrazyGames: the overlay banners of its SDK).
    // The game keeps a free place for one in its interface (a slot) and shows it only on screens the rules of the
    // platform allow: never during the gameplay, on screens open for a while, at most two at once, never over the
    // interface. Where the platform has no banners the game shows no slot.
    public interface IPlatformBanners
    {
        // False: no banners on this platform (the website, itch.io, CrazyGames without its SDK); nothing but this
        // getter may be called then.
        bool IsAvailable { get; }

        // The width of the frame of the game in pixels of a banner: the platform scales a banner with the frame, so a
        // banner w x h always covers w / FrameWidth of the width of the frame and h / FrameWidth of it in height
        // (CrazyGames: 922).
        float FrameWidth { get; }

        // While the lifetime lasts a banner of the size is shown centred at the point of the frame (0..1, (0, 0) - the
        // bottom left corner). A new place is a new show: end the old one and show again.
        void Show(IReadOnlyLifetime lifetime, BannerSize size, Vector2 center);
    }
}
