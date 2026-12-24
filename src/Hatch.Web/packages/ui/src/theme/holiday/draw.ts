/* Draws an SvgNode with React: the egg's costume and a column's flow icon are both data, and both end up here. */
import { createElement, type ReactNode } from 'react';
import type { SvgNode } from './egg';

/* React spells a hyphenated attribute or property in camel case. */
const camelKeys = (record: Record<string, string>) =>
  Object.fromEntries(Object.entries(record).map(([key, value]) => [key.replace(/-([a-z])/g, (_, c: string) => c.toUpperCase()), value]));

export const draw = (node: SvgNode, key: number): ReactNode =>
  createElement(node.tag, { ...camelKeys(node.attrs), key, style: node.style && camelKeys(node.style) }, node.children?.map(draw));
