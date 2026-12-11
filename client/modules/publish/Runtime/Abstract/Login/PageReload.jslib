var LibraryPageReload = {
    // Reloads the page of the game: inside the iframe of a portal only the frame of the game.
    PageReloadNow: function () {
        window.location.reload();
    }
};

mergeInto(LibraryManager.library, LibraryPageReload);
