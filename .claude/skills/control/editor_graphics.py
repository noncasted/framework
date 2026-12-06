import json
from pathlib import Path

from common import ControlError


def configure_vulkan(args, env):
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

    args.append("-force-vulkan")
    env["VK_DRIVER_FILES"] = driver
