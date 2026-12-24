"""Package a verified bare player for portals serving their own HTML."""

import argparse
import hashlib
import json
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

from pipeline import dir_hashes
from player import file, read, sha
from strip import verify_bare_exports


def check_report(report):
    if (report["status"] != "PASS" or not report["releaseBare"] or not report["reproducible"]
            or not (report["negativeCheck"] or {}).get("ok") or report["bareDiagnosticExports"] != []):
        raise ValueError("Expected a reproducible bare release with a successful negative probe")
    for key in ("validationSummary", "bareValidationSummary"):
        result = report[key]
        if (not result or not result["total"] or result["passed"] != result["total"]
                or result["failed"] or result["traps"] or result["audioFailed"]):
            raise ValueError(f"Unverified release: {key}")


def package(run, output):
    report = json.loads((run / "report.json").read_text())
    check_report(report)
    ship = run / "ship"
    hashes = dir_hashes(ship)
    expected = "".join(f"{digest}  {name}\n" for name, digest in hashes.items())
    if (run / "ship.sha256").read_text() != expected:
        raise ValueError("Player changed after verification")
    suite = json.loads((run / "validate-bare/suite-report.json").read_text())
    wasm = read(ship, ".wasm.br")
    if (suite["summary"] != report["bareValidationSummary"] or suite["wasm"] != sha(wasm)
            or suite["framework"] != sha(read(ship, ".framework.js.br")) or verify_bare_exports(wasm)):
        raise ValueError("Player differs from the verified bare build")
    names = []
    for suffix in (".data.br", ".framework.js.br", ".loader.js", ".wasm.br"):
        path = file(ship, suffix)
        if path.name != hashlib.md5(path.read_bytes()).hexdigest() + suffix:
            raise ValueError(f"Invalid content hash for {path.name}")
        names.append(path.relative_to(ship).as_posix())
    if set(names) != {name for name in hashes if name.startswith("Build/")}:
        raise ValueError("Unexpected files in Build/")
    names.extend(name for name in hashes if name.startswith("StreamingAssets/"))
    with ZipFile(output, "x") as archive:
        for name in sorted(names):
            archive.writestr(ZipInfo(name), (ship / name).read_bytes(), compress_type=ZIP_DEFLATED)
    with ZipFile(output) as archive:
        for name in names:
            if sha(archive.read(name)) != hashes[name]:
                raise ValueError(f"ZIP verification failed for {name}")
    return len(names)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("run", type=Path)
    cli.add_argument("output", type=Path)
    args = cli.parse_args()
    print(f"{package(args.run, args.output)} files in {args.output}")
