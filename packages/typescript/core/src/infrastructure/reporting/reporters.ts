import { ApiGateReport, EventGateReport, GateReport } from '../../application/reports';

export type ReportFormat = 'text' | 'markdown' | 'json';

export function renderReport(report: GateReport, format: ReportFormat): string {
  if (format === 'json') return JSON.stringify(report, null, 2);
  return report.kind === 'api' ? renderApi(report, format) : renderEvents(report, format);
}

const ICON: Record<string, string> = { breaking: '🔴', error: '🔴', warning: '🟡', info: '🔵' };

function renderApi(r: ApiGateReport, format: ReportFormat): string {
  const d = r.decision;
  const head = `API contract gate: ${d.outcome.toUpperCase()}${d.waived ? ' (waived)' : ''}`;
  if (format === 'text') {
    const lines = [head, d.reason, `base ${r.base.source} @ ${r.base.version}`, `head ${r.head.source} @ ${r.head.version}`];
    for (const c of r.changes) lines.push(`  [${c.severity}] ${c.ruleId} ${c.location}: ${c.message}`);
    return lines.join('\n');
  }
  const rows = r.changes.map((c) => `| ${ICON[c.severity]} ${c.severity} | ${c.ruleId} | \`${c.location}\` | ${c.message} |`);
  return [
    `### ${d.outcome === 'pass' ? '✅' : '❌'} ${head}`,
    '',
    d.reason,
    '',
    `Base \`${r.base.version}\` → head \`${r.head.version}\``,
    '',
    ...(rows.length ? ['| Severity | Rule | Location | Change |', '| --- | --- | --- | --- |', ...rows] : ['No contract changes.']),
  ].join('\n');
}

function renderEvents(r: EventGateReport, format: ReportFormat): string {
  const head = `Event schema gate: ${r.outcome.toUpperCase()}`;
  if (format === 'text') {
    return [head, r.reason, ...r.violations.map((v) => `  [${v.severity}] ${v.ruleId} ${v.subject}: ${v.message}`)].join('\n');
  }
  const rows = r.violations.map((v) => `| ${ICON[v.severity]} ${v.severity} | ${v.ruleId} | \`${v.subject}\` | ${v.message} |`);
  return [
    `### ${r.outcome === 'pass' ? '✅' : '❌'} ${head}`,
    '',
    r.reason,
    '',
    ...(rows.length ? ['| Severity | Rule | Subject | Finding |', '| --- | --- | --- | --- |', ...rows] : ['No findings.']),
  ].join('\n');
}
