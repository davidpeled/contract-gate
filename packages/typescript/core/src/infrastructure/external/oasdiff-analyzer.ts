import { execFileSync } from 'node:child_process';
import { Change, Severity } from '../../domain/api';

/**
 * Adapter for oasdiff (https://github.com/oasdiff/oasdiff): maps the output of
 * "oasdiff breaking <base> <head> --format json" onto domain changes, so teams can keep
 * oasdiff's large OpenAPI rule set and still use this gate's policy and reports.
 */
export function mapOasdiffFindings(findings: Array<{ id: string; text?: string; level: number; operation?: string; path?: string }>): Change[] {
  return findings.map((f) => ({
    ruleId: `oasdiff:${f.id}`,
    severity: (f.level >= 3 ? 'breaking' : f.level === 2 ? 'warning' : 'info') as Severity,
    location: [f.operation, f.path].filter(Boolean).join(' '),
    message: f.text ?? f.id,
  }));
}

export function runOasdiff(base: string, head: string, binary = 'oasdiff'): Change[] {
  const out = execFileSync(binary, ['breaking', base, head, '--format', 'json'], { encoding: 'utf8' });
  return mapOasdiffFindings(JSON.parse(out || '[]'));
}
