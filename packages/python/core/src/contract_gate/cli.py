"""contract-gate command line, same surface as the TypeScript and .NET CLIs."""

from __future__ import annotations

import argparse
import sys
from pathlib import Path
from typing import Optional

from .application import CheckApiCompatibility, CheckEvents
from .domain import GatePolicy
from .infrastructure import (
    FileConsumerManifestSource,
    FileContractSource,
    load_policy_file,
    registry_source_from_location,
    render_report,
)


def _parser() -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(prog="contract-gate", description="API breaking-change and event schema gates.")
    sub = p.add_subparsers(dest="command", required=True)
    common = argparse.ArgumentParser(add_help=False)
    common.add_argument("--policy", default="contract-gate.json")
    common.add_argument("--report", choices=["text", "markdown", "json"], default="text")
    common.add_argument("--output")
    api = sub.add_parser("api", parents=[common], help="Compare two API contracts")
    api.add_argument("--base", required=True, help="path or git:REF:path")
    api.add_argument("--head", required=True, help="path or git:REF:path")
    api.add_argument("--format", default="auto", choices=["auto", "openapi", "graphql", "proto"])
    api.add_argument("--label", action="append", default=[])
    api.add_argument("--labels", default="", help="comma separated PR labels")
    ev = sub.add_parser("events", parents=[common], help="Check an event registry and its consumers")
    ev.add_argument("--head", required=True, help="schema dir (JSON Schema/Avro), AsyncAPI file, git:REF:<either> or confluent:https://host")
    ev.add_argument("--base")
    ev.add_argument("--manifest", action="append", default=[])
    return p


def main(argv: Optional[list[str]] = None) -> int:
    try:
        args = _parser().parse_args(argv)
    except SystemExit as e:
        return 0 if e.code == 0 else 2
    try:
        policy = GatePolicy.from_dict(load_policy_file(args.policy))
        if args.command == "api":
            labels = args.label + [l.strip() for l in args.labels.split(",") if l.strip()]
            report = CheckApiCompatibility().execute(
                FileContractSource.from_location(args.base, args.format),
                FileContractSource.from_location(args.head, args.format),
                labels,
                policy.api,
            )
        else:
            report = CheckEvents().execute(
                registry_source_from_location(args.head),
                registry_source_from_location(args.base) if args.base else None,
                FileConsumerManifestSource(args.manifest) if args.manifest else None,
                policy.events,
            )
    except Exception as e:  # noqa: BLE001
        print(f"contract-gate: {e}", file=sys.stderr)
        return 2
    text = render_report(report, args.report)
    print(text)
    if args.output:
        Path(args.output).write_text(text + "\n", encoding="utf-8")
    return 0 if report.outcome == "pass" else 1


if __name__ == "__main__":
    sys.exit(main())
