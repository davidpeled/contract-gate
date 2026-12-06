// Retargets every reference to the hosting GitHub repository (for forks).
//   node tools/set-repo.mjs my-org/contract-gate
import { readdirSync, readFileSync, statSync, writeFileSync } from 'node:fs';
import path from 'node:path';

const repo = process.argv[2];
const current = process.argv[3] ?? 'davidpeled/contract-gate';
if (!/^[\w.-]+\/[\w.-]+$/.test(repo ?? '')) {
  console.error('usage: node tools/set-repo.mjs <owner>/<repo>');
  process.exit(2);
}
const root = path.resolve(import.meta.dirname, '..');
const skip = new Set(['node_modules', '.git', '.nx', '.venv', 'dist', 'bin', 'obj', 'tools']);
let changed = 0;
const walk = (dir) => {
  for (const name of readdirSync(dir)) {
    if (skip.has(name)) continue;
    const file = path.join(dir, name);
    if (statSync(file).isDirectory()) walk(file);
    else if (/\.(md|ya?ml|json|sh|ts|py|cs|Dockerfile)$|^Dockerfile$/.test(name)) {
      const text = readFileSync(file, 'utf8');
      if (text.includes(current)) {
        writeFileSync(file, text.replaceAll(current, repo));
        changed++;
      }
    }
  }
};
walk(root);
console.log(`updated ${changed} file(s) to ${repo}`);
