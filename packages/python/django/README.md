# contract-gate-django

Contract Gate adapter (top layer) for Django APIs.

| Stack | Source |
| --- | --- |
| [Django Ninja](https://django-ninja.dev) | `NinjaContractSource(api, path_prefix="")` |
| Django REST framework + [drf-spectacular](https://drf-spectacular.readthedocs.io) | `DrfSpectacularContractSource(urlconf=None)` |

Both need configured Django settings, as in your own tests.

```python
from contract_gate_django import DrfSpectacularContractSource, export_openapi

export_openapi(DrfSpectacularContractSource(), "openapi.json")  # snapshot for the CLI / GitHub Action
```

`python manage.py spectacular --file openapi.yaml` produces the same document without this package. Note that DRF accepts JSON, form and multipart bodies by default, so a body change is reported once per media type unless you narrow `DEFAULT_PARSER_CLASSES`.
