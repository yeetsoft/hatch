import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { CategoryBand, CategoryControl } from './CategoryControl';
import type { Category } from './CategoryControl';

/* The interactive half - a press folding the band and calling onChange once,
   Escape folding it, focus returning to the pill - needs a DOM this suite does
   not have, so it is seen in the driver. What is drawn is checked here: the
   closed pill, and the band the pill opens onto, rendered directly. */

const pill = (over: { category?: Category; size?: 'md' | 'lg'; busy?: boolean; label?: string } = {}) =>
  renderToStaticMarkup(
    <CategoryControl
      issueKey="HA-14"
      category={over.category ?? 'none'}
      busy={over.busy}
      size={over.size}
      label={over.label}
      onChange={() => {}}
    />,
  );

const band = (current: Category) =>
  renderToStaticMarkup(<CategoryBand current={current} landing={undefined} onPick={() => {}} />);

describe('CategoryControl', () => {
  it('draws the closed pill wearing the category word', () => {
    const html = pill({ category: 'none' });

    expect(html).toContain('None');
    expect(html).toContain('aria-label="Category: None. Set HA-14&#x27;s category"');
    expect(html).toContain('aria-expanded="false"');
    expect(html).toContain('hatch-category-pill-press');
    expect(html).not.toContain('hatch-category-band');
  });

  it('wears a word, a glyph and a light of its own for each category', () => {
    expect(pill({ category: 'feature' })).toContain('Feature');
    expect(pill({ category: 'feature' })).toContain('✦');
    expect(pill({ category: 'feature' })).toContain(' feature"');
    expect(pill({ category: 'bug' })).toContain('Bug');
    expect(pill({ category: 'bug' })).toContain('✖');
    expect(pill({ category: 'bug' })).toContain(' bug"');
    expect(pill({ category: 'none' })).toContain('○');
  });

  it("draws the status bar's size only when asked for it", () => {
    expect(pill({ size: 'lg' })).toContain('hatch-category-pill-lg');
    expect(pill({ size: 'md' })).not.toContain('hatch-category-pill-lg');
    expect(pill()).not.toContain('hatch-category-pill-lg');
  });

  it('takes a label override for a pill that is not setting its own issue', () => {
    expect(pill({ label: "Set the new issue's category" })).toContain('aria-label="Category: None. Set the new issue&#x27;s category"');
  });

  it('is a button that stops answering while a press is out', () => {
    const html = pill({ busy: true });

    expect(html).toContain('<button');
    expect(html).toContain('disabled=""');
    expect(html).toContain('aria-busy="true"');
  });
});

describe('CategoryBand', () => {
  it('draws three steps, with the held category marked and disabled', () => {
    const html = band('bug');

    expect(html.match(/<button/g)).toHaveLength(3);
    expect(html.match(/disabled=""/g)).toHaveLength(1);
    expect(html).toContain('hatch-category-step bug here');
    expect(html.match(/aria-pressed="true"/g)).toHaveLength(1);
  });

  it('puts a word and its sentence on every step', () => {
    const html = band('none');

    for (const word of ['Feature', 'Bug', 'None']) expect(html).toContain(word);
    expect(html.match(/hatch-category-step-says/g)).toHaveLength(3);
  });
});
