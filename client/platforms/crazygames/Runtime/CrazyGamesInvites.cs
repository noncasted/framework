using System;
using System.Collections.Generic;
using System.Linq;
using CrazyGames;
using Internal;

namespace Global.Publisher.CrazyGames;

// Invites through CrazyGames: the lobby of the game travels as the invite param "room". A link of InviteLink opens
// the game with it; the room data of UpdateRoom lets the friends drawer offer Join / Invite while the lobby is
// joinable. A friend that joins gets the params at the start of the page (InviteParams) or, while the game runs,
// through the join room listener. Params without a lobby are not the game's (see TryReadCode) and are ignored.
public class CrazyGamesInvites : IPlatformInvites, IScopeSetup
{
    public CrazyGamesInvites(ICrazyGamesSdk sdk)
    {
        _sdk = sdk;
        _presence = new PlatformLobbyPresence(UpdateRoom, sdk.LeftRoom);
        _onJoinRoom = OnJoinRoom;
    }

    public const string RoomParam = "room";

    private static readonly ILog _log = Logs.Of<CrazyGamesInvites>();

    private readonly ICrazyGamesSdk _sdk;
    private readonly PlatformLobbyPresence _presence;

    // Made once: the same delegate is removed from the SDK at the end.
    private readonly Action<Dictionary<string, string>> _onJoinRoom;

    private readonly ViewableProperty<string> _joinRequest = new(null);

    public InviteKind Invite => InviteKind.Link;
    public bool IsInstantMultiplayer => _sdk.IsInstantMultiplayer;
    public IViewableProperty<string> JoinRequest => _joinRequest;

    public void OnSetup(IReadOnlyLifetime lifetime)
    {
        var launchParams = _sdk.InviteParams;

        if (launchParams != null)
        {
            if (TryReadCode(launchParams, out var launchCode) == true)
            {
                _log.Info("Started by an invite into the lobby {Code}", launchCode);
                _joinRequest.Set(launchCode);
            }
            else
            {
                _log.Warning("Started by invite params without a lobby, the game starts as without an invite: {Params}",
                    Describe(launchParams));
            }
        }

        _sdk.AddJoinRoomListener(_onJoinRoom);
        lifetime.Listen(() => _sdk.RemoveJoinRoomListener(_onJoinRoom));
    }

    public void ConsumeJoinRequest()
    {
        if (_joinRequest.Value == null)
            throw new InvalidOperationException("[CrazyGames] There is no join request to consume");

        _joinRequest.Set(null);
    }

    public void ShowInLobby(IReadOnlyLifetime lifetime, string lobbyCode, IViewableProperty<bool> isJoinable)
    {
        ThrowIfNoCode(lobbyCode);
        _presence.Show(lifetime, lobbyCode, isJoinable);
    }

    // CrazyGames has no dialog to pick the friends: Invite == Link.
    public void OpenInviteDialog(string lobbyCode)
    {
        throw new NotSupportedException("[CrazyGames] Invites go through a link, not a dialog");
    }

    public string MakeInviteLink(string lobbyCode)
    {
        ThrowIfNoCode(lobbyCode);
        return _sdk.InviteLink(MakeParams(lobbyCode));
    }

    private void UpdateRoom(string lobbyCode, bool isJoinable)
    {
        _sdk.UpdateRoom(new UpdateRoomInput
        {
            RoomId = lobbyCode,
            IsJoinable = isJoinable,
            InviteParams = MakeParams(lobbyCode)
        });
    }

    private void OnJoinRoom(Dictionary<string, string> inviteParams)
    {
        if (TryReadCode(inviteParams, out var code) == false)
        {
            _log.Warning("A join request with invite params without a lobby is ignored: {Params}", Describe(inviteParams));
            return;
        }

        _log.Info("A join request into the lobby {Code}", code);
        _joinRequest.Set(code);
    }

    // Every invite of the game carries a non-empty room. The params come from outside (a link edited by hand or
    // encoded twice, a param of another version), so params without it, or with an empty one, are not an error of
    // the game: the caller ignores them with a warning, and the game goes on as if there were no invite.
    private static bool TryReadCode(Dictionary<string, string> inviteParams, out string code)
    {
        if (inviteParams == null || inviteParams.TryGetValue(RoomParam, out code) == false)
        {
            code = null;
            return false;
        }

        return string.IsNullOrEmpty(code) == false;
    }

    private static string Describe(Dictionary<string, string> inviteParams)
    {
        if (inviteParams == null)
            return "null";

        return "{" + string.Join(", ", inviteParams.Select(pair => $"{pair.Key}={pair.Value}")) + "}";
    }

    private static Dictionary<string, string> MakeParams(string lobbyCode)
    {
        return new Dictionary<string, string> { { RoomParam, lobbyCode } };
    }

    private static void ThrowIfNoCode(string lobbyCode)
    {
        if (string.IsNullOrEmpty(lobbyCode) == true)
            throw new InvalidOperationException($"[CrazyGames] An invite into a lobby without a code: '{lobbyCode}'");
    }
}
