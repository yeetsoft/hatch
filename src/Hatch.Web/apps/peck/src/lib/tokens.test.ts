/* Holds peck.css to the look HA-2993 sets out: every token, once for light and
   once for dark. The stylesheet is read as text, as apps/hatch's tokens test
   reads tokens.css, so a value cannot drift without this saying which. */
import { describe, expect, it } from 'vitest';
import { blockAfter, css, dark, light } from './readTokens';

const LIGHT: Record<string, string> = {
  '--background': '#faf7f2',
  '--card': '#fffdf9',
  '--ink': '#14120f',
  '--muted': '#635d54',
  '--rule': '#e3dcd0',
  '--strong-rule': '#d2c9b9',
  '--accent': '#ff5a1f',
  '--on-accent': '#14120f',
  '--accent-wash': '#ffe4d6',
  '--accent-text': '#b23a0c',
  '--masthead': '#ff5a1f',
  // The chart of in and out, fixed (HA-3092).
  '--came-in': '#e2531a',
  '--went-out': '#2b5fb8',
};

const DARK: Record<string, string> = {
  '--background': '#14120f',
  '--card': '#1e1b17',
  '--ink': '#faf7f2',
  '--muted': '#b3aa9c',
  '--rule': '#2e2a24',
  '--strong-rule': '#433d35',
  '--accent': '#ff6a33',
  '--on-accent': '#14120f',
  '--accent-wash': 'rgba(255, 106, 51, 0.14)',
  '--accent-text': '#ff7a45',
  '--masthead': '#1e1b17',
  '--masthead-rule': '#ff6a33',
  '--came-in': '#f26430',
  '--went-out': '#5b8fe0',
};

describe('peck.css tokens', () => {
  for (const [token, value] of Object.entries(LIGHT)) {
    it(`light ${token} is ${value}`, () => {
      expect(light[token]).toBe(value);
    });
  }

  for (const [token, value] of Object.entries(DARK)) {
    it(`dark ${token} is ${value}`, () => {
      expect(dark[token]).toBe(value);
    });
  }

  it('gives light no masthead rule, since its masthead has none', () => {
    expect(light['--masthead-rule']).toBeUndefined();
  });

  it('names the same colours in both schemes, bar the rule only dark has', () => {
    const colours = (block: Record<string, string>) =>
      Object.keys(block)
        .filter((name) => name in DARK)
        .sort();
    expect(colours(light)).toEqual(Object.keys(LIGHT).sort());
    expect(colours(dark)).toEqual(Object.keys(DARK).sort());
  });

  it('follows the device, with no theme switch', () => {
    expect(css).toContain('@media (prefers-color-scheme: dark)');
    expect(css).not.toContain('data-theme');
  });

  it('is its own sheet: it loads nothing of Hatch', () => {
    expect(css).not.toMatch(/@hatch\/ui/);
    expect(css).not.toMatch(/tokens\.css|base\.css/);
  });

  it('draws the masthead rule 3px, in dark only', () => {
    expect(css).toMatch(
      /@media \(prefers-color-scheme: dark\)\s*\{\s*\.peck-masthead\s*\{[^}]*border-bottom:\s*3px solid var\(--masthead-rule\)/,
    );
    const masthead = /\.peck-masthead\s*\{([^}]*)\}/.exec(css)?.[1] ?? '';
    expect(masthead).not.toContain('border');
  });

  it('puts ink on the accent, never white', () => {
    expect(light['--on-accent']).toBe(light['--ink']);
    expect(dark['--on-accent']).toBe(light['--ink']);
    const button = /\.peck-button\s*\{([^}]*)\}/.exec(css)?.[1] ?? '';
    expect(button).toContain('background: var(--accent)');
    expect(button).toContain('color: var(--on-accent)');
  });
});

describe('the shared editor’s aliases', () => {
  const ALIASES: Record<string, string> = {
    '--line': 'var(--rule)',
    '--line-strong': 'var(--strong-rule)',
    '--primary-bg': 'var(--accent-wash)',
    '--primary-ink': 'var(--accent-text)',
    '--warn': 'var(--accent-text)',
    '--warn-bg': 'var(--accent-wash)',
    '--warn-ink': 'var(--accent-text)',
  };

  it('are named once each, at :root, following dark the same way every other token does', () => {
    const roots = [...css.matchAll(/:root\s*\{([^}]*)\}/g)];
    const combined = Object.fromEntries(roots.flatMap(([, body]) => [...body.matchAll(/(--[\w-]+)\s*:\s*([^;]+);/g)].map((m) => [m[1], m[2].trim()])));
    for (const [token, value] of Object.entries(ALIASES)) expect(combined[token]).toBe(value);
  });

  it('are no part of the first `:root`, which tokens.test.ts above reads alone', () => {
    for (const token of Object.keys(ALIASES)) expect(light[token]).toBeUndefined();
  });

  it('do not move the day or night look’s own tokens', () => {
    const day = blockAfter(css, /\[data-look='day'\]\s*\{/);
    const night = blockAfter(css, /\[data-look='night'\]\s*\{/);
    for (const token of Object.keys(ALIASES)) {
      expect(day[token]).toBeUndefined();
      expect(night[token]).toBeUndefined();
    }
  });
});

describe('the night look', () => {
  const night = blockAfter(css, /\[data-look='night'\]\s*\{/);

  it('names the same tokens as dark does, with the same values, so the two cannot drift', () => {
    const tokens = (block: Record<string, string>) => Object.fromEntries(Object.entries(block).filter(([name]) => name.startsWith('--')));
    expect(tokens(night)).toEqual(tokens(dark));
  });

  it('is dark whatever the device says', () => {
    expect(/\[data-look='night'\]\s*\{[^}]*color-scheme:\s*dark/.test(css)).toBe(true);
  });

  it('paints its own background and ink, since the body reads the root’s tokens', () => {
    const block = /\[data-look='night'\]\s*\{([^}]*)\}/.exec(css)?.[1] ?? '';
    expect(block).toContain('background: var(--background)');
    expect(block).toContain('color: var(--ink)');
  });

  it('comes after the root and the device’s dark block, so it wins on specificity ties', () => {
    expect(css.indexOf("[data-look='night']")).toBeGreaterThan(css.indexOf('@media (prefers-color-scheme: dark)'));
  });
});

describe('the day look', () => {
  const day = blockAfter(css, /\[data-look='day'\]\s*\{/);

  it('names the same tokens as light does, with the same values, so the two cannot drift', () => {
    const { '--heading': _heading, '--mono-label': _mono, ...colours } = light;
    expect(day).toEqual(colours);
  });

  it('is light whatever the device says, and paints its own background and ink', () => {
    const block = /\[data-look='day'\]\s*\{([^}]*)\}/.exec(css)?.[1] ?? '';
    expect(block).toMatch(/color-scheme:\s*light/);
    expect(block).toContain('background: var(--background)');
    expect(block).toContain('color: var(--ink)');
  });
});

const ORANGE: Record<string, string> = {
  '--background': '#ff5a1f',
  '--card': '#e8531c',
  '--ink': '#14120f',
  '--muted': '#14120f',
  '--rule': '#14120f',
  '--strong-rule': '#14120f',
  '--accent': '#ff5a1f',
  '--on-accent': '#14120f',
  '--accent-wash': '#e8531c',
  '--accent-text': '#14120f',
  '--masthead': '#ff5a1f',
  '--primary': '#14120f',
  '--on-primary': '#faf7f2',
};

describe('the orange look', () => {
  const orange = blockAfter(css, /\[data-look='orange'\]\s*\{/);

  for (const [token, value] of Object.entries(ORANGE)) {
    it(`orange ${token} is ${value}`, () => {
      expect(orange[token]).toBe(value);
    });
  }

  it('names exactly those tokens', () => {
    expect(Object.keys(orange).sort()).toEqual(Object.keys(ORANGE).sort());
  });

  it('is light whatever the device says, and paints its own background and ink', () => {
    const block = /\[data-look='orange'\]\s*\{([^}]*)\}/.exec(css)?.[1] ?? '';
    expect(block).toMatch(/color-scheme:\s*light/);
    expect(block).toContain('background: var(--background)');
    expect(block).toContain('color: var(--ink)');
  });

  it('uses no colour outside the table of HA-2993 but the darker orange of the card', () => {
    const table = new Set([...Object.values(LIGHT), ...Object.values(DARK)].filter((value) => value.startsWith('#')).map((value) => value.toLowerCase()));
    table.add('#e8531c');
    for (const [token, value] of Object.entries(orange)) {
      if (token === '--on-primary') continue;
      expect(table.has(value.toLowerCase()), token).toBe(true);
    }
    // The light on the primary is the table's own background.
    expect(orange['--on-primary']).toBe(LIGHT['--background']);
  });

  it('comes after the dark block of the device, as every look does, so it wins on specificity ties', () => {
    const lastDark = css.lastIndexOf('@media (prefers-color-scheme: dark)', css.indexOf("[data-look='night']"));
    for (const look of ['night', 'day', 'orange']) {
      expect(css.indexOf(`[data-look='${look}']`)).toBeGreaterThan(lastDark);
    }
  });
});

describe('the chart of in and out', () => {
  const rule = (selector: string) => new RegExp(`${selector.replace(/\./g, '\\.')}\\s*\\{([^}]*)\\}`).exec(css)?.[1] ?? '';

  it('paints the bars and the legend keys from its two tokens, and the numbers in ink, never a bar colour', () => {
    expect(rule('.peck-chart-bar--came-in')).toContain('fill: var(--came-in)');
    expect(rule('.peck-chart-bar--went-out')).toContain('fill: var(--went-out)');
    expect(rule('.peck-chart-key--came-in')).toContain('background: var(--came-in)');
    expect(rule('.peck-chart-key--went-out')).toContain('background: var(--went-out)');
    expect(rule('.peck-chart-number')).toContain('fill: var(--ink)');
  });

  it('draws its labels in the muted token and its baseline in the strong rule', () => {
    expect(rule('.peck-chart-label')).toContain('fill: var(--muted)');
    expect(rule('.peck-chart-baseline')).toContain('stroke: var(--strong-rule)');
  });

  it('scrolls inside its own card, and lets the grid shrink it', () => {
    const scroll = rule('.peck-chart-scroll');
    expect(scroll).toContain('overflow-x: auto');
    expect(scroll).toContain('max-width: 100%');
    expect(scroll).toContain('min-width: 0');
    expect(rule('.peck-chart')).toContain('min-width: 0');
  });

  it('changes nothing of the chart between light and dark but the two tokens', () => {
    const darkBlocks = css.split('@media (prefers-color-scheme: dark)').slice(1);
    for (const block of darkBlocks) expect(block.slice(0, block.indexOf('\n}'))).not.toContain('peck-chart');
  });

  it('names both colours in every look but orange, whose card is not the one they are measured on', () => {
    for (const look of ['night', 'day']) {
      const block = blockAfter(css, new RegExp(`\\[data-look='${look}'\\]\\s*\\{`));
      expect(block['--came-in']).toBe(look === 'night' ? DARK['--came-in'] : LIGHT['--came-in']);
      expect(block['--went-out']).toBe(look === 'night' ? DARK['--went-out'] : LIGHT['--went-out']);
    }
  });
});

describe('the primary pair', () => {
  it('is the accent and its ink in light, dark, night and day, and ink with light text in orange', () => {
    const blocks = [light, dark, blockAfter(css, /\[data-look='night'\]\s*\{/), blockAfter(css, /\[data-look='day'\]\s*\{/)];
    for (const block of blocks) {
      expect(block['--primary']).toBe('var(--accent)');
      expect(block['--on-primary']).toBe('var(--on-accent)');
    }
    const orange = blockAfter(css, /\[data-look='orange'\]\s*\{/);
    expect(orange['--primary']).toBe(orange['--ink']);
  });
});

describe('Focus’s note box', () => {
  it('draws its placeholder in the muted token, whole, so it passes in every look', () => {
    const placeholder = /\.peck-focus-log-input::placeholder\s*\{([^}]*)\}/.exec(css)?.[1] ?? '';
    expect(placeholder).toContain('color: var(--muted)');
    expect(placeholder).toContain('opacity: 1');
  });
});

describe('Focus’s controls when off', () => {
  it('draw a dashed border, not a fade, so their text keeps its contrast in every look', () => {
    const off = /\.peck-focus-log-button:disabled,\s*\.peck-focus-way:disabled\s*\{([^}]*)\}/.exec(css)?.[1] ?? '';
    expect(off).toContain('border-style: dashed');
    expect(off).not.toContain('opacity');
  });
});
