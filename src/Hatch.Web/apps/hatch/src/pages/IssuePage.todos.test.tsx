import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { TodosSection } from './IssuePage';
import type { LinkedTodo } from '../types';

/* No DOM runner, the same reason IssuePage.capabilities.test.tsx gives. */
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const todos: LinkedTodo[] = [
  { key: 'LLL-3', title: 'Order the chairs', state: 'open', listKey: 'LLL', listName: 'Hall', links: ['pulled-in'] },
  { key: 'LLL-4', title: 'Book the van', state: 'done', listKey: 'LLL', listName: 'Hall', links: ['filed', 'waits'] },
  { key: 'MMM-1', title: 'Paint the door', state: 'dropped', listKey: 'MMM', listName: 'Yard', links: ['waits'] },
];

describe('TodosSection', () => {
  it('draws nothing when the read has no todos', () => {
    expect(renderToStaticMarkup(<TodosSection todos={[]} />)).toBe('');
  });

  it('draws a counted section with a row for each todo', () => {
    const html = renderToStaticMarkup(<TodosSection todos={todos} />);

    expect(html).toContain('id="todos"');
    expect(html).toContain('Todos (3)');
    expect(html.match(/<li /g)).toHaveLength(3);
    expect(html).toContain('Order the chairs');
    expect(html).toContain('Hall');
    expect(html).toContain('Yard');
  });

  it('says each todo\'s state and how it is linked, in words', () => {
    const html = renderToStaticMarkup(<TodosSection todos={todos} />);

    expect(html).toContain('>open<');
    expect(html).toContain('>done<');
    expect(html).toContain('>dropped<');
    expect(html).toContain('Pulled in from this ticket');
    expect(html).toContain('This ticket was filed from it; Waits on this ticket');
  });

  it('opens each todo in Peck with a plain link', () => {
    const html = renderToStaticMarkup(<TodosSection todos={todos} />);

    expect(html).toContain('href="/peck/lists/LLL/todos/LLL-3"');
    expect(html).toContain('href="/peck/lists/LLL/todos/LLL-4"');
    expect(html).toContain('href="/peck/lists/MMM/todos/MMM-1"');
  });

  it('changes nothing: no input, button or form in it', () => {
    const html = renderToStaticMarkup(<TodosSection todos={todos} />);

    expect(html).not.toMatch(/<(input|button|select|textarea|form)\b/);
  });
});
