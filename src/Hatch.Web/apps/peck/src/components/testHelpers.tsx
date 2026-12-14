import { isValidElement, type ComponentType, type ReactElement, type ReactNode } from 'react';

/** What the components' tests share: reading a tree of elements for the one a handler is on, with no DOM to render into. Never bundled. */
export type Found = ReactElement<Record<string, any>>; // eslint-disable-line @typescript-eslint/no-explicit-any

/** Every element in `node` of this type, in order, so a handler can be reached without a DOM. A tag's own name
    (`'textarea'`) or a component's reference both work; a component is matched as it stands in the tree, not
    rendered, so its own props - not what it would draw - are what a test reads off it. */
export function findAll(node: ReactNode, type: string | ComponentType<any>): Found[] { // eslint-disable-line @typescript-eslint/no-explicit-any
  if (Array.isArray(node)) return node.flatMap((child) => findAll(child, type));
  if (!isValidElement(node)) return [];
  const element = node as Found;
  const own = element.type === type ? [element] : [];
  return [...own, ...findAll(element.props.children as ReactNode, type)];
}

/** The button whose text is `label`. */
export function buttonLabelled(node: ReactNode, label: string): Found | undefined {
  return findAll(node, 'button').find((button) => textOf(button.props.children as ReactNode) === label);
}

export function textOf(node: ReactNode): string {
  if (Array.isArray(node)) return node.map(textOf).join('');
  if (typeof node === 'string' || typeof node === 'number') return String(node);
  if (!isValidElement(node)) return '';
  return textOf((node as Found).props.children as ReactNode);
}

/** A flush of the microtasks a handler's awaits leave behind. */
export const flush = async () => {
  for (let i = 0; i < 5; i++) await Promise.resolve();
};
