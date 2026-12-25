#!/usr/bin/env python3
"""Thin CLI wrapper for the Framework Playtest Unity MCP tools.

Calls playtest_snapshot, playtest_act, playtest_time, and playtest_capture over
the Unity MCP HTTP endpoint (falling back to execute_custom_tool when the server
does not publish parameterized custom tools in tools/list).

Examples:
  python3 tools/scripts/playtest.py snapshot
  python3 tools/scripts/playtest.py snapshot --include ui,probes --max-depth 2
  python3 tools/scripts/playtest.py click MenuBindings/PlayButton
  python3 tools/scripts/playtest.py cmd open_cell --args '{"x": 3, "y": 4}'
  python3 tools/scripts/playtest.py time pause
  python3 tools/scripts/playtest.py time step --frames 10 --dt 0.0166667
  python3 tools/scripts/playtest.py capture --output /tmp/frame.png --baseline /tmp/base.png

Environment:
  PLAYTEST_MCP_URL  MCP HTTP endpoint (default: http://127.0.0.1:8080/mcp)
"""

from __future__ import annotations

import argparse
import json
import os
import sys
import urllib.error
import urllib.request

DEFAULT_URL = os.environ.get("PLAYTEST_MCP_URL", "http://127.0.0.1:8080/mcp")


class McpError(RuntimeError):
    pass


class McpClient:
    def __init__(self, url: str) -> None:
        self.url = url
        self._id = 1
        self.session_id = self._initialize()

    def _initialize(self) -> str:
        body = {
            "jsonrpc": "2.0",
            "id": 1,
            "method": "initialize",
            "params": {
                "protocolVersion": "2024-11-05",
                "capabilities": {},
                "clientInfo": {"name": "framework-playtest", "version": "1"},
            },
        }
        headers, _ = self._post(body, session_id=None)
        session_id = headers.get("Mcp-Session-Id") or headers.get("mcp-session-id")
        if not session_id:
            raise McpError("MCP initialize did not return Mcp-Session-Id")
        self._post(
            {"jsonrpc": "2.0", "method": "notifications/initialized"},
            session_id=session_id,
        )
        return session_id

    def call_custom(self, tool_name: str, parameters: dict, timeout: int = 60) -> object:
        try:
            direct = self._call_tool(tool_name, parameters, timeout=timeout)
            if _looks_like_unknown_tool(direct):
                return self._call_tool(
                    "execute_custom_tool",
                    {"tool_name": tool_name, "parameters": parameters},
                    timeout=timeout,
                )
            return direct
        except McpError as error:
            if "Unknown tool" in str(error) or "validation" in str(error).lower():
                return self._call_tool(
                    "execute_custom_tool",
                    {"tool_name": tool_name, "parameters": parameters},
                    timeout=timeout,
                )
            raise

    def _call_tool(self, name: str, arguments: dict, timeout: int) -> object:
        self._id += 1
        req_id = self._id
        _, raw = self._post(
            {
                "jsonrpc": "2.0",
                "id": req_id,
                "method": "tools/call",
                "params": {"name": name, "arguments": arguments},
            },
            session_id=self.session_id,
            timeout=timeout,
        )
        for line in raw.splitlines():
            if not line.startswith("data: "):
                continue
            message = json.loads(line[6:])
            if message.get("id") != req_id:
                continue
            if "error" in message:
                raise McpError(json.dumps(message["error"]))
            return _unwrap_result(message.get("result"))
        raise McpError(raw[:2000] if raw else "Empty MCP response")

    def _post(
        self, payload: dict, session_id: str | None, timeout: int = 60
    ) -> tuple[dict[str, str], str]:
        headers = {
            "Content-Type": "application/json",
            "Accept": "application/json, text/event-stream",
        }
        if session_id:
            headers["Mcp-Session-Id"] = session_id
        request = urllib.request.Request(
            self.url,
            data=json.dumps(payload).encode(),
            method="POST",
            headers=headers,
        )
        try:
            with urllib.request.urlopen(request, timeout=timeout) as response:
                return dict(response.headers.items()), response.read().decode()
        except urllib.error.HTTPError as error:
            detail = error.read().decode(errors="replace")[:500]
            raise McpError(f"HTTP {error.code} {error.reason}: {detail}") from error


def _unwrap_result(result: object) -> object:
    if isinstance(result, dict):
        content = result.get("content")
        if isinstance(content, list) and content:
            text = content[0].get("text")
            if isinstance(text, str):
                try:
                    return json.loads(text)
                except json.JSONDecodeError:
                    return text
    return result


def _looks_like_unknown_tool(payload: object) -> bool:
    if isinstance(payload, str):
        return "Unknown tool" in payload
    if isinstance(payload, dict):
        err = str(payload.get("error") or payload.get("message") or "")
        return "Unknown tool" in err
    return False


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="Framework Playtest MCP CLI")
    parser.add_argument("--url", default=DEFAULT_URL, help="Unity MCP HTTP URL")
    sub = parser.add_subparsers(dest="subcommand", required=True)

    p_snap = sub.add_parser("snapshot", help="Capture runtime state snapshot")
    p_snap.add_argument("--include", default=None, help="Comma-separated: scopes,states,ui,probes,commands")
    p_snap.add_argument("--max-depth", type=int, default=4)

    p_click = sub.add_parser("click", help="Click a semantic UI element")
    p_click.add_argument("target", help="Semantic ID, e.g. MenuBindings/PlayButton")

    p_cmd = sub.add_parser("cmd", help="Execute a registered IPlaytestCommand")
    p_cmd.add_argument("target", help="Command name")
    p_cmd.add_argument("--args", default="{}", help="JSON object of arguments")
    p_cmd.add_argument("--timeout-ms", type=int, default=10000)

    p_time = sub.add_parser("time", help="Control Updater time")
    p_time.add_argument("action", choices=["pause", "continue", "speed", "step"])
    p_time.add_argument("--frames", type=int, default=1)
    p_time.add_argument("--dt", type=float, default=1.0 / 60.0)
    p_time.add_argument("--speed", type=float, default=1.0)
    p_time.add_argument("--include-fixed", action="store_true")

    p_cap = sub.add_parser("capture", help="Capture off-focus camera screenshot")
    p_cap.add_argument("--camera", default=None)
    p_cap.add_argument("--output", default=None)
    p_cap.add_argument("--width", type=int, default=1280)
    p_cap.add_argument("--height", type=int, default=720)
    p_cap.add_argument("--baseline", default=None)
    p_cap.add_argument("--diff-threshold", type=float, default=0.005)
    p_cap.add_argument("--channel-tolerance", type=int, default=6)

    return parser


def dispatch(client: McpClient, args: argparse.Namespace) -> object:
    if args.subcommand == "snapshot":
        params = {"max_depth": args.max_depth}
        if args.include:
            params["include"] = args.include
        return client.call_custom("playtest_snapshot", params)

    if args.subcommand == "click":
        return client.call_custom("playtest_act", {"kind": "ui_click", "target": args.target})

    if args.subcommand == "cmd":
        parsed_args = json.loads(args.args)
        return client.call_custom(
            "playtest_act",
            {
                "kind": "command",
                "target": args.target,
                "args": parsed_args,
                "timeout_ms": args.timeout_ms,
            },
        )

    if args.subcommand == "time":
        return client.call_custom(
            "playtest_time",
            {
                "action": args.action,
                "frames": args.frames,
                "dt": args.dt,
                "speed": args.speed,
                "include_fixed": args.include_fixed,
            },
        )

    if args.subcommand == "capture":
        params = {
            "width": args.width,
            "height": args.height,
            "diff_threshold": args.diff_threshold,
            "channel_tolerance": args.channel_tolerance,
        }
        if args.camera:
            params["camera"] = args.camera
        if args.output:
            params["output_path"] = args.output
        if args.baseline:
            params["baseline_path"] = args.baseline
        return client.call_custom("playtest_capture", params)

    raise ValueError(f"Unknown subcommand: {args.subcommand}")


def main(argv: list[str] | None = None) -> int:
    parser = build_parser()
    args = parser.parse_args(argv)
    try:
        client = McpClient(args.url)
        result = dispatch(client, args)
        print(json.dumps(result, indent=2, ensure_ascii=False))
        return 0
    except (McpError, OSError, json.JSONDecodeError) as error:
        print(json.dumps({"success": False, "error": str(error)}), file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
