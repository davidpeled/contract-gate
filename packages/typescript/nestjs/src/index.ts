import type { INestApplication } from '@nestjs/common';
import { DocumentBuilder, OpenAPIObject, SwaggerModule } from '@nestjs/swagger';
import { ApiContract, ApiContractSource, OpenApiParser } from '@contract-gate/core';
import { promises as fs } from 'node:fs';

export interface NestJsSourceOptions {
  /** Customize the document (title, version, servers, security). The version drives the major-bump waiver. */
  configure?: (builder: DocumentBuilder) => DocumentBuilder;
  /** Close the application after the document is generated. Default true. */
  close?: boolean;
  description?: string;
}

/** Builds the OpenAPI document of a NestJS application without starting an HTTP listener. */
export async function createNestJsOpenApiDocument(app: INestApplication, options: NestJsSourceOptions = {}): Promise<OpenAPIObject> {
  await app.init();
  const builder = (options.configure ?? ((b) => b))(new DocumentBuilder());
  return SwaggerModule.createDocument(app, builder.build());
}

/**
 * Infrastructure adapter (schema source) for NestJS. Everything above it, the diff, the policy
 * and the reports, comes from @contract-gate/core and is shared with every other source.
 */
export class NestJsContractSource implements ApiContractSource {
  readonly description: string;

  constructor(private readonly appFactory: () => Promise<INestApplication>, private readonly options: NestJsSourceOptions = {}) {
    this.description = options.description ?? 'NestJS application';
  }

  async load(): Promise<ApiContract> {
    const app = await this.appFactory();
    try {
      const doc = await createNestJsOpenApiDocument(app, this.options);
      return new OpenApiParser().fromDocument(doc as unknown as Record<string, unknown>);
    } finally {
      if (this.options.close !== false) await app.close();
    }
  }
}

/** Writes the document to disk, typically in a build step so CI can diff it against the base branch. */
export async function writeNestJsOpenApi(app: INestApplication, file: string, options: NestJsSourceOptions = {}): Promise<OpenAPIObject> {
  const doc = await createNestJsOpenApiDocument(app, options);
  await fs.writeFile(file, JSON.stringify(doc, null, 2) + '\n');
  return doc;
}
