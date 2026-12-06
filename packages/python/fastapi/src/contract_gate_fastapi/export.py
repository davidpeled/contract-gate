"""contract-gate-fastapi module:app --output openapi.json"""

from __future__ import annotations

import argparse
import importlib
import sys

from . import export_openapi


def load_app(target: str):
    module_name, _, attr = target.partition(":")
    module = importlib.import_module(module_name)
    obj = module
    for part in (attr or "app").split("."):
        obj = getattr(obj, part)
    return obj() if callable(obj) and not hasattr(obj, "openapi") else obj


def main(argv=None) -> int:
    p = argparse.ArgumentParser(prog="contract-gate-fastapi", description="Export a FastAPI app's OpenAPI document.")
    p.add_argument("app", help="module:attribute, for example myservice.main:app or myservice.main:create_app")
    p.add_argument("--output", default="openapi.json")
    args = p.parse_args(argv)
    sys.path.insert(0, ".")
    export_openapi(load_app(args.app), args.output)
    print(f"wrote {args.output}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
