import { execFileSync } from 'node:child_process';
import { promises as fs } from 'node:fs';
import * as path from 'node:path';

/** Read-only view over files, either the working tree or a git revision. */
export interface FileTree {
  readonly label: string;
  read(file: string): Promise<string | undefined>;
  /** Lists files under a directory, recursively, as paths relative to the tree root. */
  list(dir: string): Promise<string[]>;
}

export class LocalFileTree implements FileTree {
  constructor(private readonly root = process.cwd()) {}
  get label() {
    return 'working tree';
  }

  async read(file: string): Promise<string | undefined> {
    try {
      return await fs.readFile(path.resolve(this.root, file), 'utf8');
    } catch {
      return undefined;
    }
  }

  async list(dir: string): Promise<string[]> {
    const out: string[] = [];
    const walk = async (rel: string) => {
      let entries: import('node:fs').Dirent[];
      try {
        entries = await fs.readdir(path.resolve(this.root, rel), { withFileTypes: true });
      } catch {
        return;
      }
      for (const e of entries) {
        const child = path.posix.join(rel.split(path.sep).join('/'), e.name);
        if (e.isDirectory()) await walk(child);
        else out.push(child);
      }
    };
    await walk(dir);
    return out.sort();
  }
}

/** Reads files as they are at a git revision, such as origin/main, without a checkout. */
export class GitFileTree implements FileTree {
  constructor(readonly ref: string, private readonly cwd = process.cwd()) {}
  get label() {
    return `git ${this.ref}`;
  }

  private git(args: string[]): string {
    return execFileSync('git', args, { cwd: this.cwd, encoding: 'utf8', maxBuffer: 64 * 1024 * 1024, stdio: ['ignore', 'pipe', 'pipe'] });
  }

  async read(file: string): Promise<string | undefined> {
    try {
      return this.git(['show', `${this.ref}:${toGitPath(file)}`]);
    } catch {
      return undefined;
    }
  }

  async list(dir: string): Promise<string[]> {
    try {
      return this.git(['ls-tree', '-r', '--name-only', this.ref, '--', toGitPath(dir)])
        .split('\n')
        .filter(Boolean)
        .sort();
    } catch {
      return [];
    }
  }
}

function toGitPath(p: string): string {
  return p.replace(/\\/g, '/').replace(/^\.\//, '');
}

/**
 * Parses a location string. "git:<ref>:<path>" reads from a git revision; anything else is a local path.
 */
export function resolveLocation(location: string, cwd = process.cwd()): { tree: FileTree; path: string } {
  const m = /^git:([^:]+):(.*)$/.exec(location);
  if (m) return { tree: new GitFileTree(m[1], cwd), path: m[2] };
  return { tree: new LocalFileTree(cwd), path: location };
}
