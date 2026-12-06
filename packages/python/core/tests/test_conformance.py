"""Runs the shared fixtures in /conformance; every language runs the same cases."""

import json
from pathlib import Path

import pytest

from contract_gate import CheckApiCompatibility, CheckEvents
from contract_gate.infrastructure import FileConsumerManifestSource, FileContractSource, LocalFileTree, registry_source_for

ROOT = Path(__file__).resolve().parents[4] / "conformance"


def tally(items):
    return sorted(f"{r}/{s}" for r, s in items)


@pytest.mark.parametrize("case", sorted(p.name for p in (ROOT / "api").iterdir()))
def test_api_case(case):
    d = ROOT / "api" / case
    spec = json.loads((d / "case.json").read_text())
    tree = LocalFileTree(d)
    report = CheckApiCompatibility().execute(FileContractSource(tree, spec["base"]), FileContractSource(tree, spec["head"]), spec["labels"])
    assert tally((c.rule_id, c.severity) for c in report.changes) == tally((c["rule"], c["severity"]) for c in spec["expect"]["changes"])
    assert report.outcome == spec["expect"]["outcome"]


@pytest.mark.parametrize("case", sorted(p.name for p in (ROOT / "events").iterdir()))
def test_events_case(case):
    d = ROOT / "events" / case
    spec = json.loads((d / "case.json").read_text())
    tree = LocalFileTree(d)
    base = spec.get("base", "base" if (d / "base").exists() else None)
    manifests = spec.get("manifests", ["manifests"] if (d / "manifests").exists() else None)
    report = CheckEvents().execute(
        registry_source_for(tree, spec.get("head", "head")),
        registry_source_for(tree, base) if base else None,
        FileConsumerManifestSource([str(d / m) for m in manifests]) if manifests else None,
    )
    assert tally((v.rule_id, v.severity) for v in report.violations) == tally((v["rule"], v["severity"]) for v in spec["expect"]["violations"])
    assert report.outcome == spec["expect"]["outcome"]
