import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { TitleLevelBand, TitleLevelControl } from './TitleLevelControl';
import type { TitleLevel } from './TitleLevelControl';
import type { AssigneeDirectory } from '../types';

/* The interactive half - a press folding the band and calling onChange once,
   Escape folding it, focus returning to the pill - needs a DOM this suite does
   not have, so it is seen in the driver. What is drawn is checked here: the
   closed pill, and the band the pill opens onto, rendered directly. */

const directory = (kind: 'person' | 'key' = 'person'): AssigneeDirectory => ({
  me: { kind, id: 'ada', name: 'Ada' },
  assignees: [],
});

const pill = (
  over: { level?: TitleLevel; kind?: 'person' | 'key'; size?: 'md' | 'lg' | 'sm'; busy?: boolean; label?: string } = {},
) =>
  renderToStaticMarkup(
    <TitleLevelControl
      issueKey="HA-14"
      titleLevel={over.level ?? 'tidy'}
      directory={directory(over.kind)}
      busy={over.busy}
      size={over.size}
      label={over.label}
      onChange={() => {}}
    />,
  );

const band = (current: TitleLevel, standIn = false) =>
  renderToStaticMarkup(<TitleLevelBand current={current} standIn={standIn} landing={undefined} onPick={() => {}} />);

describe('TitleLevelControl', () => {
  it('draws the closed pill wearing the level word', () => {
    const html = pill({ level: 'tidy' });

    expect(html).toContain('Tidy');
    expect(html).toContain('aria-label="Title level: Tidy. Set HA-14&#x27;s title level"');
    expect(html).toContain('aria-expanded="false"');
    expect(html).toContain('hatch-titlelevel-pill-press');
    expect(html).not.toContain('hatch-titlelevel-band');
  });

  it('wears a light of its own for each level', () => {
    expect(pill({ level: 'rewrite' })).toContain('Rewrite');
    expect(pill({ level: 'rewrite' })).toContain(' rewrite"');
    expect(pill({ level: 'locked' })).toContain('Locked');
    expect(pill({ level: 'locked' })).toContain(' locked"');
  });

  it("draws the status bar's size only when asked for it", () => {
    expect(pill({ size: 'lg' })).toContain('hatch-titlelevel-pill-lg');
    expect(pill({ size: 'md' })).not.toContain('hatch-titlelevel-pill-lg');
    expect(pill()).not.toContain('hatch-titlelevel-pill-lg');
  });

  it("draws the New issue dialog's small size only when asked for it", () => {
    expect(pill({ size: 'sm' })).toContain('hatch-titlelevel-pill-sm');
    expect(pill({ size: 'sm' })).not.toContain('hatch-titlelevel-pill-lg');
    expect(pill({ size: 'md' })).not.toContain('hatch-titlelevel-pill-sm');
    expect(pill()).not.toContain('hatch-titlelevel-pill-sm');
  });

  it('takes a label override for a pill that is not setting its own issue', () => {
    const html = pill({ label: "Set the new issue's title level" });

    expect(html).toContain('aria-label="Title level: Tidy. Set the new issue&#x27;s title level"');
  });

  it('draws the word alone for a key holding the page', () => {
    const html = pill({ kind: 'key', level: 'locked' });

    expect(html).toContain('Locked');
    expect(html).toContain('hatch-titlelevel-said');
    expect(html).not.toContain('<button');
  });
});

describe('TitleLevelBand', () => {
  it('draws three steps, with the held level marked and disabled', () => {
    const html = band('tidy');

    expect(html.match(/<button/g)).toHaveLength(3);
    expect(html.match(/disabled=""/g)).toHaveLength(1);
    expect(html).toContain('hatch-titlelevel-step tidy here');
    expect(html).toContain('aria-pressed="true"');
    expect(html.match(/aria-pressed="false"/g)).toHaveLength(2);
    expect(html).toContain('aria-label="Set title level"');
  });

  it('draws each step with its word and the sentence on what it allows', () => {
    const html = band('tidy');

    for (const word of ['Rewrite', 'Tidy', 'Locked']) expect(html).toContain(word);
    expect(html).toContain('A session may give it a new title.');
    expect(html).toContain('A session may fix its spelling, grammar and length, and it stays recognisably as written.');
    expect(html).toContain('A session may not change it.');
  });

  it('marks whichever level the issue holds', () => {
    expect(band('rewrite')).toContain('hatch-titlelevel-step rewrite here');
    expect(band('locked')).toContain('hatch-titlelevel-step locked here');
  });

  it('says the board made the title up at rewrite and tidy, and not at locked', () => {
    const words = 'The board made this title up, so a session may still replace it.';

    expect(band('rewrite', true)).toContain(words);
    expect(band('tidy', true)).toContain(words);
    expect(band('locked', true)).not.toContain(words);
  });

  it('says nothing of a stand-in where the title is a person’s own', () => {
    expect(band('tidy', false)).not.toContain('made this title up');
  });
});
