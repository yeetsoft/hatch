import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { DesignBand, DesignControl } from './DesignControl';
import type { AssigneeDirectory } from '../types';

/* The interactive half - a press folding the band and calling onChange once,
   Escape folding it, focus returning to the pill - needs a DOM this suite does
   not have, so it is seen in the driver. What is drawn is checked here: the
   closed pill, and the band the pill opens onto, rendered directly. */

const directory = (kind: 'person' | 'key' = 'person'): AssigneeDirectory => ({
  me: { kind, id: 'ada', name: 'Ada' },
  assignees: [],
});

const pill = (over: { design?: boolean; busy?: boolean; kind?: 'person' | 'key'; size?: 'md' | 'lg' } = {}) =>
  renderToStaticMarkup(
    <DesignControl
      issueKey="HA-14"
      design={over.design ?? false}
      directory={directory(over.kind)}
      busy={over.busy}
      size={over.size}
      onChange={() => {}}
    />,
  );

const band = (design: boolean) =>
  renderToStaticMarkup(<DesignBand design={design} landing={false} onPick={() => {}} />);

describe('DesignControl', () => {
  it('draws the closed pill reading Design when on', () => {
    const html = pill({ design: true });

    expect(html).toContain('>Design<');
    expect(html).toContain('aria-label="Design: on. Set HA-14&#x27;s design mark"');
    expect(html).toContain('aria-expanded="false"');
    expect(html).toContain('hatch-design-pill-press on');
    expect(html).not.toContain('hatch-design-band');
  });

  it('draws the closed pill reading No design when off', () => {
    const html = pill({ design: false });

    expect(html).toContain('>No design<');
    expect(html).toContain('aria-label="Design: off. Set HA-14&#x27;s design mark"');
    expect(html).not.toContain('hatch-design-pill-press on');
  });

  it('is busy and disabled while a press is out', () => {
    const html = pill({ busy: true });

    expect(html).toContain('aria-busy="true"');
    expect(html).toContain('disabled=""');
  });

  it('draws the word and no button for a key', () => {
    const on = pill({ design: true, kind: 'key' });
    expect(on).toContain('hatch-design-said on');
    expect(on).toContain('Design');
    expect(on).not.toContain('<button');

    const off = pill({ design: false, kind: 'key' });
    expect(off).toContain('No design');
    expect(off).not.toContain('<button');
  });

  it("draws the status bar's size only when asked for it", () => {
    expect(pill({ size: 'lg' })).toContain('hatch-design-pill-lg');
    expect(pill({ size: 'md' })).not.toContain('hatch-design-pill-lg');
    expect(pill()).not.toContain('hatch-design-pill-lg');
  });
});

describe('DesignBand', () => {
  it('draws No and Yes, with the current one marked and disabled', () => {
    const off = band(false);

    expect(off.match(/<button/g)).toHaveLength(2);
    expect(off.match(/disabled=""/g)).toHaveLength(1);
    expect(off).toContain('hatch-design-step here');
    expect(off.indexOf('>No<')).toBeLessThan(off.indexOf('>Yes<'));
    expect(off.match(/aria-pressed="true"/g)).toHaveLength(1);
    expect(off.match(/aria-pressed="false"/g)).toHaveLength(1);
  });

  it('marks Yes when design is on', () => {
    const on = band(true);

    expect(on).toContain('hatch-design-step on here');
    expect(on.match(/disabled=""/g)).toHaveLength(1);
  });
});
