using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Internal;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Global.Publisher.CrazyGames.Tests
{
    // The lobby travels as the invite param "room": a start by an invite and a join while running become the join
    // request, the lobby the user is in is the room of the platform (its code, joinability and params), a link
    // carries the room.
    public class CrazyGamesInvitesTests
    {
        private const string Code = "ABCD";

        private FakeCrazyGamesSdk _sdk;
        private CrazyGamesInvites _invites;
        private Lifetime _scope;

        [SetUp]
        public void SetUp()
        {
            _sdk = new FakeCrazyGamesSdk();
            _invites = new CrazyGamesInvites(_sdk);
            _scope = new Lifetime();
        }

        [TearDown]
        public void TearDown()
        {
            _scope.Terminate();
        }

        [Test]
        public void Getters_OfferLinks()
        {
            _invites.OnSetup(_scope);

            Assert.AreEqual(InviteKind.Link, _invites.Invite);
            Assert.IsFalse(_invites.IsInstantMultiplayer);
            Assert.IsNull(_invites.JoinRequest.Value);
        }

        [Test]
        public void InstantMultiplayer_IsFromTheSdk()
        {
            _sdk.StartInstantMultiplayer();

            Assert.IsTrue(_invites.IsInstantMultiplayer);
        }

        [Test]
        public void StartByInvite_IsJoinRequest()
        {
            _sdk.StartByInvite(Params(Code));

            _invites.OnSetup(_scope);

            Assert.AreEqual(Code, _invites.JoinRequest.Value);
        }

        // A link encoded twice gives params without "room": the game starts as without an invite.
        [Test]
        public void StartByInviteWithoutRoom_StartsWithoutJoinRequest()
        {
            _sdk.StartByInvite(new Dictionary<string, string> { { "other", "room%3DABCD" } });
            LogAssert.Expect(LogType.Warning, new Regex("without a lobby.*other=room%3DABCD"));

            _invites.OnSetup(_scope);

            Assert.IsNull(_invites.JoinRequest.Value);
            Assert.AreEqual(1, _sdk.JoinRoomListeners.Count);
        }

        [Test]
        public void StartByInviteWithEmptyRoom_StartsWithoutJoinRequest()
        {
            _sdk.StartByInvite(Params(""));
            LogAssert.Expect(LogType.Warning, new Regex("without a lobby"));

            _invites.OnSetup(_scope);

            Assert.IsNull(_invites.JoinRequest.Value);
        }

        [Test]
        public void JoinWithoutRoom_IsIgnored()
        {
            _invites.OnSetup(_scope);
            LogAssert.Expect(LogType.Warning, new Regex("join request .*without a lobby is ignored"));
            LogAssert.Expect(LogType.Warning, new Regex("join request .*without a lobby is ignored"));

            _sdk.JoinRoom(new Dictionary<string, string> { { "other", "1" } });
            _sdk.JoinRoom(Params(""));

            Assert.IsNull(_invites.JoinRequest.Value);
        }

        [Test]
        public void JoinWithoutRoom_KeepsTheRequestBefore()
        {
            _invites.OnSetup(_scope);
            _sdk.JoinRoom(Params(Code));
            LogAssert.Expect(LogType.Warning, new Regex("without a lobby is ignored"));

            _sdk.JoinRoom(new Dictionary<string, string>());

            Assert.AreEqual(Code, _invites.JoinRequest.Value);
        }

        [Test]
        public void JoinWhileRunning_IsJoinRequest()
        {
            _invites.OnSetup(_scope);

            _sdk.JoinRoom(Params(Code));

            Assert.AreEqual(Code, _invites.JoinRequest.Value);
        }

        [Test]
        public void JoinListener_LivesWithTheScope()
        {
            _invites.OnSetup(_scope);
            Assert.AreEqual(1, _sdk.JoinRoomListeners.Count);

            _scope.Terminate();

            CollectionAssert.IsEmpty(_sdk.JoinRoomListeners);
        }

        [Test]
        public void Consume_ClearsJoinRequest()
        {
            _sdk.StartByInvite(Params(Code));
            _invites.OnSetup(_scope);

            _invites.ConsumeJoinRequest();

            Assert.IsNull(_invites.JoinRequest.Value);
        }

        [Test]
        public void ConsumeWithoutRequest_Throws()
        {
            _invites.OnSetup(_scope);

            Assert.Throws<InvalidOperationException>(() => _invites.ConsumeJoinRequest());
        }

        [Test]
        public void ShowInLobby_SendsTheRoom()
        {
            var lobby = new Lifetime();
            var isJoinable = new ViewableProperty<bool>(true);

            _invites.ShowInLobby(lobby, Code, isJoinable);

            Assert.AreEqual(1, _sdk.RoomUpdates.Count);
            var update = _sdk.RoomUpdates[0];
            Assert.AreEqual(Code, update.RoomId);
            Assert.AreEqual(true, update.IsJoinable);
            CollectionAssert.AreEqual(Params(Code), update.InviteParams);

            lobby.Terminate();
        }

        [Test]
        public void JoinableChange_SendsAnUpdate()
        {
            var lobby = new Lifetime();
            var isJoinable = new ViewableProperty<bool>(true);
            _invites.ShowInLobby(lobby, Code, isJoinable);

            isJoinable.Set(false);
            isJoinable.Set(true);

            Assert.AreEqual(3, _sdk.RoomUpdates.Count);
            AssertRoom(_sdk.RoomUpdates[1], Code, false);
            AssertRoom(_sdk.RoomUpdates[2], Code, true);

            lobby.Terminate();
        }

        [Test]
        public void EndOfLobby_LeavesTheRoom()
        {
            var lobby = new Lifetime();
            var isJoinable = new ViewableProperty<bool>(true);
            _invites.ShowInLobby(lobby, Code, isJoinable);

            CollectionAssert.IsEmpty(_sdk.Calls);

            lobby.Terminate();
            isJoinable.Set(false);

            CollectionAssert.AreEqual(new[] { FakeCrazyGamesSdk.LeftRoomCall }, _sdk.Calls);
            Assert.AreEqual(1, _sdk.RoomUpdates.Count, "no update after the lobby has ended");
        }

        // A hand-over (the presence of the player yields to a room): the old show ends after the new one began, its end
        // does not leave the room of the new one, its joinable no longer updates the room.
        [Test]
        public void OldShowEndsAfterNew_KeepsTheNewRoom()
        {
            var presence = new Lifetime();
            var presenceJoinable = new ViewableProperty<bool>(true);
            _invites.ShowInLobby(presence, Code, presenceJoinable);
            var room = new Lifetime();
            _invites.ShowInLobby(room, "WXYZ", new ViewableProperty<bool>(true));

            presenceJoinable.Set(false);
            presence.Terminate();

            CollectionAssert.IsEmpty(_sdk.Calls, "the room of the newer show is not left");
            Assert.AreEqual(2, _sdk.RoomUpdates.Count, "no update of the replaced show");
            Assert.AreEqual("WXYZ", _sdk.RoomUpdates[1].RoomId);

            room.Terminate();

            CollectionAssert.AreEqual(new[] { FakeCrazyGamesSdk.LeftRoomCall }, _sdk.Calls);
        }

        // The other order: the old show ends first and leaves, the new one is shown after it and its end leaves again.
        [Test]
        public void OldShowEndsBeforeNew_LeavesThenShowsTheNew()
        {
            var room = new Lifetime();
            _invites.ShowInLobby(room, "WXYZ", new ViewableProperty<bool>(true));

            room.Terminate();
            var presence = new Lifetime();
            var presenceJoinable = new ViewableProperty<bool>(true);
            _invites.ShowInLobby(presence, Code, presenceJoinable);
            presenceJoinable.Set(false);

            Assert.AreEqual(3, _sdk.RoomUpdates.Count);
            Assert.AreEqual(Code, _sdk.RoomUpdates[1].RoomId);
            AssertRoom(_sdk.RoomUpdates[2], Code, false);

            presence.Terminate();

            CollectionAssert.AreEqual(new[] { FakeCrazyGamesSdk.LeftRoomCall, FakeCrazyGamesSdk.LeftRoomCall },
                _sdk.Calls);
        }

        [Test]
        public void ShowInLobbyWithoutCode_Throws()
        {
            var lobby = new Lifetime();

            Assert.Throws<InvalidOperationException>(() =>
                _invites.ShowInLobby(lobby, "", new ViewableProperty<bool>(true)));

            lobby.Terminate();
        }

        [Test]
        public void InviteLink_CarriesTheRoom()
        {
            var link = _invites.MakeInviteLink(Code);

            Assert.AreEqual(FakeCrazyGamesSdk.LinkBase + "?room=" + Code, link);
            CollectionAssert.AreEqual(Params(Code), _sdk.InviteLinks[0]);
        }

        [Test]
        public void InviteDialog_IsNotSupported()
        {
            Assert.Throws<NotSupportedException>(() => _invites.OpenInviteDialog(Code));
        }

        private static Dictionary<string, string> Params(string code)
        {
            return new Dictionary<string, string> { { CrazyGamesInvites.RoomParam, code } };
        }

        // Every update carries the whole room: the SDK rejects a joinable room without its invite params.
        private static void AssertRoom(global::CrazyGames.UpdateRoomInput update, string code, bool isJoinable)
        {
            Assert.AreEqual(code, update.RoomId);
            CollectionAssert.AreEqual(Params(code), update.InviteParams);
            Assert.AreEqual(isJoinable, update.IsJoinable);
        }
    }
}
