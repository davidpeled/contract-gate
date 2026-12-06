"""Event registry aggregate and its rules: immutability of published versions and consumer coverage."""

from __future__ import annotations

import json
from dataclasses import dataclass, field
from typing import Any, Literal, Optional

VersionStatus = Literal["active", "deprecated", "sunset"]
STATUS_RANK = {"active": 0, "deprecated": 1, "sunset": 2}
ViolationSeverity = Literal["info", "warning", "error"]


@dataclass
class EventVersion:
    version: int
    status: VersionStatus = "active"
    schema_hash: Optional[str] = None
    schema: Any = None


@dataclass
class EventDefinition:
    name: str
    versions: list[EventVersion] = field(default_factory=list)


@dataclass
class EventRegistry:
    events: dict[str, EventDefinition] = field(default_factory=dict)


@dataclass
class ConsumerManifest:
    service: str
    consumes: dict[str, list[int]]


@dataclass(frozen=True)
class Violation:
    rule_id: str
    severity: ViolationSeverity
    subject: str
    message: str


def canonical_json(value: Any) -> str:
    return json.dumps(value, sort_keys=True, separators=(",", ":"), ensure_ascii=False)


class RegistryEvolutionChecker:
    def check_integrity(self, registry: EventRegistry) -> list[Violation]:
        out: list[Violation] = []
        for d in registry.events.values():
            versions = sorted(d.versions, key=lambda v: v.version)
            for v in versions:
                if v.schema_hash is None:
                    out.append(Violation("EVT005", "error", f"{d.name}/v{v.version}", f"{d.name} v{v.version} is listed but has no schema file."))
            for prev, cur in zip(versions, versions[1:]):
                if cur.version != prev.version + 1:
                    out.append(
                        Violation("EVT003", "error", f"{d.name}/v{cur.version}", f"{d.name} jumps from v{prev.version} to v{cur.version}; versions must be contiguous.")
                    )
        return out

    def check_evolution(self, base: EventRegistry, head: EventRegistry) -> list[Violation]:
        out: list[Violation] = []
        for name, bdef in base.events.items():
            hdef = head.events.get(name)
            if hdef is None:
                if any(v.status != "sunset" for v in bdef.versions):
                    out.append(Violation("EVT007", "error", name, f"Event {name} was removed while some versions are not sunset."))
                continue
            hv_by = {v.version: v for v in hdef.versions}
            for bv in bdef.versions:
                subject = f"{name}/v{bv.version}"
                hv = hv_by.get(bv.version)
                if hv is None:
                    if bv.status == "sunset":
                        out.append(Violation("EVT002", "info", subject, f"Sunset version {subject} was removed."))
                    else:
                        out.append(Violation("EVT002", "error", subject, f"Published version {subject} was removed before being sunset."))
                    continue
                if bv.schema_hash is not None and hv.schema_hash is not None and bv.schema_hash != hv.schema_hash:
                    nxt = max(v.version for v in hdef.versions) + 1
                    out.append(Violation("EVT001", "error", subject, f"Published schema {subject} was modified. Add v{nxt} instead."))
                if STATUS_RANK[hv.status] < STATUS_RANK[bv.status]:
                    out.append(Violation("EVT004", "error", subject, f"{subject} status moved back from {bv.status} to {hv.status}."))
        for name, hdef in head.events.items():
            known = {v.version for v in base.events[name].versions} if name in base.events else set()
            for hv in hdef.versions:
                if hv.version not in known:
                    out.append(Violation("EVT010", "info", f"{name}/v{hv.version}", f"{name} v{hv.version} was added."))
        return out


class ConsumerCoverageChecker:
    def check(self, registry: EventRegistry, manifests: list[ConsumerManifest]) -> list[Violation]:
        out: list[Violation] = []
        for m in manifests:
            for event, handled in m.consumes.items():
                subject = f"{m.service} -> {event}"
                d = registry.events.get(event)
                if d is None:
                    out.append(Violation("CON003", "error", subject, f"{m.service} consumes {event}, which is not in the registry."))
                    continue
                known = {v.version: v for v in d.versions}
                for version in handled:
                    v = known.get(version)
                    if v is None:
                        out.append(Violation("CON004", "error", f"{subject}/v{version}", f"{m.service} handles {event} v{version}, which is not in the registry."))
                    elif v.status == "sunset":
                        out.append(Violation("CON005", "info", f"{subject}/v{version}", f"{m.service} still handles sunset {event} v{version}; the handler can be removed."))
                for v in d.versions:
                    if v.version in handled:
                        continue
                    if v.status == "active":
                        out.append(Violation("CON001", "error", f"{subject}/v{v.version}", f"{m.service} does not handle active {event} v{v.version}."))
                    elif v.status == "deprecated":
                        out.append(Violation("CON002", "warning", f"{subject}/v{v.version}", f"{m.service} does not handle deprecated {event} v{v.version}."))
        return out
