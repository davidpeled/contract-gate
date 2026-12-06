"""Use cases and the ports that infrastructure adapters implement."""

from __future__ import annotations

from dataclasses import dataclass, field
from typing import Optional, Protocol, runtime_checkable

from ..domain import (
    ApiContract,
    ApiGatePolicy,
    Change,
    ConsumerCoverageChecker,
    ConsumerManifest,
    ContractDiffer,
    EventGatePolicy,
    EventRegistry,
    GateDecision,
    RegistryEvolutionChecker,
    Violation,
    decide_api_gate,
)


@runtime_checkable
class ApiContractSource(Protocol):
    """Port: anything that yields a normalized contract (a file, a git revision, a FastAPI app, ...)."""

    description: str

    def load(self) -> ApiContract: ...


@runtime_checkable
class ContractParser(Protocol):
    """Port: turns schema text of one language (OpenAPI, GraphQL, ...) into a contract."""

    format: str

    def can_parse(self, file_name: str, text: str) -> bool: ...

    def parse(self, text: str, file_name: str = "") -> ApiContract: ...


class EventRegistrySource(Protocol):
    description: str

    def load(self) -> EventRegistry: ...


class ConsumerManifestSource(Protocol):
    def load(self) -> list[ConsumerManifest]: ...


@dataclass
class ApiGateReport:
    base_source: str
    base_version: str
    head_source: str
    head_version: str
    changes: list[Change]
    decision: GateDecision
    kind: str = "api"

    @property
    def outcome(self) -> str:
        return self.decision.outcome


@dataclass
class EventGateReport:
    violations: list[Violation]
    outcome: str
    reason: str
    kind: str = "events"


class CheckApiCompatibility:
    """Use case: is the proposed contract compatible with the published one?"""

    def __init__(self, differ: Optional[ContractDiffer] = None) -> None:
        self._differ = differ or ContractDiffer()

    def execute(
        self,
        base: ApiContractSource,
        head: ApiContractSource,
        labels: Optional[list[str]] = None,
        policy: Optional[ApiGatePolicy] = None,
    ) -> ApiGateReport:
        b, h = base.load(), head.load()
        changes = self._differ.diff(b, h)
        decision = decide_api_gate(changes, b.version, h.version, labels or [], policy)
        return ApiGateReport(base.description, b.version, head.description, h.version, changes, decision)


class CheckEvents:
    """Use case: registry immutability plus consumer coverage."""

    def __init__(self) -> None:
        self._evolution = RegistryEvolutionChecker()
        self._coverage = ConsumerCoverageChecker()

    def execute(
        self,
        head: EventRegistrySource,
        base: Optional[EventRegistrySource] = None,
        manifests: Optional[ConsumerManifestSource] = None,
        policy: Optional[EventGatePolicy] = None,
    ) -> EventGateReport:
        policy = policy or EventGatePolicy()
        h = head.load()
        violations = list(self._evolution.check_integrity(h))
        if base is not None:
            violations += self._evolution.check_evolution(base.load(), h)
        if manifests is not None:
            violations += self._coverage.check(h, manifests.load())
        blocking = [v for v in violations if v.severity == "error" and v.rule_id not in policy.ignore_rules]
        return EventGateReport(
            violations,
            "fail" if blocking else "pass",
            f"{len(blocking)} blocking violation(s)." if blocking else "Registry and consumers are consistent.",
        )


__all__ = [
    "ApiContractSource",
    "ApiGateReport",
    "CheckApiCompatibility",
    "CheckEvents",
    "ConsumerManifestSource",
    "ContractParser",
    "EventGateReport",
    "EventRegistrySource",
]
