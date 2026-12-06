# Local Chrome profiles for Framework testing

On the Omarchy workstation, Google Chrome uses two existing user data directories. Each keeps its own site sessions and can run alongside the other.

| Name | User data directory | Purpose | Previous local CDP endpoint |
| --- | --- | --- | --- |
| Framework Main | `~/.config/chrome-crazygames` | CrazyGames developer portal and the first player. Use this profile for Reddit if needed. | `127.0.0.1:9222` |
| Framework Multiplayer | `~/.config/chrome-crazygames-2` | Second CrazyGames player for multiplayer and invite tests. | `127.0.0.1:9223` |

Open the existing profiles from the desktop session with the installed stable Chrome binary.

```bash
google-chrome-stable --user-data-dir="$HOME/.config/chrome-crazygames" --new-window https://developer.crazygames.com/
google-chrome-stable --user-data-dir="$HOME/.config/chrome-crazygames-2" --new-window https://www.crazygames.com/
```

The commands work from separate terminals or as separate launcher entries. A browser tool needs access to the relevant profile before it can inspect the signed-in page. The earlier multiplayer setup used the local CDP endpoints in the table. Check the browser connections available to the current chat before choosing an automation route. If a site asks for sign-in, the user signs in in that profile.

The previous setup recorded both CrazyGames accounts as signed in. On 2026-12-05, the profile directories and CrazyGames visit history were verified. Current sign-in status and Reddit sign-in still need a live browser check.
