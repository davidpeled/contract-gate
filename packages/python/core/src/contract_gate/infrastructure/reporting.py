"""Report rendering: text, markdown (PR comments, job summaries) and json."""

from __future__ import annotations

import json
from dataclasses import asdict

from ..application import ApiGateReport, EventGateReport

ICON = {"breaking": "🔴", "error": "🔴", "warning": "🟡", "info": "🔵"}


def _camel(d):
    if isinstance(d, dict):
        return {"".join(w.capitalize() if i else w for i, w in enumerate(k.split("_"))): _camel(v) for k, v in d.items()}
    if isinstance(d, list):
        return [_camel(x) for x in d]
    return d


def render_report(report: ApiGateReport | EventGateReport, fmt: str = "text") -> str:
    if fmt == "json":
        return json.dumps(_camel(asdict(report)), indent=2, ensure_ascii=False)
    if isinstance(report, ApiGateReport):
        d = report.decision
        head = f"API contract gate: {d.outcome.upper()}{' (waived)' if d.waived else ''}"
        if fmt == "text":
            lines = [head, d.reason, f"base {report.base_source} @ {report.base_version}", f"head {report.head_source} @ {report.head_version}"]
            lines += [f"  [{c.severity}] {c.rule_id} {c.location}: {c.message}" for c in report.changes]
            return "\n".join(lines)
        rows = [f"| {ICON[c.severity]} {c.severity} | {c.rule_id} | `{c.location}` | {c.message} |" for c in report.changes]
        table = ["| Severity | Rule | Location | Change |", "| --- | --- | --- | --- |", *rows] if rows else ["No contract changes."]
        return "\n".join(
            [f"### {'✅' if d.outcome == 'pass' else '❌'} {head}", "", d.reason, "", f"Base `{report.base_version}` → head `{report.head_version}`", "", *table]
        )
    head = f"Event schema gate: {report.outcome.upper()}"
    if fmt == "text":
        return "\n".join([head, report.reason, *[f"  [{v.severity}] {v.rule_id} {v.subject}: {v.message}" for v in report.violations]])
    rows = [f"| {ICON[v.severity]} {v.severity} | {v.rule_id} | `{v.subject}` | {v.message} |" for v in report.violations]
    table = ["| Severity | Rule | Subject | Finding |", "| --- | --- | --- | --- |", *rows] if rows else ["No findings."]
    return "\n".join([f"### {'✅' if report.outcome == 'pass' else '❌'} {head}", "", report.reason, "", *table])
