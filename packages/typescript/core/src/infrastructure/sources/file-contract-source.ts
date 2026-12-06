import { ApiContractSource } from '../../application/ports';
import { ApiContract } from '../../domain/api';
import { FileTree, resolveLocation } from '../files/file-tree';
import { ParserRegistry } from '../parsers/parser-registry';

/** Loads a contract file from the working tree or from a git revision ("git:origin/main:openapi.json"). */
export class FileContractSource implements ApiContractSource {
  constructor(
    private readonly tree: FileTree,
    private readonly path: string,
    private readonly format = 'auto',
    private readonly parsers = new ParserRegistry(),
  ) {}

  static fromLocation(location: string, format = 'auto', parsers = new ParserRegistry()): FileContractSource {
    const { tree, path } = resolveLocation(location);
    return new FileContractSource(tree, path, format, parsers);
  }

  get description(): string {
    return `${this.path} (${this.tree.label})`;
  }

  async load(): Promise<ApiContract> {
    const text = await this.tree.read(this.path);
    if (text === undefined) throw new Error(`Contract file not found: ${this.description}`);
    return this.parsers.parse(text, this.path, this.format);
  }
}

/** Wraps a contract that is already in memory, for example one built by a framework adapter. */
export class InMemoryContractSource implements ApiContractSource {
  constructor(private readonly contract: ApiContract, readonly description = 'in-memory contract') {}
  async load(): Promise<ApiContract> {
    return this.contract;
  }
}
