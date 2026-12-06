import 'reflect-metadata';
import { Body, Controller, Delete, Get, Module, Param, Post } from '@nestjs/common';
import { NestFactory } from '@nestjs/core';
import { ApiBody, ApiOkResponse, ApiProperty } from '@nestjs/swagger';
import { describe, expect, it } from 'vitest';
import { CheckApiCompatibility, InMemoryContractSource } from '@contract-gate/core';
import { NestJsContractSource } from '../src';

class OrderDto {
  @ApiProperty({ type: String }) id!: string;
  @ApiProperty({ type: Number }) total!: number;
}
class CreateOrderDto {
  @ApiProperty({ type: String, maxLength: 64 }) customerId!: string;
}

@Controller('orders')
class OrdersV1 {
  @Get(':id') @ApiOkResponse({ type: OrderDto }) get(@Param('id') id: string) { return { id }; }
  @Post() @ApiBody({ type: CreateOrderDto }) @ApiOkResponse({ type: OrderDto }) create(@Body() b: unknown) { return b; }
  @Delete(':id') remove(@Param('id') id: string) { return id; }
}

@Controller('orders')
class OrdersV2 {
  @Get(':id') @ApiOkResponse({ type: OrderDto }) get(@Param('id') id: string) { return { id }; }
  @Post() @ApiBody({ type: CreateOrderDto }) @ApiOkResponse({ type: OrderDto }) create(@Body() b: unknown) { return b; }
}

const appWith = (controller: Function) => async () => {
  @Module({ controllers: [controller as any] })
  class AppModule {}
  return NestFactory.create(AppModule, { logger: false });
};

describe('NestJsContractSource', () => {
  it('normalizes a NestJS app into a contract', async () => {
    const contract = await new NestJsContractSource(appWith(OrdersV1), { configure: (b) => b.setVersion('1.0.0') }).load();
    expect(Object.keys(contract.operations).sort()).toEqual(['DELETE /orders/{id}', 'GET /orders/{id}', 'POST /orders']);
    expect(contract.version).toBe('1.0.0');
    expect(contract.operations['POST /orders'].requestBody?.content['application/json']?.properties?.customerId.constraints).toEqual({ maxLength: 64 });
  });

  it('gates a removed endpoint between two app versions', async () => {
    const base = await new NestJsContractSource(appWith(OrdersV1)).load();
    const report = await new CheckApiCompatibility().execute({
      base: new InMemoryContractSource(base, 'main'),
      head: new NestJsContractSource(appWith(OrdersV2)),
    });
    expect(report.changes.map((c) => c.ruleId)).toEqual(['API001']);
    expect(report.decision.outcome).toBe('fail');
  });
});
