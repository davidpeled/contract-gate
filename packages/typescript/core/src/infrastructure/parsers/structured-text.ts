import { parse as parseYaml } from 'yaml';

/** Parses JSON or YAML text. */
export function parseStructured(text: string): unknown {
  const trimmed = text.trimStart();
  if (trimmed.startsWith('{') || trimmed.startsWith('[')) return JSON.parse(text);
  return parseYaml(text);
}
