import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { PriorityBand, PriorityControl } from './PriorityControl';
import { PRIORITY_LEVELS, PRIORITY_OWN_LEVELS } from '../lib/priority';
import type { PriorityOwn } from '../lib/priority';
import type { AssigneeDirectory } from '../types';

/* A press folding the band and calling onChange needs a DOM this suite does
   not have, so it is seen in the driver. What the band draws is checked here,
   rendered directly: which steps, in which order, which one is marked. */
const band = (current: PriorityOwn, levels = PRIORITY_OWN_LEVELS) =>
  renderToStaticMarkup(<PriorityBand levels={levels} current={current} landing={undefined} onPick={() => {}} />);

/** Each step's word and whether it is the marked one, in the order drawn. */
const steps = (html: string) =>
  [...html.matchAll(/<button[^>]*?(aria-pressed="(true|false)")[^>]*>(.*?)<\/button>/g)].map((m) => ({
    word: m[3].replace(/<span[^>]*>.*?<\/span>/g, '').trim(),
    here: m[2] === 'true',
  }));

const directory = (kind: 'person' | 'key' = 'person'): AssigneeDirectory => ({
  me: { kind, id: 'ada', name: 'Ada' },
  assignees: [],
});

describe('PriorityControl', () => {
  it('draws the pill for an issue holding its own level, closed', () => {
    const html = renderToStaticMarkup(
      <PriorityControl
        issueKey="HA-14"
        priority="expedited"
        priorityOwn="expedited"
        priorityFrom={null}
        directory={directory()}
        onChange={() => {}}
      />,
    );

    expect(html).toContain('Expedited');
    expect(html).toContain('aria-label="Priority: Expedited. Set HA-14&#x27;s priority"');
    expect(html).toContain('title="Priority: Expedited. Set HA-14&#x27;s priority"');
    expect(html).toContain('aria-expanded="false"');
    expect(html).not.toContain('inherited from');
  });

  it('draws the pill for an issue holding its own paused level, closed', () => {
    const html = renderToStaticMarkup(
      <PriorityControl
        issueKey="HA-14"
        priority="paused"
        priorityOwn="paused"
        priorityFrom={null}
        directory={directory()}
        onChange={() => {}}
      />,
    );

    expect(html).toContain('Paused');
    expect(html).toContain('⏸');
    expect(html).toContain('aria-label="Priority: Paused. Set HA-14&#x27;s priority"');
  });

  it('draws the pill for an issue holding its own low level, closed', () => {
    const html = renderToStaticMarkup(
      <PriorityControl
        issueKey="HA-14"
        priority="low"
        priorityOwn="low"
        priorityFrom={null}
        directory={directory()}
        onChange={() => {}}
      />,
    );

    expect(html).toContain('Low');
    expect(html).toContain('↓');
    expect(html).toContain('aria-label="Priority: Low. Set HA-14&#x27;s priority"');
  });

  it('names the ancestor on a level this issue inherits', () => {
    const html = renderToStaticMarkup(
      <PriorityControl
        issueKey="HA-14"
        priority="expedited"
        priorityOwn="normal"
        priorityFrom="HA-12"
        directory={directory()}
        onChange={() => {}}
      />,
    );

    expect(html).toContain(
      'aria-label="Priority: Expedited, inherited from HA-12. Set HA-14&#x27;s priority"',
    );
  });

  it('draws seven steps, Inherit first then the six levels', () => {
    expect(steps(band('expedited')).map((s) => s.word)).toEqual([
      'Inherit',
      'Emergency',
      'Expedited',
      'Normal',
      'Low',
      'Economy',
      'Paused',
    ]);
  });

  it('marks Inherit, and only Inherit, where the own setting is inherit', () => {
    expect(steps(band('inherit')).filter((s) => s.here).map((s) => s.word)).toEqual(['Inherit']);
  });

  it('marks Normal, and not Inherit, where the own setting is normal', () => {
    expect(steps(band('normal')).filter((s) => s.here).map((s) => s.word)).toEqual(['Normal']);
  });

  it('reads Normal as Normal, never as inheriting, under an inherited level', () => {
    const html = renderToStaticMarkup(
      <PriorityControl
        issueKey="HA-14"
        priority="expedited"
        priorityOwn="normal"
        priorityFrom="HA-12"
        directory={directory()}
        onChange={() => {}}
      />,
    );

    expect(html).toContain('inherited from HA-12');
    expect(html).not.toContain('inherits');
    expect(band('normal')).not.toContain('inherits');
    expect(steps(band('normal')).find((s) => s.word.startsWith('Normal'))?.word).toBe('Normal');
  });

  it('draws six steps and no Inherit where nothing is above to inherit from', () => {
    const six = steps(band('normal', PRIORITY_LEVELS)).map((s) => s.word);

    expect(six).toHaveLength(6);
    expect(six).not.toContain('Inherit');
  });

  it('is busy and disabled while a press is out', () => {
    const html = renderToStaticMarkup(
      <PriorityControl
        issueKey="HA-14"
        priority="normal"
        priorityOwn="normal"
        priorityFrom={null}
        directory={directory()}
        busy
        onChange={() => {}}
      />,
    );

    expect(html).toContain('aria-busy="true"');
    expect(html).toContain('disabled=""');
  });

  it('draws the word and the ancestor key for a key, with no button', () => {
    const html = renderToStaticMarkup(
      <PriorityControl
        issueKey="HA-14"
        priority="emergency"
        priorityOwn="normal"
        priorityFrom="HA-12"
        directory={directory('key')}
        onChange={() => {}}
      />,
    );

    expect(html).toContain('Emergency');
    expect(html).toContain('inherited from HA-12');
    expect(html).not.toContain('<button');
  });

  it('draws the word alone for a key holding its own level', () => {
    const html = renderToStaticMarkup(
      <PriorityControl
        issueKey="HA-14"
        priority="normal"
        priorityOwn="normal"
        priorityFrom={null}
        directory={directory('key')}
        onChange={() => {}}
      />,
    );

    expect(html).toContain('Normal');
    expect(html).not.toContain('inherited from');
    expect(html).not.toContain('<button');
  });

  it("draws the status bar's size only when asked for it", () => {
    const draw = (size?: 'md' | 'lg') =>
      renderToStaticMarkup(
        <PriorityControl
          issueKey="HA-14"
          priority="expedited"
          priorityOwn="expedited"
          priorityFrom={null}
          directory={directory()}
          size={size}
          onChange={() => {}}
        />,
      );

    expect(draw('lg')).toContain('hatch-priority-pill-lg');
    expect(draw('md')).not.toContain('hatch-priority-pill-lg');
    expect(draw()).not.toContain('hatch-priority-pill-lg');
  });
});
