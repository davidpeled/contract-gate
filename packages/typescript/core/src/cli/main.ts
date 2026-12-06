#!/usr/bin/env node
import { promises as fs } from 'node:fs';
import { parseArgs } from 'node:util';
import { CheckApiCompatibility, CheckEvents, GateReport } from '../application';
import {
  FileConsumerManifestSource,
  FileContractSource,
  loadPolicy,
  registrySourceFromLocation,
  renderReport,
  ReportFormat,
} from '../infrastructure';

const USAGE = `contract-gate <command> [options]

Commands
  api      Compare two API contracts (OpenAPI, GraphQL SDL, protobuf)
             --base <path|git:REF:path>  --head <path|git:REF:path>
             [--format auto|openapi|graphql|proto] [--label <name>]...
  events   Check an event registry and its consumers
             --head <registry> [--base <registry>] [--manifest <file|dir>]...
             registry: a schema directory (JSON Schema or Avro .avsc), an AsyncAPI document,
             git:REF:<either>, or confluent:https://<schema registry> (SCHEMA_REGISTRY_USERNAME/PASSWORD)
             manifest: *.consumer.json or an AsyncAPI document of the consumer, or a directory of them

Common options
  --policy <file>     Policy file (default contract-gate.json)
  --report <format>   text | markdown | json (default text)
  --output <file>     Also write the report to a file
Exit codes: 0 pass, 1 gate failed, 2 usage or input error.`;

export async function run(argv: string[]): Promise<number> {
  const [command, ...rest] = argv;
  if (!command || command === '--help' || command === '-h') {
    console.log(USAGE);
    return command ? 0 : 2;
  }
  const { values } = parseArgs({
    args: rest,
    options: {
      base: { type: 'string' },
      head: { type: 'string' },
      format: { type: 'string', default: 'auto' },
      label: { type: 'string', multiple: true, default: [] },
      labels: { type: 'string' },
      manifest: { type: 'string', multiple: true, default: [] },
      policy: { type: 'string', default: 'contract-gate.json' },
      report: { type: 'string', default: 'text' },
      output: { type: 'string' },
    },
  });
  const policy = await loadPolicy(values.policy);
  let report: GateReport;
  if (command === 'api') {
    if (!values.base || !values.head) throw new UsageError('api needs --base and --head');
    const labels = [...(values.label ?? []), ...(values.labels ?? '').split(',').map((l) => l.trim()).filter(Boolean)];
    report = await new CheckApiCompatibility().execute({
      base: FileContractSource.fromLocation(values.base, values.format),
      head: FileContractSource.fromLocation(values.head, values.format),
      context: { labels },
      policy: policy.api,
    });
  } else if (command === 'events') {
    if (!values.head) throw new UsageError('events needs --head');
    report = await new CheckEvents().execute({
      base: values.base ? registrySourceFromLocation(values.base) : undefined,
      head: registrySourceFromLocation(values.head),
      manifests: values.manifest?.length ? new FileConsumerManifestSource(values.manifest) : undefined,
      policy: policy.events,
    });
  } else {
    throw new UsageError(`unknown command "${command}"`);
  }
  const text = renderReport(report, values.report as ReportFormat);
  console.log(text);
  if (values.output) await fs.writeFile(values.output, text + '\n');
  const outcome = report.kind === 'api' ? report.decision.outcome : report.outcome;
  return outcome === 'pass' ? 0 : 1;
}

class UsageError extends Error {}

if (require.main === module) {
  run(process.argv.slice(2)).then(
    (code) => process.exit(code),
    (err) => {
      console.error(`contract-gate: ${err.message}`);
      if (err instanceof UsageError) console.error(USAGE);
      process.exit(2);
    },
  );
}
