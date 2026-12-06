"""File access over the working tree or a git revision."""

from __future__ import annotations

import json
import os
import re
import subprocess
from pathlib import Path
from typing import Optional, Protocol


class FileTree(Protocol):
    label: str

    def read(self, path: str) -> Optional[str]: ...

    def list(self, directory: str) -> list[str]: ...


class LocalFileTree:
    def __init__(self, root: str | os.PathLike = ".") -> None:
        self.root = Path(root)
        self.label = "working tree"

    def read(self, path: str) -> Optional[str]:
        p = self.root / path
        return p.read_text(encoding="utf-8") if p.is_file() else None

    def list(self, directory: str) -> list[str]:
        base = self.root / directory
        if not base.is_dir():
            return []
        return sorted(str(p.relative_to(self.root)).replace(os.sep, "/") for p in base.rglob("*") if p.is_file())


class GitFileTree:
    """Reads files at a git revision such as origin/main, without a checkout."""

    def __init__(self, ref: str, cwd: str | os.PathLike = ".") -> None:
        self.ref = ref
        self.cwd = str(cwd)
        self.label = f"git {ref}"

    def _git(self, *args: str) -> Optional[str]:
        r = subprocess.run(["git", *args], cwd=self.cwd, capture_output=True, text=True)
        return r.stdout if r.returncode == 0 else None

    def read(self, path: str) -> Optional[str]:
        return self._git("show", f"{self.ref}:{_git_path(path)}")

    def list(self, directory: str) -> list[str]:
        out = self._git("ls-tree", "-r", "--name-only", self.ref, "--", _git_path(directory))
        return sorted(line for line in (out or "").splitlines() if line)


def _git_path(p: str) -> str:
    p = p.replace("\\", "/")
    return p[2:] if p.startswith("./") else p


def resolve_location(location: str, cwd: str | os.PathLike = ".") -> tuple[FileTree, str]:
    """'git:<ref>:<path>' reads from a git revision; anything else is a local path."""
    m = re.match(r"^git:([^:]+):(.*)$", location)
    if m:
        return GitFileTree(m.group(1), cwd), m.group(2)
    return LocalFileTree(cwd), location


def parse_structured(text: str):
    """Parses JSON, or YAML when PyYAML is installed."""
    stripped = text.lstrip()
    if stripped.startswith("{") or stripped.startswith("["):
        return json.loads(text)
    try:
        import yaml
    except ImportError as e:  # pragma: no cover
        raise RuntimeError("YAML input needs PyYAML: pip install contract-gate[yaml]") from e
    return yaml.safe_load(text)
