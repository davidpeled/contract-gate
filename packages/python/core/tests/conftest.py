from pathlib import Path

import pytest

CONFORMANCE = Path(__file__).resolve().parents[4] / "conformance"


@pytest.fixture
def conformance() -> Path:
    return CONFORMANCE
