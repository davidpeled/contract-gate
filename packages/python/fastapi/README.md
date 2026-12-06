# contract-gate-fastapi

FastAPI schema source for Contract Gate.

```python
from contract_gate import CheckApiCompatibility
from contract_gate.infrastructure import FileContractSource
from contract_gate_fastapi import FastApiContractSource
from myservice.main import app

report = CheckApiCompatibility().execute(
    FileContractSource.from_location("git:origin/main:openapi.json"),
    FastApiContractSource(app),
)
assert report.outcome == "pass", report.decision.reason
```

Export the document in CI so the generic gate (and the base branch) can use it:

```bash
contract-gate-fastapi myservice.main:app --output openapi.json
```
