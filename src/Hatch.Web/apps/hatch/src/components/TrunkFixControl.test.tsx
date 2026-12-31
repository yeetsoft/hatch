import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { TrunkFixControl } from './TrunkFixControl';
import type { AssigneeDirectory, TrunkFix } from '../types';

/* The press itself - a click calling onChange and the page re-reading - needs
   a DOM this suite does not have, so it is seen in the driver. What is drawn
   is checked here: the box, its state, its reason, and the words a key sees. */

const directory = (kind: 'person' | 'key' = 'person'): AssigneeDirectory => ({
  me: { kind, id: 'ada', name: 'Ada' },
  assignees: [],
});

const fix = (over: Partial<TrunkFix> = {}): TrunkFix => ({
  canonical: 'github.com/o/r',
  trunk: 'main',
  sha: 'abc',
  since: null,
  checks: ['build', 'test'],
  ...over,
});

const open = { isTerminal: false, isDeferred: false };

const draw = (
  over: {
    type?: 'task' | 'epic';
    trunkFix?: TrunkFix[] | null;
    failingTrunks?: TrunkFix[] | null;
    status?: { isTerminal: boolean; isDeferred: boolean };
    busy?: boolean;
    kind?: 'person' | 'key';
  } = {},
) =>
  renderToStaticMarkup(
    <TrunkFixControl
      issue={{
        key: 'HA-14',
        type: over.type ?? 'task',
        projectKey: 'HA',
        trunkFix: over.trunkFix ?? null,
        failingTrunks: 'failingTrunks' in over ? over.failingTrunks : [fix()],
        childKeys: [],
        childBeyondScope: false,
      }}
      status={over.status ?? open}
      directory={directory(over.kind)}
      busy={over.busy}
      onChange={() => {}}
    />,
  );

describe('TrunkFixControl', () => {
  it('draws an unticked, enabled checkbox where a trunk is failing', () => {
    const html = draw();

    expect(html).toContain('type="checkbox"');
    expect(html).not.toContain('checked');
    expect(html).not.toContain('disabled');
    expect(html).not.toContain('hatch-trunkfix-said');
  });

  it('draws a ticked box that says the trunk and the checks', () => {
    const html = draw({ trunkFix: [fix()] });

    expect(html).toContain('checked=""');
    expect(html).toContain('>main: build, test<');
  });

  it('names the repository first where more than one trunk is named', () => {
    const html = draw({ trunkFix: [fix(), fix({ canonical: 'github.com/o/s', trunk: 'trunk', checks: ['web'] })] });

    expect(html).toContain('github.com/o/r main: build, test; github.com/o/s trunk: web');
  });

  it('is disabled while a save is out', () => {
    const html = draw({ busy: true });

    expect(html).toContain('disabled=""');
    expect(html).toContain('aria-busy="true"');
  });

  it('is disabled with the reason as its title, one for each reason', () => {
    const none = draw({ failingTrunks: null });
    expect(none).toContain('disabled=""');
    expect(none).toContain('title="No trunk of HA is failing, so there is nothing for HA-14 to fix"');

    expect(draw({ type: 'epic' })).toContain('HA-14 is an epic');
    expect(draw({ status: { isTerminal: true, isDeferred: false } })).toContain('finished or deferred column');
    expect(draw({ status: { isTerminal: false, isDeferred: true } })).toContain('finished or deferred column');
  });

  it('is never disabled for those reasons once ticked', () => {
    const html = draw({
      type: 'epic',
      trunkFix: [fix()],
      failingTrunks: null,
      status: { isTerminal: true, isDeferred: false },
    });

    expect(html).toContain('checked=""');
    expect(html).not.toContain('disabled');
  });

  it('draws words and no input for a key', () => {
    const off = draw({ kind: 'key' });
    expect(off).not.toContain('<input');
    expect(off).toContain('Not fixing the trunk');

    const on = draw({ kind: 'key', trunkFix: [fix()] });
    expect(on).not.toContain('<input');
    expect(on).toContain('Fixes the trunk - main: build, test');
  });

  it('draws words for a caller not yet known', () => {
    const html = renderToStaticMarkup(
      <TrunkFixControl
        issue={{ key: 'HA-14', type: 'task', projectKey: 'HA', trunkFix: null, failingTrunks: [fix()], childKeys: [], childBeyondScope: false }}
        status={open}
        directory={null}
        onChange={() => {}}
      />,
    );
    expect(html).not.toContain('<input');
  });
});
