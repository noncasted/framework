using System;
using System.Collections.Generic;

namespace Internal;

// Signaling and ICE candidate ordering of WebRtcPeerLink: queues remote candidates until the remote description is
// set, and holds the offering side's local candidates until the answer arrives so DTLS checks see the description.
internal sealed class WebRtcSignalRelay
{
    public WebRtcSignalRelay(WebRtcPeerRole role, IWebRtcSignaling signaling)
    {
        _role = role;
        _signaling = signaling;
    }

    private readonly WebRtcPeerRole _role;
    private readonly IWebRtcSignaling _signaling;

    // Candidates of the peer that came before its description: applied once it is set.
    private readonly List<WebRtcSignal> _pendingCandidates = new();

    // Candidates of the offering side, kept until the answer is set. The library sets a description on its ICE agent
    // first and stores it for the check of the DTLS certificate after that: a peer that already has these candidates
    // connects in between, the check finds no description and the handshake fails.
    private readonly List<WebRtcSignal> _heldCandidates = new();

    private bool _isRemoteDescriptionSet;

    public void ApplyRemote(IWebRtcChannels peer, WebRtcSignal signal)
    {
        switch (signal.Kind)
        {
            case WebRtcSignalKind.Description:
                peer.SetRemoteDescription(signal.Type, signal.Value);
                _isRemoteDescriptionSet = true;

                foreach (var candidate in _pendingCandidates)
                    peer.AddRemoteCandidate(candidate.Value, candidate.Mid);

                _pendingCandidates.Clear();
                break;
            case WebRtcSignalKind.Candidate:
                if (_isRemoteDescriptionSet == true)
                    peer.AddRemoteCandidate(signal.Value, signal.Mid);
                else
                    _pendingCandidates.Add(signal);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(signal), signal.Kind, null);
        }
    }

    public void SendLocal(WebRtcSignal signal)
    {
        if (_role == WebRtcPeerRole.Offer && signal.Kind == WebRtcSignalKind.Candidate && _isRemoteDescriptionSet == false)
            _heldCandidates.Add(signal);
        else
            _signaling.Send(signal);
    }

    public void SendHeldCandidates()
    {
        foreach (var candidate in _heldCandidates)
            _signaling.Send(candidate);

        _heldCandidates.Clear();
    }
}
