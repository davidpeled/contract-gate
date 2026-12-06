import { execFileSync } from 'node:child_process';
import { mkdtempSync, writeFileSync, mkdirSync, cpSync } from 'node:fs';
import { tmpdir } from 'node:os';
import * as path from 'node:path';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { run } from '../src/cli/main';

const CONF = path.resolve(__dirname, '../../../../conformance');

describe('cli', () => {
  let cwd: string;
  beforeEach(() => vi.spyOn(console, 'log').mockImplementation(() => {}));
  afterEach(() => {
    vi.restoreAllMocks();
    if (cwd) process.chdir(cwd);
  });

  it('fails a breaking change and passes it with a label', async () => {
    const dir = path.join(CONF, 'api', 'operation-removed');
    const args = ['api', '--base', path.join(dir, 'base.json'), '--head', path.join(dir, 'head.json'), '--policy', 'none.json'];
    expect(await run(args)).toBe(1);
    expect(await run([...args, '--labels', 'docs, semver:major'])).toBe(0);
  });

  it('reads the base from a git revision', async () => {
    cwd = process.cwd();
    const repo = mkdtempSync(path.join(tmpdir(), 'cg-git-'));
    const git = (...a: string[]) => execFileSync('git', a, { cwd: repo, stdio: 'ignore' });
    git('init', '-q', '-b', 'main');
    git('config', 'user.email', 'ci@example.com');
    git('config', 'user.name', 'ci');
    cpSync(path.join(CONF, 'api', 'operation-removed', 'base.json'), path.join(repo, 'openapi.json'));
    mkdirSync(path.join(repo, 'events'));
    cpSync(path.join(CONF, 'events', 'published-version-modified', 'base'), path.join(repo, 'events'), { recursive: true });
    git('add', '.');
    git('commit', '-q', '-m', 'base');
    cpSync(path.join(CONF, 'api', 'operation-removed', 'head.json'), path.join(repo, 'openapi.json'));
    cpSync(path.join(CONF, 'events', 'published-version-modified', 'head'), path.join(repo, 'events'), { recursive: true });
    writeFileSync(path.join(repo, 'contract-gate.json'), JSON.stringify({ api: { ignoreRules: ['API001'] } }));
    process.chdir(repo);

    expect(await run(['api', '--base', 'git:main:openapi.json', '--head', 'openapi.json'])).toBe(0);
    expect(await run(['events', '--base', 'git:main:events', '--head', 'events', '--report', 'markdown'])).toBe(1);
    expect(await run(['events', '--base', 'git:main:events', '--head', 'git:main:events'])).toBe(0);
  });
});
