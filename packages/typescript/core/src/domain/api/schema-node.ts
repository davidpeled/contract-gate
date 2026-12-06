/** A primitive JSON value allowed in an enum. */
export type EnumValue = string | number | boolean | null;

/** Numeric and string constraints that a schema can declare. */
export interface SchemaConstraints {
  minLength?: number;
  maxLength?: number;
  minimum?: number;
  maximum?: number;
  minItems?: number;
  maxItems?: number;
  pattern?: string;
}

/**
 * The normalized, source-independent shape of a value.
 * Every adapter (OpenAPI, GraphQL, protobuf, framework generators) produces this model.
 */
export interface SchemaNode {
  /** object, array, string, integer, number, boolean. Undefined means "any" or a composite we do not compare. */
  type?: string;
  nullable?: boolean;
  enum?: EnumValue[];
  properties?: Record<string, SchemaNode>;
  required?: string[];
  items?: SchemaNode;
  constraints?: SchemaConstraints;
  /** Name of the named type this node came from (component, GraphQL type, proto message). */
  ref?: string;
  /** Protobuf field number, used to detect wire-incompatible renumbering. */
  fieldNumber?: number;
}

export const UPPER_BOUNDS = ['maxLength', 'maximum', 'maxItems'] as const;
export const LOWER_BOUNDS = ['minLength', 'minimum', 'minItems'] as const;
