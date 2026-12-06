// Validates that every conformance case is well formed, so a broken fixture fails fast in CI.
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import path from 'node:path';

const root = path.resolve(import.meta.dirname, '..', 'conformance');
const errors = [];
for (const kind of ['api', 'events']) {
  for (const name of readdirSync(path.join(root, kind))) {
    const dir = path.join(root, kind, name);
    const file = path.join(dir, 'case.json');
    if (!existsSync(file)) { errors.push(`${kind}/${name}: missing case.json`); continue; }
    const spec = JSON.parse(readFileSync(file, 'utf8'));
    if (!['pass', 'fail'].includes(spec.expect?.outcome)) errors.push(`${kind}/${name}: expect.outcome must be pass or fail`);
    const list = kind === 'api' ? spec.expect?.changes : spec.expect?.violations;
    if (!Array.isArray(list)) errors.push(`${kind}/${name}: expect list missing`);
    if (kind === 'api') for (const f of [spec.base, spec.head]) if (!existsSync(path.join(dir, f ?? ''))) errors.push(`${kind}/${name}: ${f} missing`);
    if (kind === 'events') {
      if (!existsSync(path.join(dir, spec.head ?? 'head'))) errors.push(`${kind}/${name}: head registry missing`);
      for (const f of [spec.base, ...(spec.manifests ?? [])].filter(Boolean)) if (!existsSync(path.join(dir, f))) errors.push(`${kind}/${name}: ${f} missing`);
    }
  }
}
if (errors.length) { console.error(errors.join('\n')); process.exit(1); }
console.log('conformance fixtures are valid');
