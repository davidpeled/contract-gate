import { ContractParser } from '../../application/ports';
import { ApiContract } from '../../domain/api';
import { GraphQlParser } from './graphql-parser';
import { OpenApiParser } from './openapi-parser';
import { ProtoParser } from './proto-parser';

/** Picks a parser by explicit format or by sniffing. New schema languages register here. */
export class ParserRegistry {
  private readonly parsers: ContractParser[];

  constructor(parsers: ContractParser[] = [new ProtoParser(), new GraphQlParser(), new OpenApiParser()]) {
    this.parsers = [...parsers];
  }

  register(parser: ContractParser): this {
    this.parsers.unshift(parser);
    return this;
  }

  get formats(): string[] {
    return this.parsers.map((p) => p.format);
  }

  parse(text: string, fileName: string, format: string = 'auto'): ApiContract {
    const parser =
      format === 'auto'
        ? this.parsers.find((p) => p.canParse(fileName, text))
        : this.parsers.find((p) => p.format === format);
    if (!parser) throw new Error(`No parser for ${fileName} (format "${format}"). Known formats: ${this.formats.join(', ')}.`);
    return parser.parse(text, fileName);
  }
}
