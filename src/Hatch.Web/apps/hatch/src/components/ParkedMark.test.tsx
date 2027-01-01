import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import type { Parked } from '../types';
import { ParkedLine, ParkedMark } from './ParkedMark';

const Q = 'Has the payments provider approved our account?';
const since = new Date(Date.now() - 12 * 86_400_000).toISOString();
const card = (waitsFor?: Parked['waitsFor']) => ({
  projectKey: 'AER',
  parked: { pause: 'own', from: null, since, by: 'Cass Nebula', waitsFor } as Parked,
});
const line = (props: Parameters<typeof ParkedLine>[0]) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <ParkedLine {...props} />
    </MemoryRouter>,
  );

describe('ParkedMark', () => {
  it('puts the whole sentence, with the wait, in the title and keeps the visible words short', () => {
    const html = renderToStaticMarkup(<ParkedMark card={card({ issueKey: 'AER-40', body: Q })} />);

    expect(html).toContain(`title="Parked 12 days ago by Cass Nebula. Waiting for: ${Q}"`);
    expect(html).toContain('tabindex="0"');
    expect(html).toMatch(/⏸<\/span> 12d<\/span>$/);
    expect(html).not.toContain('Waiting for:</');
  });

  it('is nothing for a ticket that is not parked', () => {
    expect(renderToStaticMarkup(<ParkedMark card={{ projectKey: 'AER', parked: null }} />)).toBe('');
  });

  it('once answered, becomes "answered <span>" and adds the answer to the title', () => {
    const answeredAt = new Date(Date.now() - 3 * 86_400_000).toISOString();
    const html = renderToStaticMarkup(
      <ParkedMark card={card({ issueKey: 'AER-40', body: Q, answered: { at: answeredAt, by: 'Dev Orrery', body: 'Signed off' } })} />,
    );

    expect(html).toMatch(/⏸<\/span> answered 3d<\/span>$/);
    expect(html).toContain('Answered 3 days ago by Dev Orrery: Signed off');
  });
});

describe('ParkedLine, waiting', () => {
  it('links the question to the ticket it is asked on', () => {
    const html = line({ card: card({ issueKey: 'AER-40', body: Q }) });

    expect(html).toContain('Waiting for:');
    expect(html).toContain(`<a href="/issues/AER-40" data-discover="true">${Q}</a>`);
  });

  it('holds the question to one line on the peek and not on the issue page', () => {
    const waits = card({ issueKey: 'AER-40', body: Q });

    expect(line({ card: waits, clamp: true })).toContain('hatch-parked-waits hatch-parked-waits-clamped');
    expect(line({ card: waits })).not.toContain('hatch-parked-waits-clamped');
    expect(line({ card: waits })).toContain('class="hatch-parked-waits"');
  });

  it('says a wait the reader may not see into without a key, a link or words', () => {
    const html = line({ card: card({ issueKey: null, body: null }) });

    expect(html).toContain('Waiting for a decision on a ticket you cannot see.');
    expect(html).not.toContain('<a ');
    expect(html).not.toMatch(/AER-\d+/);
  });

  it('reads as it did where the ticket waits for nothing', () => {
    const html = line({ card: card(null) });

    expect(html).toContain('Set its priority to bring it back.');
    expect(html).not.toContain('Waiting');
  });

  it('once answered, adds the whole answer and what brings it back, never clamped', () => {
    const answeredAt = new Date(Date.now() - 3 * 86_400_000).toISOString();
    const waits = card({ issueKey: 'AER-40', body: Q, answered: { at: answeredAt, by: 'Dev Orrery', body: 'Signed off' } });

    const clamped = line({ card: waits, clamp: true });
    const unclamped = line({ card: waits });

    expect(clamped).toContain('Answered 3 days ago by Dev Orrery: Signed off. It comes back when its pause is lifted.');
    expect(unclamped).toContain('Answered 3 days ago by Dev Orrery: Signed off. It comes back when its pause is lifted.');
  });
});
