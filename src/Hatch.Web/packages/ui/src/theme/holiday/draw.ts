/* Draws an SvgNode with React: the egg's costume, a column's flow icon and the bar's ornament are all data, and all
   end up here. standalone/topbar.ts draws the same nodes with DOM calls. */
import { createElement, type ReactNode } from 'react';
import type { SvgNode } from './egg';

/* React spells a hyphenated attribute or property in camel case, and `class` as `className`. */
const camelKeys = (record: Record<string, string>) =>
  Object.fromEntries(
    Object.entries(record).map(([key, value]) => [
      key === 'class' ? 'className' : key.replace(/-([a-z])/g, (_, c: string) => c.toUpperCase()),
      value,
    ]),
  );

export const draw = (node: SvgNode, key?: number): ReactNode =>
  createElement(node.tag, { ...camelKeys(node.attrs), key, style: node.style && camelKeys(node.style) }, node.children?.map(draw));
