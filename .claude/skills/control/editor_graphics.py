import json
from pathlib import Path

from common import ControlError


def configured_driver(env):
    config_dir = Path(env.get("XDG_CONFIG_HOME") or Path.home() / ".config")
    config = config_dir / "claude-control" / "editor.json"
    try:
        settings = json.loads(config.read_text(encoding="utf-8"))
    except FileNotFoundError:
        return
    except (OSError, ValueError) as error:
        raise ControlError(f"{config}: {error}") from error

    if not isinstance(settings, dict):
        raise ControlError(f"{config}: expected a JSON object")
    driver = settings.get("vulkan_driver")
    if driver is None:
        return
    if not isinstance(driver, str) or not Path(driver).is_absolute() or not Path(driver).is_file():
        raise ControlError(f"{config}: vulkan_driver must be the absolute path to an existing Vulkan driver manifest")

    return driver


def configure_vulkan(args, env):
    driver = configured_driver(env)
    if not driver:
        return
    env["VK_DRIVER_FILES"] = driver
    flags = [arg.lower() for arg in args[1:]]
    if "-nographics" in flags:
        return
    for flag in flags:
        if flag.startswith(("-force-glcore", "-force-opengl", "-force-gles")):
            raise ControlError(f"{flag} conflicts with the configured vulkan_driver in claude-control/editor.json")
    if "-force-vulkan" not in flags:
        args.append("-force-vulkan")


def process_graphics(proc):
    flags = {arg.lower() for arg in proc.args[1:]}
    if "-nographics" in flags:
        return {"mode": "nographics"}
    try:
        entries = Path(f"/proc/{proc.pid}/environ").read_bytes().split(b"\0")
    except (PermissionError, ProcessLookupError, FileNotFoundError):
        return {"mode": "unknown"}
    driver = next((entry.split(b"=", 1)[1].decode(errors="replace")
                   for entry in entries if entry.startswith(b"VK_DRIVER_FILES=")), None)
    return {"mode": "force-vulkan" if "-force-vulkan" in flags else "default", "vulkan_driver": driver}


def check_graphics(status, env):
    # A ready editor can have been opened by the Hub or another script. Do not silently adopt it.
    if "graphics" not in status:
        return status
    expected = configured_driver(env)
    graphics = status["graphics"]
    if expected and graphics.get("mode") != "nographics" and (
            graphics.get("mode") != "force-vulkan" or graphics.get("vulkan_driver") != expected):
        return {**status, "graphics_error": True,
                "error": f"Editor {status['pid']} did not start with -force-vulkan and {expected}. "
                         "Use an isolated copy or restart --force when safe to close this editor."}
    return status
