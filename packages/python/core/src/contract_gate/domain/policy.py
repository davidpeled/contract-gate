"""Gate policy and the decision it produces. Pure domain logic."""

from __future__ import annotations

import re
from dataclasses import dataclass, field
from typing import Literal, Optional

from .model import SEVERITY_RANK, Change

Outcome = Literal["pass", "fail"]


@dataclass(frozen=True)
class ContractVersion:
    """Value object for "1.4.0", "v2" or "orders.v3"; the major is the first integer."""

    raw: str
    major: Optional[int]

    @staticmethod
    def parse(raw: Optional[str]) -> "ContractVersion":
        text = raw or ""
        m = re.search(r"(\d+)", text)
        return ContractVersion(text, int(m.group(1)) if m else None)

    def is_major_bump_from(self, other: "ContractVersion") -> bool:
        return self.major is not None and other.major is not None and self.major > other.major


@dataclass
class ApiGatePolicy:
    fail_on: str = "breaking"
    allow_breaking_labels: list[str] = field(default_factory=lambda: ["semver:major", "breaking-change-approved"])
    allow_on_major_version_bump: bool = True
    ignore_rules: list[str] = field(default_factory=list)


@dataclass
class EventGatePolicy:
    ignore_rules: list[str] = field(default_factory=list)


@dataclass
class GatePolicy:
    api: ApiGatePolicy = field(default_factory=ApiGatePolicy)
    events: EventGatePolicy = field(default_factory=EventGatePolicy)

    @staticmethod
    def from_dict(raw: Optional[dict]) -> "GatePolicy":
        """Reads the shared contract-gate.json shape (camelCase keys) over the defaults."""
        raw = raw or {}
        api, events = raw.get("api", {}), raw.get("events", {})
        d = ApiGatePolicy()
        return GatePolicy(
            api=ApiGatePolicy(
                fail_on=api.get("failOn", d.fail_on),
                allow_breaking_labels=list(api.get("allowBreakingLabels", d.allow_breaking_labels)),
                allow_on_major_version_bump=bool(api.get("allowOnMajorVersionBump", d.allow_on_major_version_bump)),
                ignore_rules=list(api.get("ignoreRules", [])),
            ),
            events=EventGatePolicy(ignore_rules=list(events.get("ignoreRules", []))),
        )


@dataclass
class GateDecision:
    outcome: Outcome
    waived: bool
    reason: str
    blocking: list[Change]


def decide_api_gate(
    changes: list[Change],
    base_version: str,
    head_version: str,
    labels: list[str],
    policy: Optional[ApiGatePolicy] = None,
) -> GateDecision:
    policy = policy or ApiGatePolicy()
    threshold = SEVERITY_RANK[policy.fail_on]
    blocking = [c for c in changes if c.rule_id not in policy.ignore_rules and SEVERITY_RANK[c.severity] >= threshold]
    if not blocking:
        return GateDecision("pass", False, f"No {policy.fail_on} changes.", blocking)
    label = next((l for l in labels if l in policy.allow_breaking_labels), None)
    if label:
        return GateDecision("pass", True, f'{len(blocking)} blocking change(s) approved by label "{label}".', blocking)
    base, head = ContractVersion.parse(base_version), ContractVersion.parse(head_version)
    if policy.allow_on_major_version_bump and head.is_major_bump_from(base):
        return GateDecision(
            "pass", True, f"{len(blocking)} blocking change(s) accepted by the major version bump {base.raw} -> {head.raw}.", blocking
        )
    return GateDecision(
        "fail",
        False,
        f"{len(blocking)} blocking change(s). Bump the major version or add one of these labels: "
        f"{', '.join(policy.allow_breaking_labels)}.",
        blocking,
    )
