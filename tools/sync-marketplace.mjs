// Keeps the Copilot skills identical to the Claude Code plugin skills (one source of truth) and
// validates every manifest. Usage: node tools/sync-marketplace.mjs [--check]
import { cpSync, existsSync, readdirSync, readFileSync, rmSync } from 'node:fs';
import path from 'node:path';

const root = path.resolve(import.meta.dirname, '..');
const claudeSkills = path.join(root, 'marketplace/claude/plugins/contract-gate/skills');
const copilotSkills = path.join(root, 'marketplace/copilot/.github/skills');
const check = process.argv.includes('--check');
const errors = [];

function frontmatter(file) {
  const m = /^---\n([\s\S]*?)\n---\n/.exec(readFileSync(file, 'utf8'));
  if (!m) return errors.push(`${path.relative(root, file)}: missing frontmatter`), {};
  return Object.fromEntries(m[1].split('\n').map((l) => l.split(/:\s(.*)/s)).filter((p) => p.length > 1).map(([k, v]) => [k.trim(), v.trim()]));
}

for (const name of readdirSync(claudeSkills)) {
  const fm = frontmatter(path.join(claudeSkills, name, 'SKILL.md'));
  if (fm.name !== name) errors.push(`skill ${name}: frontmatter name must equal the folder name`);
  if (!fm.description) errors.push(`skill ${name}: description is required`);
  const copy = path.join(copilotSkills, name, 'SKILL.md');
  if (check) {
    if (!existsSync(copy) || readFileSync(copy, 'utf8') !== readFileSync(path.join(claudeSkills, name, 'SKILL.md'), 'utf8')) {
      errors.push(`copilot skill ${name} is out of sync: run node tools/sync-marketplace.mjs`);
    }
  }
}
if (!check) {
  rmSync(copilotSkills, { recursive: true, force: true });
  cpSync(claudeSkills, copilotSkills, { recursive: true });
}

for (const f of ['.claude-plugin/marketplace.json', 'marketplace/claude/plugins/contract-gate/.claude-plugin/plugin.json']) {
  try {
    const json = JSON.parse(readFileSync(path.join(root, f), 'utf8'));
    if (!json.name) errors.push(`${f}: name is required`);
  } catch (e) {
    errors.push(`${f}: ${e.message}`);
  }
}
const market = JSON.parse(readFileSync(path.join(root, '.claude-plugin/marketplace.json'), 'utf8'));
for (const p of market.plugins ?? []) {
  if (typeof p.source === 'string' && !existsSync(path.join(root, p.source))) errors.push(`marketplace plugin ${p.name}: ${p.source} does not exist`);
}
for (const dir of ['marketplace/claude/plugins/contract-gate/agents', 'marketplace/copilot/.github/agents']) {
  for (const f of readdirSync(path.join(root, dir))) {
    const fm = frontmatter(path.join(root, dir, f));
    if (!fm.name || !fm.description) errors.push(`${dir}/${f}: name and description are required`);
  }
}

if (errors.length) {
  console.error(errors.join('\n'));
  process.exit(1);
}
console.log(check ? 'marketplace is valid and in sync' : 'copilot skills synced from the Claude plugin');
