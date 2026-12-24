"""Desktop agent hooks. Never read conversation transcripts or include user notes in prompts."""
import hashlib
import json
import os
import re
import sys
from pathlib import Path


def marker(session):
    key = hashlib.sha256(session.encode()).hexdigest()
    return Path(os.environ["XDG_RUNTIME_DIR"]) / "lightbox-answers" / f"pending-{key}"


def hook(event):
    if event.get("hookEventName") == "SessionStart":
        prefix = "LIGHTBOX_SESSION=" + event["conversationId"]
        message = f"For this conversation prefix every lightbox-pick and lightbox-show command with {prefix}."
        return {"injectSteps": [{"systemMessage": {"systemMessage": message}}]}

    anti = "conversationId" in event
    allow = {"decision": "stop"} if anti else {}
    if anti and event["terminationReason"] not in ("NO_TOOL_CALL", "TERMINAL_STEP_TYPE"):
        return allow
    session = event["conversationId"] if anti else event["session_id"]
    path = marker(session)
    active = event.get("continuationActive") or event.get("stop_hook_active")
    if path.exists():
        ticket = path.read_text()
        if not re.fullmatch(r"[a-zA-Z0-9_-]+", ticket):
            raise ValueError("Invalid Lightbox ticket")
        if active:
            return allow
        prefix = f"LIGHTBOX_SESSION={session} " if anti else ""
        reason = (f"Lightbox choice still outstanding. Unless the user stopped or changed the task, run "
                  f"{prefix}lightbox-pick --wait {ticket} and keep polling until exit. Read selected and note, "
                  f"then run {prefix}lightbox-pick --ack {ticket}. Apply the user's answer. Never choose on cancel.")
    elif not active and re.search(r"!\[[^\]]*\]\(", event.get("last_assistant_message") or ""):
        reason = ("Use Lightbox only for user-facing images unless explicitly requested otherwise. "
                  "For alternatives run lightbox-pick and wait for JSON. For one preview run lightbox-show.")
    else:
        return allow
    return {"decision": "continue" if anti else "block", "reason": reason}


if __name__ == "__main__":
    print(json.dumps(hook(json.load(sys.stdin))))
