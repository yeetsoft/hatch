import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { AwayCard, CredentialCard, HeavyRowCard, HomeScreenCard, PeckCard, TokenBudgetCard } from './SettingsPage';
import { defaultTokensOf, UNREADABLE_WORDS } from '../lib/hatchSettings';
import type { DefaultTokenField } from '../lib/hatchSettings';
import type { Home } from '../lib/homeScreen';
import type { HatchSettings, SecretState } from '../types';

/* No DOM runner, so neither useMe nor useLoaded resolves - the card is
   rendered from props, the way CumulativeFlowPage.test.tsx renders
   CumulativeFlowBody. */

/** The states follow the dots unless a test says otherwise, so a test that sets a credential need not say twice that it is set. */
const settingsOf = (over: Partial<HatchSettings> = {}): HatchSettings => {
  const base = {
    claudeSubscriptionToken: '',
    codexApiKey: '',
    xaiApiKey: '',
    localPersonNameApplies: false,
    localPersonName: '',
    defaultMaxTokens: null,
    defaultMaxTokensPerHour: null,
    canSaveSecrets: true,
    peckEnabled: true,
    heavyRowThreshold: 80,
    ...over,
  };
  const stateOf = (dots: string): SecretState => (dots === '' ? 'unset' : 'set');
  return {
    ...base,
    secretStates: {
      claudeSubscriptionToken: stateOf(base.claudeSubscriptionToken),
      codexApiKey: stateOf(base.codexApiKey),
      xaiApiKey: stateOf(base.xaiApiKey),
      ...over.secretStates,
    },
  };
};

const render = (over: {
  settings?: HatchSettings;
  editable?: boolean;
  draft?: Record<DefaultTokenField, string>;
  busy?: 'defaultTokens' | null;
} = {}): string => {
  const settings = over.settings ?? settingsOf();
  return renderToStaticMarkup(
    <TokenBudgetCard
      settings={settings}
      editable={over.editable ?? true}
      draft={over.draft ?? defaultTokensOf(settings)}
      busy={over.busy ?? null}
      onChange={() => {}}
      onSave={() => {}}
    />,
  );
};

describe('TokenBudgetCard', () => {
  it('shows both inputs empty with Save disabled when nothing has changed', () => {
    const html = render();

    expect(html).toContain('<input');
    expect(html).toContain('value=""');
    expect(html).toContain('disabled=""');
  });

  it('enables Save once a box holds something the settings do not', () => {
    const html = render({ draft: { defaultMaxTokens: '500,000', defaultMaxTokensPerHour: '' } });

    expect(html).toContain('value="500,000"');
    expect(html).not.toContain('disabled=""');
  });

  it('disables Save again once a save reseeds the draft to match the settings', () => {
    const settings = settingsOf({ defaultMaxTokens: 500000 });
    const html = render({ settings, draft: defaultTokensOf(settings) });

    expect(html).toContain('value="500,000"');
    expect(html).toContain('disabled=""');
  });

  it('enables Save when a box is cleared against a saved cap', () => {
    const settings = settingsOf({ defaultMaxTokens: 500000 });
    const html = render({ settings, draft: { defaultMaxTokens: '', defaultMaxTokensPerHour: '' } });

    expect(html).not.toContain('disabled=""');
  });

  it('shows the problem and disables Save when a box is unparseable', () => {
    const html = render({ draft: { defaultMaxTokens: 'abc', defaultMaxTokensPerHour: '' } });

    expect(html).toContain('takes a token count');
    expect(html).toContain('disabled=""');
  });

  it('reads as text with no inputs for a non-admin', () => {
    const settings = settingsOf({ defaultMaxTokens: 500000 });
    const html = render({ settings, editable: false });

    expect(html).toContain('No cap');
    expect(html).toContain('500k tokens');
    expect(html).toContain('Admins only.');
    expect(html).not.toContain('<input');
    expect(html).not.toContain('<button');
  });

  it('keeps Save disabled while a save is in flight even with a changed draft', () => {
    const html = render({
      draft: { defaultMaxTokens: '500,000', defaultMaxTokensPerHour: '' },
      busy: 'defaultTokens',
    });

    expect(html).toContain('disabled=""');
  });
});

describe('PeckCard', () => {
  const renderCard = (over: { on?: boolean; editable?: boolean; busy?: 'peck' | null } = {}): string =>
    renderToStaticMarkup(
      <MemoryRouter>
        <PeckCard
          settings={settingsOf({ peckEnabled: over.on ?? true })}
          editable={over.editable ?? true}
          busy={over.busy ?? null}
          onChange={() => {}}
        />
      </MemoryRouter>,
    );

  it('gives an admin a checked switch while Peck is on', () => {
    const html = renderCard();

    expect(html).toContain('type="checkbox"');
    expect(html).toContain('checked=""');
    expect(html).toContain('Peck is on');
    expect(html).toContain('deletes nothing');
    expect(html).toContain('href="/docs/peck"');
    expect(html).not.toContain('disabled=""');
    expect(html).not.toContain('Only an admin');
  });

  it('leaves the switch unchecked while Peck is off', () => {
    const html = renderCard({ on: false });

    expect(html).toContain('type="checkbox"');
    expect(html).not.toContain('checked=""');
  });

  it('turns the switch off while a save is in flight', () => {
    expect(renderCard({ busy: 'peck' })).toContain('disabled=""');
  });

  it.each([
    [true, 'Peck is on.'],
    [false, 'Peck is off.'],
  ])('tells anyone else which way it is set (%s), with nothing to press', (on, words) => {
    const html = renderCard({ on, editable: false });

    expect(html).toContain(words);
    expect(html).toContain('Only an admin can change this.');
    expect(html).not.toContain('<input');
    expect(html).not.toContain('<button');
    expect(html).not.toContain('Admins only.');
  });
});

describe('HeavyRowCard', () => {
  const renderCard = (over: { draft?: string; editable?: boolean; busy?: 'heavyRow' | null; threshold?: number } = {}): string =>
    renderToStaticMarkup(
      <HeavyRowCard
        settings={settingsOf({ heavyRowThreshold: over.threshold ?? 80 })}
        editable={over.editable ?? true}
        draft={over.draft ?? String(over.threshold ?? 80)}
        busy={over.busy ?? null}
        onChange={() => {}}
        onSave={() => {}}
      />,
    );

  it('gives an admin the box, showing the number in force, with Save threshold off until it changes', () => {
    const html = renderCard({ threshold: 65 });

    expect(html).toContain('Heavy rows');
    expect(html).toContain('Session window threshold (%)');
    expect(html).toContain('80 until changed.');
    expect(html).toContain('value="65"');
    expect(html).toContain('Save threshold');
    expect(html).toContain('disabled=""');
    expect(html).not.toContain('text-danger');
  });

  it('enables Save threshold once the box holds a different good number', () => {
    expect(renderCard({ draft: '50' })).not.toContain('disabled=""');
  });

  it('names the problem and keeps Save threshold off for a bad number', () => {
    const html = renderCard({ draft: '101' });

    expect(html).toContain('The threshold takes a whole number from 1 to 100.');
    expect(html).toContain('disabled=""');
  });

  it('lets an empty box be saved, since that returns it to 80', () => {
    const html = renderCard({ draft: '', threshold: 65 });

    expect(html).not.toContain('text-danger');
    expect(html).not.toContain('disabled=""');
  });

  it('keeps Save threshold off while a save is in flight', () => {
    expect(renderCard({ draft: '50', busy: 'heavyRow' })).toContain('disabled=""');
  });

  it('tells anyone else the number, with nothing to press and none of the token card words', () => {
    const html = renderCard({ editable: false, threshold: 65 });

    expect(html).toContain('Session window threshold: 65%');
    expect(html).toContain('An admin sets this.');
    expect(html).not.toContain('<input');
    expect(html).not.toContain('<button');
    expect(html).not.toContain('Admins only.');
  });
});

describe('CredentialCard', () => {
  const credential = {
    field: 'codexApiKey' as const,
    title: 'Codex API key',
    noun: 'API key',
    label: 'API key',
    hint: 'A hint.',
    steps: <li>A step.</li>,
  };

  const renderCard = (over: { settings?: HatchSettings; draft?: string; busy?: 'codexApiKey' | null } = {}): string =>
    renderToStaticMarkup(
      <MemoryRouter>
        <CredentialCard
          credential={credential}
          settings={over.settings ?? settingsOf()}
          draft={over.draft ?? ''}
          busy={over.busy ?? null}
          onDraft={() => {}}
          onSave={() => {}}
          onClear={() => {}}
        />
      </MemoryRouter>,
    );

  /** The opening tag of the button whose text is `label`. */
  const buttonOf = (html: string, label: string): string => {
    const at = html.indexOf(`${label}</button>`);
    return html.slice(html.lastIndexOf('<button', at), at);
  };

  it('with a key set, says nothing about one and enables Save once something is typed', () => {
    const html = renderCard({ draft: 'sk-new' });

    expect(html).not.toContain('HATCH_SECRET_KEY');
    expect(html).not.toContain('/docs/environment-variables');
    expect(buttonOf(html, 'Save API key')).not.toContain('disabled=""');
  });

  it('with no key, says so beside the field and links the environment variables page', () => {
    const html = renderCard({ settings: settingsOf({ canSaveSecrets: false }) });

    expect(html).toContain('Secrets cannot be saved until HATCH_SECRET_KEY is set.');
    expect(html).toContain('href="/docs/environment-variables"');
  });

  it('with no key, keeps Save off even with something typed', () => {
    const html = renderCard({ settings: settingsOf({ canSaveSecrets: false }), draft: 'sk-new' });

    expect(buttonOf(html, 'Save API key')).toContain('disabled=""');
  });

  it('with no key, leaves Remove on for a credential that is set', () => {
    const html = renderCard({ settings: settingsOf({ canSaveSecrets: false, codexApiKey: '••••••••' }) });

    expect(buttonOf(html, 'Remove API key')).not.toContain('disabled=""');
  });

  const unreadable = settingsOf({
    secretStates: { claudeSubscriptionToken: 'unset', codexApiKey: 'unreadable', xaiApiKey: 'unset' },
  });

  it('with a secret that cannot be opened, says so beside the field and links troubleshooting', () => {
    const html = renderCard({ settings: unreadable });

    expect(html).toContain(UNREADABLE_WORDS);
    expect(html).toContain('href="/docs/troubleshooting"');
    expect(html).toContain('Saved but unreadable');
  });

  it('with a secret that cannot be opened, leaves Remove on and Save for a new value', () => {
    const html = renderCard({ settings: unreadable, draft: 'sk-new' });

    expect(buttonOf(html, 'Remove API key')).not.toContain('disabled=""');
    expect(buttonOf(html, 'Save API key')).not.toContain('disabled=""');
  });

  it('with a secret set and readable, or none, does not say it cannot be opened', () => {
    expect(renderCard({ settings: settingsOf({ codexApiKey: '••••••••' }) })).not.toContain(UNREADABLE_WORDS);
    expect(renderCard()).not.toContain(UNREADABLE_WORDS);
  });

  it('with none set, keeps Remove off', () => {
    expect(buttonOf(renderCard(), 'Remove API key')).toContain('disabled=""');
  });

  it('on a Hatch with no key and a secret that cannot be opened, says both sentences', () => {
    const html = renderCard({ settings: { ...unreadable, canSaveSecrets: false } });

    expect(html).toContain(UNREADABLE_WORDS);
    expect(html).toContain('Secrets cannot be saved until HATCH_SECRET_KEY is set.');
  });
});

describe('HomeScreenCard', () => {
  const renderHome = (over: { checked?: Home; busy?: boolean; error?: string | null } = {}): string =>
    renderToStaticMarkup(
      <HomeScreenCard
        checked={over.checked ?? 'board'}
        busy={over.busy ?? false}
        error={over.error ?? null}
        onChoose={() => {}}
      />,
    );

  /** The label whose radio is checked, by splitting on the <label> wrapper
      each choice renders inside. */
  const checkedLabel = (html: string): string | undefined =>
    html.split('<label>').slice(1).find((l) => l.includes('checked=""'));

  it('checks Ambitions alone when that is saved', () => {
    const html = renderHome({ checked: 'ambitions' });

    expect(html.match(/checked=""/g)).toHaveLength(1);
    expect(checkedLabel(html)).toContain('Ambitions');
  });

  it('checks Board alone when that is saved', () => {
    const html = renderHome({ checked: 'board' });

    expect(html.match(/checked=""/g)).toHaveLength(1);
    expect(checkedLabel(html)).toContain('Board');
  });

  it('checks Readiness alone when that is saved', () => {
    const html = renderHome({ checked: 'readiness' });

    expect(html.match(/checked=""/g)).toHaveLength(1);
    expect(checkedLabel(html)).toContain('Portfolio');
  });

  it('shows the refusal sentence and leaves the saved choice checked', () => {
    const html = renderHome({ checked: 'board', error: 'Nobody has signed in.' });

    expect(html).toContain('Nobody has signed in.');
    expect(checkedLabel(html)).toContain('Board');
  });

  it('disables every radio while a save is in flight', () => {
    const html = renderHome({ busy: true });

    expect(html.match(/disabled=""/g)).toHaveLength(3);
  });

  it('names the root address, every device and the default in the hint', () => {
    const html = renderHome();

    expect(html).toContain('root address');
    expect(html).toContain('every device');
    expect(html).toContain('Board is the default');
  });
});

describe('AwayCard', () => {
  const noop = () => {};
  const renderAway = (over: { awayUntil?: string | null; value?: string; busy?: boolean; error?: string | null } = {}): string =>
    renderToStaticMarkup(
      <AwayCard
        awayUntil={over.awayUntil ?? null}
        value={over.value ?? ''}
        busy={over.busy ?? false}
        error={over.error ?? null}
        onChange={noop}
        onSave={noop}
        onClear={noop}
      />,
    );
  const later = new Date(Date.now() + 5 * 86_400_000).toISOString();

  it('says the person is here, with a disabled Save and no Clear, when no date is held', () => {
    const html = renderAway();
    expect(html).toContain('You are here');
    expect(html).toContain('type="datetime-local"');
    expect(html).toMatch(/<button[^>]*disabled[^>]*>Save/);
    expect(html).not.toContain('Clear');
  });

  it('bounds the input between now and sixty days ahead', () => {
    const html = renderAway();
    expect(html).toMatch(/min="\d{4}-\d{2}-\d{2}T\d{2}:\d{2}"/);
    expect(html).toMatch(/max="\d{4}-\d{2}-\d{2}T\d{2}:\d{2}"/);
  });

  it('reads Away until a date, and offers Clear, when a date is held', () => {
    const html = renderAway({ awayUntil: later });
    expect(html).toContain('Away until ');
    expect(html).toContain('Clear');
  });

  it('enables Save once a time is typed, and keeps the typed value beside a refusal', () => {
    const html = renderAway({ value: '2030-01-02T09:00', error: 'That time has passed.' });
    expect(html).toContain('value="2030-01-02T09:00"');
    expect(html).toContain('That time has passed.');
    expect(html).not.toMatch(/<button[^>]*disabled[^>]*>Save/);
  });
});
