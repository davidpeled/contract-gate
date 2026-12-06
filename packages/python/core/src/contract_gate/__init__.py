"""Contract Gate for Python: API breaking-change and event schema gates.

Layers (dependencies point inwards):
  domain          schema model, change classification, policy, event rules (no I/O)
  application     use cases and ports
  infrastructure  adapters per schema source (OpenAPI files, git revisions, GraphQL, event registry files)
Framework adapters such as contract-gate-fastapi live in separate packages on top.
"""

from .application import (
    ApiContractSource,
    CheckApiCompatibility,
    CheckEvents,
    ConsumerManifestSource,
    EventRegistrySource,
)
from .domain import (
    ApiContract,
    Change,
    ConsumerManifest,
    ContractDiffer,
    ContractVersion,
    GatePolicy,
    Operation,
    Parameter,
    SchemaNode,
    Violation,
    decide_api_gate,
)

__all__ = [
    "ApiContract",
    "ApiContractSource",
    "Change",
    "CheckApiCompatibility",
    "CheckEvents",
    "ConsumerManifest",
    "ConsumerManifestSource",
    "ContractDiffer",
    "ContractVersion",
    "EventRegistrySource",
    "GatePolicy",
    "Operation",
    "Parameter",
    "SchemaNode",
    "Violation",
    "decide_api_gate",
]
__version__ = "0.1.0"
