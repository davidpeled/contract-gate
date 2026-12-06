/** Value object for a contract version string such as "1.4.0", "v2" or "orders.v3". */
export class ContractVersion {
  private constructor(readonly raw: string, readonly major: number | undefined) {}

  static parse(raw: string | undefined): ContractVersion {
    const text = raw ?? '';
    const match = /(\d+)/.exec(text);
    return new ContractVersion(text, match ? Number.parseInt(match[1], 10) : undefined);
  }

  /** True when this version has a strictly greater major number than the other one. */
  isMajorBumpFrom(other: ContractVersion): boolean {
    return this.major !== undefined && other.major !== undefined && this.major > other.major;
  }
}
