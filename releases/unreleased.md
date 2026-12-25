# Not released yet

Steps for the games from the commits after the last tag, the format is in [README](README.md). A new step is added at the end in the same
commit as the change. At a release the steps move to `<version>.md`, only this header stays here.

## Check the behaviour

- `IClientTelemetrySwitch` (`ClientTelemetrySettingsState.IsEnabled`) is now `true` by default when its row in `configs` has never been written. An explicit `false` saved via the Features page stays off across restarts and deploys.
