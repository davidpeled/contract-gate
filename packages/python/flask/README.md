# contract-gate-flask

Contract Gate adapter (top layer) for Flask. Flask has no schema of its own, so the contract comes from the library that documents the app:

| Library | Pass to `FlaskContractSource` |
| --- | --- |
| [flask-openapi3](https://github.com/luolingchun/flask-openapi3) | the `OpenAPI` app |
| [flask-smorest](https://github.com/marshmallow-code/flask-smorest) | the `Api` object |
| [apispec](https://github.com/marshmallow-code/apispec) | the `APISpec` |
| anything else | a dict or a function returning the OpenAPI document |

```python
from contract_gate_flask import FlaskContractSource, export_openapi, undocumented_routes

contract = FlaskContractSource(api).load()
export_openapi(api, "openapi.json")  # snapshot for the CLI / GitHub Action

# In a test: routes Flask serves but the contract does not describe escape the gate.
assert undocumented_routes(app, contract, ignore=lambda p: p.startswith("/openapi")) == []
```
