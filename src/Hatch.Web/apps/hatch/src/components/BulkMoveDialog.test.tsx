import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { BulkMoveDialog } from './BulkMoveDialog';
import type { IssueCard, Status } from '../types';

const noop = () => undefined;
const DONE = { id: 3, name: 'Done' } as Status;
const card = (key: string): IssueCard => ({ key, title: `${key} title` }) as IssueCard;
const [a, b, c] = [card('AER-2'), card('AER-3'), card('AER-4')];

const draw = (over: Partial<Parameters<typeof BulkMoveDialog>[0]> = {}) =>
  renderToStaticMarkup(
    <BulkMoveDialog
      cards={[a, b, c]}
      column={DONE}
      notes={{ already: [], withWork: [] }}
      busy={false}
      error={null}
      onConfirm={noop}
      onClose={noop}
      {...over}
    />,
  );

describe('BulkMoveDialog', () => {
  it('renders nothing when nothing is being asked', () => {
    expect(draw({ cards: null, column: null })).toBe('');
  });

  it('titles itself with the count and the column, and names every child', () => {
    const html = draw();
    expect(html).toContain('Move 3 to Done?');
    for (const child of [a, b, c]) {
      expect(html).toContain(child.key);
      expect(html).toContain(child.title);
    }
  });

  it('says which child is already there and stays', () => {
    const html = draw({ notes: { already: [b], withWork: [] } });
    expect(html).toContain('already in Done, stays');
  });

  it('says which child has open work beneath that does not move', () => {
    const html = draw({ notes: { already: [], withWork: [c] } });
    expect(html).toContain('has open work beneath, which does not move');
  });

  it('offers Leave them and Move them, and shows a refusal as a sentence', () => {
    const html = draw({ error: 'Too many.' });
    expect(html).toContain('Leave them');
    expect(html).toContain('Move them');
    expect(html).toContain('Too many.');
  });

  it('says it is busy while the request is out', () => {
    expect(draw({ busy: true })).toMatch(/aria-busy="true"|disabled/);
  });
});
