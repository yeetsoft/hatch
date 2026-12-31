/* What each colour token is, to the palette engine.
   ---------------------------------------------------------------------------
   Every colour-valued token in tokens.css has exactly one role, and
   paletteRoles.test.ts fails - naming the token - when the file and this table
   disagree in either direction.

   neutral  the paper and its ink: lightness stays where it was authored, the
            paper tint sets chroma and hue.
   accent   hue rotated and spread, chroma scaled, lightness lifted, then
            gamut-clipped by reducing chroma.
   derived  regenerated from an accent (or an ink) so the relationship the
            designer authored survives.
   fixed    exactly as authored: the console, the letterbox, the series ramp
            (CVD-validated, "not a value to improvise on"), the usage ramp and
            its inks, the type colours (a ramp authored once for both themes;
            --type-story and --type-bug are var() aliases of --primary and
            --danger and take their roles), the readiness stages, shadow and
            overlay. */

export type Role = 'neutral' | 'accent' | 'derived' | 'fixed';

export const NEUTRALS = ['--bg', '--card', '--ink', '--muted', '--line', '--line-strong'] as const;

/** The three accents that must stay mutually distinct in hue, in the order the guard relaxes them. */
export const SEMANTIC = ['--danger', '--success', '--warn'] as const;

/** The accents with a wash and a text form: `--<name>`, `--<name>-bg`, `--<name>-ink`. */
export const FAMILIES = ['primary', 'danger', 'success', 'warn'] as const;

const FLOW_KINDS = ['turn', 'family', 'person', 'other'] as const;

/** `--success-fill` takes `--success`'s final hue plus its authored hue offset; it is no family of its own. */
export const SUCCESS_FILL = '--success-fill';

/** The scope control's expedite arrow: authored from `--success-fill`, the same way and for the same reason - no family of its own. */
export const LEVEL_UP = '--level-up';

export const CHROME = '--chrome';
export const CHROME_END = '--chrome-end';
export const CHROME_GLOW = '--chrome-glow';

/** The page's fills painted as the bar is: authored as --chrome and --chrome-end and guarded alike, so they derive equal. */
export const FILL_FROM = '--fill-from';
export const FILL_TO = '--fill-to';

/** Accent fills that take the hue transform directly, `--success-fill` excepted. */
export const ACCENTS = [
  '--primary',
  ...SEMANTIC,
  CHROME,
  CHROME_END,
  CHROME_GLOW,
  FILL_FROM,
  FILL_TO,
  ...FLOW_KINDS.map((kind) => `--flow-${kind}`),
] as const;

/** Every fill an ink is laid on, with the ink: the pairs the fill guard serves. */
export const INK_ON: readonly (readonly [fill: string, ink: string])[] = [
  ['--primary', '--on-accent'],
  ['--danger', '--on-accent'],
  ['--success', '--on-accent'],
  [SUCCESS_FILL, '--on-accent'],
  ['--warn', '--on-accent'],
  [CHROME, '--on-chrome'],
  [CHROME_END, '--on-chrome'],
  [FILL_FROM, '--on-chrome'],
  [FILL_TO, '--on-chrome'],
  ...FLOW_KINDS.map((kind) => [`--flow-${kind}`, `--on-flow-${kind}`] as const),
];

/** Translucent tokens, each the final colour of its base at the authored alpha. */
export const WASH_OF: Readonly<Record<string, string>> = {
  ...Object.fromEntries(FAMILIES.map((name) => [`--${name}-bg`, `--${name}`])),
  '--on-accent-wash': '--on-accent',
  '--on-chrome-wash': '--on-chrome',
  // The human-work card's wash follows its mark's colour.
  '--person-bg': '--flow-person',
};

/** The text form of each family: authored lightness, chroma offset from its accent. */
export const INK_OF: Readonly<Record<string, string>> = Object.fromEntries(
  FAMILIES.map((name) => [`--${name}-ink`, `--${name}`]),
);

const FIXED = [
  '--console',
  '--console-line',
  '--on-console',
  '--console-dim',
  '--console-glow',
  '--letterbox',
  '--gradient-ink-from',
  '--gradient-ink-to',
  '--shadow',
  '--overlay',
  // The held mark's amber on the bar: the bar is what a palette moves, so this is
  // authored once and kept as written.
  '--on-chrome-warn',
  '--on-chrome-danger',
  // The egg on the bar: two light stops of the house's blue-to-violet run, the
  // same in both themes, authored once and kept as written.
  '--hatch-mark-from',
  '--hatch-mark-to',
  // The Peck egg on the bar: Peck's own accent and ink, per theme, kept as written.
  '--peck-mark',
  '--on-peck-mark',
  // The Assistant's mark on the bar: a yolk and three shell tints, the same in
  // both themes, authored once and kept as written.
  '--assistant-yolk',
  '--assistant-shell-1',
  '--assistant-shell-2',
  '--assistant-shell-3',
  ...Array.from({ length: 8 }, (_, at) => `--series-${at + 1}`),
  '--on-series',
  '--type-epic',
  '--type-task',
  '--type-reflection',
  '--type-brainstorm',
  '--type-screening',
  '--type-shaping',
  '--type-work',
  // The aged chip and tint: authored once, so a re-themed palette cannot pull it
  // toward the selection blue (see tokens.css, where its hue gap is argued).
  '--aged',
  '--aged-bg',
  '--aged-ink',
  '--heat',
  '--heat-core',
  '--ramp-low',
  '--on-ramp-low',
  '--ramp-mid',
  '--on-ramp-mid',
  '--ramp-high',
  '--on-ramp-high',
  // The readiness chart's stages: one ramp, authored once for both themes.
  ...['concept', 'prototype', 'beta', 'live'].flatMap((stage) => [`--trl-${stage}`, `--trl-${stage}-ink`]),
];

const DERIVED = [
  ...Object.keys(WASH_OF),
  ...Object.keys(INK_OF),
  ...new Set(INK_ON.map(([, ink]) => ink)),
];

const table: [string, Role][] = [
  ...NEUTRALS.map((token): [string, Role] => [token, 'neutral']),
  ...[...ACCENTS, SUCCESS_FILL, LEVEL_UP].map((token): [string, Role] => [token, 'accent']),
  ...DERIVED.map((token): [string, Role] => [token, 'derived']),
  ...FIXED.map((token): [string, Role] => [token, 'fixed']),
];

export const ROLES: Readonly<Record<string, Role>> = Object.fromEntries(table);
