import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { CaptureView } from './CaptureBar';

type Match = { title: string; askedBy: string | null; times: number };

const drawCard = (repeat?: Match, extra: { suggestions?: string[]; focused?: boolean; status?: string | null } = {}) =>
  renderToStaticMarkup(
    <CaptureView text="Price the Android work" error={null} onType={() => {}} onSubmit={() => {}} repeat={repeat} onCount={() => {}} onAddNew={() => {}} onPick={() => {}} {...extra} />,
  );

describe('the card for a repeat ask', () => {
  it('draws nothing without a match', () => {
    expect(drawCard()).not.toContain('Already on your list');
  });

  it('is a labelled section above the names, the legend and the field, quoting the todo and asking the question', () => {
    const markup = drawCard({ title: 'Price Android work', askedBy: 'Dana', times: 2 }, { suggestions: ['Dana'], focused: true });

    expect(markup).toContain('<section class="peck-repeat" aria-label="Already on your list"');
    expect(markup).toContain('>Already on your list</p>');
    expect(markup).toContain('“Price Android work”');
    expect(markup).toContain('Asked by Dana · asked 2 times before');
    expect(markup).toContain('Is this the same ask?');
    expect(markup.indexOf('peck-repeat')).toBeLessThan(markup.indexOf('peck-capture-names'));
    expect(markup.indexOf('peck-repeat')).toBeLessThan(markup.indexOf('peck-capture-legend'));
    expect(markup.indexOf('peck-repeat')).toBeLessThan(markup.indexOf('peck-capture-row'));
  });

  it('has Count it as the primary button and Add as new as the quiet one', () => {
    const markup = drawCard({ title: 'Price Android work', askedBy: 'Dana', times: 2 });

    expect(markup).toMatch(/<button type="button" class="peck-button peck-repeat-button">Count it<\/button>/);
    expect(markup).toMatch(/<button type="button" class="peck-button peck-button--quiet peck-repeat-button">Add as new<\/button>/);
  });

  it('says once for one ask, and has no asker clause where nobody asked', () => {
    expect(drawCard({ title: 'Price Android work', askedBy: 'Dana', times: 1 })).toContain('Asked by Dana · asked once before');
    const nobody = drawCard({ title: 'Price Android work', askedBy: null, times: 3 });
    expect(nobody).toContain('Asked 3 times before');
    expect(nobody).not.toContain('Asked by');
  });

  it('says what was counted in a status line under the bar, and nothing without it', () => {
    const markup = drawCard(undefined, { status: 'Counted on “Price Android work” · asked 2 times' });

    expect(markup).toContain('role="status"');
    expect(markup).toContain('Counted on “Price Android work” · asked 2 times');
    expect(markup.indexOf('peck-capture-row')).toBeLessThan(markup.indexOf('role="status"'));
    expect(drawCard()).not.toContain('role="status"');
  });
});
