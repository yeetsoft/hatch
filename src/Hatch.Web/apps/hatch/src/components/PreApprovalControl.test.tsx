import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { PreApprovalBand, PreApprovalControl } from './PreApprovalControl';
import { PRE_APPROVAL_LEVELS, PRE_APPROVAL_OWN_LEVELS } from '../lib/preApproval';
import type { PreApprovalOwn } from '../lib/preApproval';
import type { AssigneeDirectory } from '../types';

/* A press folding the band and calling onChange needs a DOM this suite does
   not have, so it is seen in the driver. What the band draws is checked here,
   rendered directly: which steps, in which order, which one is marked. */
const band = (current: PreApprovalOwn, levels = PRE_APPROVAL_OWN_LEVELS) =>
  renderToStaticMarkup(
    <PreApprovalBand levels={levels} current={current} landing={undefined} canApprove onPick={() => {}} />,
  );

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

describe('PreApprovalControl', () => {
  it('draws the pill for an issue holding its own express level, closed', () => {
    const html = renderToStaticMarkup(
      <PreApprovalControl
        issueKey="HA-14"
        preApproval="express"
        preApprovalOwn="express"
        preApprovalFrom={null}
        directory={directory()}
        canApprove={false}
        onChange={() => {}}
      />,
    );

    expect(html).toContain('Express');
    expect(html).toContain('aria-label="Pre-approval: Express. Set HA-14&#x27;s pre-approval"');
    expect(html).toContain('title="Pre-approval: Express. Set HA-14&#x27;s pre-approval"');
    expect(html).toContain('aria-expanded="false"');
    expect(html).not.toContain('inherited from');
  });

  it('draws the pill for an issue holding its own preapproved level, closed', () => {
    const html = renderToStaticMarkup(
      <PreApprovalControl
        issueKey="HA-14"
        preApproval="preapproved"
        preApprovalOwn="preapproved"
        preApprovalFrom={null}
        directory={directory()}
        canApprove
        onChange={() => {}}
      />,
    );

    expect(html).toContain('Pre-approved');
    expect(html).toContain('✓');
    expect(html).toContain('aria-label="Pre-approval: Pre-approved. Set HA-14&#x27;s pre-approval"');
  });

  it('draws the pill for an issue holding its own none level, closed', () => {
    const html = renderToStaticMarkup(
      <PreApprovalControl
        issueKey="HA-14"
        preApproval="none"
        preApprovalOwn="none"
        preApprovalFrom={null}
        directory={directory()}
        canApprove={false}
        onChange={() => {}}
      />,
    );

    expect(html).toContain('None');
    expect(html).toContain('aria-label="Pre-approval: None. Set HA-14&#x27;s pre-approval"');
  });

  it('draws four steps, Inherit first then the three levels', () => {
    expect(steps(band('express')).map((s) => s.word)).toEqual(['Inherit', 'None', 'Express', 'Pre-approved']);
  });

  it('marks Inherit, and only Inherit, where the own setting is inherit, even under an inherited level', () => {
    expect(steps(band('inherit')).filter((s) => s.here).map((s) => s.word)).toEqual(['Inherit']);
  });

  it('marks None, and not Inherit, where the own setting is none', () => {
    expect(steps(band('none')).filter((s) => s.here).map((s) => s.word)).toEqual(['None']);
  });

  it('reads None as None, never as inheriting', () => {
    const html = renderToStaticMarkup(
      <PreApprovalControl
        issueKey="HA-14"
        preApproval="express"
        preApprovalOwn="none"
        preApprovalFrom="HA-12"
        directory={directory()}
        canApprove={false}
        onChange={() => {}}
      />,
    );

    expect(html).toContain('inherited from HA-12');
    expect(html).not.toContain('(inherits');
    expect(band('none')).not.toContain('(inherits');
    expect(steps(band('none')).find((s) => s.word.startsWith('None'))?.word).toBe('None');
  });

  it('draws three steps and no Inherit where nothing is above to inherit from', () => {
    const three = steps(band('none', PRE_APPROVAL_LEVELS)).map((s) => s.word);

    expect(three).toHaveLength(3);
    expect(three).not.toContain('Inherit');
  });

  it('names the ancestor on a level this issue inherits', () => {
    const html = renderToStaticMarkup(
      <PreApprovalControl
        issueKey="HA-14"
        preApproval="express"
        preApprovalOwn="none"
        preApprovalFrom="HA-12"
        directory={directory()}
        canApprove={false}
        onChange={() => {}}
      />,
    );

    expect(html).toContain(
      'aria-label="Pre-approval: Express, inherited from HA-12. Set HA-14&#x27;s pre-approval"',
    );
  });

  it('says a passed-over level in the label, where nothing is inherited', () => {
    const html = renderToStaticMarkup(
      <PreApprovalControl
        issueKey="HA-14"
        preApproval="none"
        preApprovalOwn="none"
        preApprovalFrom={null}
        passedOver="pre-approved on OPS-1, not honoured in HA"
        directory={directory()}
        canApprove={false}
        onChange={() => {}}
      />,
    );

    expect(html).toContain(
      'aria-label="Pre-approval: None, pre-approved on OPS-1, not honoured in HA. Set HA-14&#x27;s pre-approval"',
    );
  });

  it('says it beside the level for a key, which draws no button', () => {
    const html = renderToStaticMarkup(
      <PreApprovalControl
        issueKey="HA-14"
        preApproval="none"
        preApprovalOwn="none"
        preApprovalFrom={null}
        passedOver="pre-approved on OPS-1, not honoured in HA"
        directory={directory('key')}
        canApprove={false}
        onChange={() => {}}
      />,
    );

    expect(html).toContain('None · pre-approved on OPS-1, not honoured in HA');
  });

  it('is busy and disabled while a press is out', () => {
    const html = renderToStaticMarkup(
      <PreApprovalControl
        issueKey="HA-14"
        preApproval="none"
        preApprovalOwn="none"
        preApprovalFrom={null}
        directory={directory()}
        canApprove={false}
        busy
        onChange={() => {}}
      />,
    );

    expect(html).toContain('aria-busy="true"');
    expect(html).toContain('disabled=""');
  });

  it('draws the word and the ancestor key for a key, with no button', () => {
    const html = renderToStaticMarkup(
      <PreApprovalControl
        issueKey="HA-14"
        preApproval="preapproved"
        preApprovalOwn="none"
        preApprovalFrom="HA-12"
        directory={directory('key')}
        canApprove={false}
        onChange={() => {}}
      />,
    );

    expect(html).toContain('Pre-approved');
    expect(html).toContain('inherited from HA-12');
    expect(html).not.toContain('<button');
  });

  it('draws the word alone for a key holding its own level', () => {
    const html = renderToStaticMarkup(
      <PreApprovalControl
        issueKey="HA-14"
        preApproval="none"
        preApprovalOwn="none"
        preApprovalFrom={null}
        directory={directory('key')}
        canApprove={false}
        onChange={() => {}}
      />,
    );

    expect(html).toContain('None');
    expect(html).not.toContain('inherited from');
    expect(html).not.toContain('<button');
  });

  it('draws the preapproved glyph and word on the pill', () => {
    const html = renderToStaticMarkup(
      <PreApprovalControl
        issueKey="HA-14"
        preApproval="preapproved"
        preApprovalOwn="preapproved"
        preApprovalFrom={null}
        directory={directory()}
        canApprove
        onChange={() => {}}
      />,
    );

    expect(html).toContain('✓');
    expect(html).toContain('Pre-approved');
  });

  it("draws the status bar's size only when asked for it", () => {
    const draw = (size?: 'md' | 'lg') =>
      renderToStaticMarkup(
        <PreApprovalControl
          issueKey="HA-14"
          preApproval="express"
          preApprovalOwn="express"
          preApprovalFrom={null}
          directory={directory()}
          canApprove={false}
          size={size}
          onChange={() => {}}
        />,
      );

    expect(draw('lg')).toContain('hatch-preapproval-pill-lg');
    expect(draw('md')).not.toContain('hatch-preapproval-pill-lg');
    expect(draw()).not.toContain('hatch-preapproval-pill-lg');
  });
});
