import { useCallback, useEffect, useId, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { Button, Card, Field, PageHeader } from '@hatch/ui';
import {
  clearMyAway,
  confirmChatLink,
  getBackup,
  getHatchSettings,
  getMyChat,
  putHatchSettings,
  putMyAway,
  putMyHome,
  runBackup,
} from '../api/client';
import { ChatAccountsCard } from '../components/ChatAccountsCard';
import { Command } from '../components/Command';
import { backupState, canRunNow, errorWords, folderWords, keptWords, lastSuccessWords, OFF_WORDS } from '../lib/backup';
import { confirmedWords, confirmFailedWords, readChatLink, stripChatLink } from '../lib/chatLinks';
import type { ConfirmOutcome } from '../lib/chatLinks';
import { LIFETIME_CHOICES, readLifetime, writeLifetime } from '../lib/confirmationLifetime';
import type { Lifetime } from '../lib/confirmationLifetime';
import { message } from '../lib/errors';
import {
  credentialClear,
  credentialIsRemovable,
  credentialIsUnreadable,
  credentialPlaceholder,
  credentialSave,
  defaultTokensChanged,
  defaultTokensOf,
  defaultTokensProblem,
  defaultTokensSave,
  heavyRowChanged,
  heavyRowOf,
  heavyRowProblem,
  heavyRowSave,
  nameSave,
  peckSave,
  SECRETS_BLOCKED_WORDS,
  secretsBlocked,
  adminSettingEditable,
  UNREADABLE_WORDS,
} from '../lib/hatchSettings';
import type { CredentialField, DefaultTokenField } from '../lib/hatchSettings';
import { awayInstant, awayLine, awayMax, awayMin, endAway, saveAway } from '../lib/awayUntil';
import { chooseHome, homeCardApplies, homeOf, HOME_CHOICES } from '../lib/homeScreen';
import type { Home } from '../lib/homeScreen';
import { announceLocalPersonChanged } from '../lib/localPerson';
import { groupedTokens } from '../lib/runners';
import { useAttentionContext } from '../lib/useAttentionContext';
import { useLoaded } from '../lib/useLoaded';
import { useMe } from '../lib/useMe';
import { compactTokens, TOKEN_FIELD_HINT } from '../lib/workLog';
import type { BackupStatus, HatchSettings, HatchSettingsWriteRequest, MeChat } from '../types';

/** Which of the page's saves is mid-request, or none. */
type Busy = CredentialField | 'name' | 'defaultTokens' | 'peck' | 'heavyRow' | null;

/** One agent's credential card: what it is called, and how an operator gets one. */
const AGENT_CREDENTIALS: {
  field: CredentialField;
  title: string;
  /** What the credential is called on the buttons: "Save token", "Remove API key". */
  noun: string;
  label: string;
  hint: ReactNode;
  steps: ReactNode;
}[] = [
  {
    field: 'claudeSubscriptionToken',
    title: 'Claude subscription token',
    noun: 'token',
    label: 'Token',
    hint: "An OAuth token for your own Claude subscription. It is what a container runner's entrypoint authenticates the claude CLI it starts with - an install whose runners all run on somebody's own machine needs none. Stored sealed, and never read back.",
    steps: (
      <>
        <li>
          Install the{' '}
          <a href="https://docs.claude.com/en/docs/claude-code/setup" target="_blank" rel="noreferrer">
            claude CLI
          </a>{' '}
          if it isn&rsquo;t already there, and make sure it&rsquo;s logged into the claude.ai
          account whose subscription you want tracked.
        </li>
        <li>
          Run <Command command="claude setup-token" /> and authorize it in the browser prompt
          that opens.
        </li>
        <li>
          It prints a token starting with <code>sk-ant-oat-</code> — copy it.
        </li>
        <li>Paste it into the Token field below and click Save token.</li>
      </>
    ),
  },
  {
    field: 'codexApiKey',
    title: 'Codex API key',
    noun: 'API key',
    label: 'API key',
    hint: (
      <>
        It is what a container runner exports as <code>CODEX_API_KEY</code> for <code>codex exec</code>,
        the only mode that reads that variable. A ChatGPT-subscription login cannot be passed this way,
        since its <code>auth.json</code> is a file rather than one variable, and the models an API key
        reaches can differ from a ChatGPT login&rsquo;s. An install whose runners all run on
        somebody&rsquo;s own machine needs none. Stored sealed, and never read back.
      </>
    ),
    steps: (
      <>
        <li>
          Create an API key in the{' '}
          <a href="https://platform.openai.com/api-keys" target="_blank" rel="noreferrer">
            OpenAI platform dashboard
          </a>
          .
        </li>
        <li>Copy it — the dashboard shows it once.</li>
        <li>Paste it into the API key field below and click Save API key.</li>
      </>
    ),
  },
  {
    field: 'xaiApiKey',
    title: 'Grok Build API key',
    noun: 'API key',
    label: 'API key',
    hint: (
      <>
        It is what a container runner exports as <code>XAI_API_KEY</code>. <code>grok login</code> is for
        interactive machines and does not travel to a container. An install whose runners all run on
        somebody&rsquo;s own machine needs none. Stored sealed, and never read back.
      </>
    ),
    steps: (
      <>
        <li>
          Create an API key in the{' '}
          <a href="https://console.x.ai" target="_blank" rel="noreferrer">
            xAI console
          </a>
          .
        </li>
        <li>Copy it — the console shows it once.</li>
        <li>Paste it into the API key field below and click Save API key.</li>
      </>
    ),
  },
];

/**
 * The things a Hatch install of its own configures - a credential per agent, and
 * a name - and the one thing this browser does.
 *
 * Open to every signed-in User rather than gated to Admin, because an install
 * with no Administrator yet - every install that is only somebody's tracker -
 * still has to be able to set them. They are the same site settings under the
 * same keys that back everything else this install configures.
 *
 * The credentials are one table, one card per supported agent, because they
 * follow the same rules - each is never read back, saved only when non-blank,
 * and removed by its own button. The name is written out beside them: it
 * behaves differently, since it is a name that always is read back. The rules
 * each follows are in lib/hatchSettings.ts, which is where they are tested.
 *
 * The Backups card reads `getBackup` on its own load, so neither it nor the
 * settings failing to load hides the other, and lib/backup.ts owns every
 * sentence it says.
 *
 * The Home screen card, just above the last one, is the person's rather than
 * the browser's: which screen the logo and the root open is written to their
 * own row with `putMyHome`, the same way the name above is, and it fires the
 * same LOCAL_PERSON_CHANGED event so the rest of the app re-reads it with no
 * reload. lib/homeScreen.ts owns its rules - whether the card is drawn at
 * all, and what pressing a radio does.
 *
 * The last card is neither: how long a confirmation stays in the corner is
 * remembered by this browser, like the theme, and never sent anywhere. So it
 * is drawn outside everything the server says - the wall being up, or the
 * settings failing to load, takes nothing from it.
 */
export function SettingsPage() {
  const { data: settings, setData, error, setError } = useLoaded<HatchSettings>(getHatchSettings);
  const { me, isAdmin } = useMe();
  const editable = adminSettingEditable(me, isAdmin);
  const [drafts, setDrafts] = useState<Record<CredentialField, string>>({
    claudeSubscriptionToken: '',
    codexApiKey: '',
    xaiApiKey: '',
  });
  const [name, setName] = useState<string | null>(null);
  const [tokenDraft, setTokenDraft] = useState<Record<DefaultTokenField, string> | null>(null);
  const [heavyDraft, setHeavyDraft] = useState<string | null>(null);
  const heavyDraftValue = heavyDraft ?? (settings ? heavyRowOf(settings) : '');
  const tokenDraftValue =
    tokenDraft ?? (settings ? defaultTokensOf(settings) : { defaultMaxTokens: '', defaultMaxTokensPerHour: '' });
  // Which button is mid-request, so one card's Save does not spin the other's.
  const [busy, setBusy] = useState<Busy>(null);
  const [lifetime, setLifetime] = useState<Lifetime>(readLifetime);
  // Its own load, not `settings`: the card is drawn whichever of the two fails.
  const {
    data: backup,
    setData: setBackup,
    error: backupError,
    reload: reloadBackup,
  } = useLoaded<BackupStatus>(getBackup);
  // Its own load too, so it failing hides nothing else and nothing else failing hides it.
  // When a waiting link is judged to have run out: read again with every load of the list.
  const [chatNow, setChatNow] = useState(() => Date.now());
  const loadChat = useCallback(async () => {
    const loaded = await getMyChat();
    setChatNow(Date.now());
    return loaded;
  }, []);
  const { data: chat, error: chatError, reload: reloadChat } = useLoaded<MeChat>(loadChat);
  const [chatNotice, setChatNotice] = useState<ConfirmOutcome | null>(null);
  const location = useLocation();
  const navigate = useNavigate();
  // One POST per confirmation link, though React runs an effect twice in development.
  const confirming = useRef(false);

  useEffect(() => {
    const secret = readChatLink(location.search);
    if (secret === null || confirming.current) return;
    confirming.current = true;
    // The secret leaves the address before anything else, so Back does not bring it
    // back. It lives only in this closure: never stored, never drawn.
    navigate(
      { pathname: location.pathname, search: stripChatLink(location.search), hash: location.hash },
      { replace: true },
    );
    confirmChatLink(secret)
      .then((link) => setChatNotice(confirmedWords(link)))
      .catch((err) => setChatNotice(confirmFailedWords(err)))
      .finally(() => {
        confirming.current = false;
        void reloadChat();
      });
  }, [location.search, location.pathname, location.hash, navigate, reloadChat]);

  const { reload: reloadAttention } = useAttentionContext();
  const [backupRunning, setBackupRunning] = useState(false);
  const [backupRunError, setBackupRunError] = useState<string | null>(null);
  const [homeSaved, setHomeSaved] = useState<Home | null>(null);
  const [homeBusy, setHomeBusy] = useState(false);
  const [homeError, setHomeError] = useState<string | null>(null);

  async function onChooseHome(home: Home) {
    setHomeBusy(true);
    const result = await chooseHome(home, { put: putMyHome, announce: announceLocalPersonChanged });
    if ('saved' in result) {
      setHomeSaved(result.saved);
      setHomeError(null);
    } else {
      setHomeError(result.error);
    }
    setHomeBusy(false);
  }

  const [awaySaved, setAwaySaved] = useState<string | null | undefined>(undefined);
  const [awayValue, setAwayValue] = useState('');
  const [awayBusy, setAwayBusy] = useState(false);
  const [awayError, setAwayError] = useState<string | null>(null);

  async function onSaveAway() {
    setAwayBusy(true);
    const result = await saveAway(awayValue, { put: putMyAway, announce: announceLocalPersonChanged });
    if ('saved' in result) {
      setAwaySaved(result.saved.awayUntil ?? null);
      setAwayError(null);
    } else {
      // A refusal keeps what was typed, beside the server's own sentence.
      setAwayError(result.error);
    }
    setAwayBusy(false);
  }

  async function onClearAway() {
    setAwayBusy(true);
    const result = await endAway({ clear: clearMyAway, announce: announceLocalPersonChanged });
    if ('saved' in result) {
      setAwaySaved(result.saved.awayUntil ?? null);
      setAwayValue('');
      setAwayError(null);
    } else {
      setAwayError(result.error);
    }
    setAwayBusy(false);
  }

  async function backUpNow() {
    setBackupRunning(true);
    try {
      // A failed run is a 200 with lastError set, so it shows through errorWords;
      // only a refusal throws. setData also drops any read still in flight.
      setBackup(await runBackup());
      setBackupRunError(null);
      // So the badge drops at once rather than a poll later.
      void reloadAttention();
    } catch (err) {
      setBackupRunError(message(err));
      // A 409 means a run is finishing: show the card's truth, not the refusal's.
      void reloadBackup();
    } finally {
      setBackupRunning(false);
    }
  }

  async function save(what: NonNullable<Busy>, request: HatchSettingsWriteRequest) {
    setBusy(what);
    try {
      // The response is the settings as they now read, so there is nothing to
      // reload - and that card's input is emptied rather than filled with what
      // came back, which is dots.
      setData(await putHatchSettings(request));
      if (what !== 'name' && what !== 'defaultTokens' && what !== 'peck' && what !== 'heavyRow') setDrafts((d) => ({ ...d, [what]: '' }));
      if (what === 'defaultTokens') setTokenDraft(null);
      if (what === 'heavyRow') setHeavyDraft(null);
      setError(null);
      // The bar is mounted alongside this page and a route change here is
      // not a page load, so it is told rather than left to find out.
      if (what === 'name') announceLocalPersonChanged();
    } catch (err) {
      setError(message(err));
    } finally {
      setBusy(null);
    }
  }

  return (
    <div className="hatch-page">
      <PageHeader
        title="Settings"
        description="What this installation of Hatch knows about the account it runs on and the person it runs for, and how this browser behaves."
      />

      {error && <p className="text-danger">{error}</p>}

      {settings &&
        AGENT_CREDENTIALS.map((c) => (
          <CredentialCard
            key={c.field}
            credential={c}
            settings={settings}
            draft={drafts[c.field]}
            busy={busy}
            onDraft={(value) => setDrafts((d) => ({ ...d, [c.field]: value }))}
            onSave={() => void save(c.field, credentialSave(c.field, drafts[c.field])!)}
            onClear={() => void save(c.field, credentialClear(c.field))}
          />
        ))}

      <p className="text-muted">
        An <code>ollama</code> runner needs no credential here: it is configured on the runner
        itself, by <code>HATCH_OLLAMA_HOST</code>.
      </p>

      {/* Absent wherever the wall is up, which is every cluster install: there
          a person is a person because they enrolled, and their name is already
          on everything they write. A box that could not change that would be a
          box that lied. */}
      {settings?.localPersonNameApplies && (
        <Card>
          <h2 className="hatch-section-title">Your name</h2>
          <Field
            label="Name"
            hint="What Hatch signs everything this browser does with - every comment, every move, every event. Leave it empty and Hatch uses a default and says so in the nav."
          >
            <input
              value={name ?? settings.localPersonName}
              placeholder="Nobody has said"
              onChange={(e) => setName(e.target.value)}
            />
          </Field>
          <div className="hatch-form-actions">
            <Button
              variant="primary"
              loading={busy === 'name'}
              disabled={busy !== null || name === null || name.trim() === settings.localPersonName}
              onClick={() => void save('name', nameSave(name ?? '')).then(() => setName(null))}
            >
              Save name
            </Button>
          </div>
        </Card>
      )}

      <Card>
        <h2 className="hatch-section-title">Backups</h2>
        {backupError && <p className="text-danger">{backupError}</p>}
        {backup && backupState(backup) === 'off' && (
          <p>
            {OFF_WORDS} <Link to="/docs/backup-restore-and-replication">How to set one</Link>
          </p>
        )}
        {backup && backupState(backup) !== 'off' && (
          <>
            <p>{lastSuccessWords(backup)}</p>
            {errorWords(backup) !== null && <p className="text-danger">{errorWords(backup)}</p>}
            {backupState(backup) === 'kept' && <p>{keptWords(backup)}</p>}
            <p>{folderWords(backup)}</p>
          </>
        )}
        {backup?.configured && (
          <>
            {backupRunError && <p className="text-danger">{backupRunError}</p>}
            <div className="hatch-form-actions">
              <Button
                variant="primary"
                loading={backupRunning}
                disabled={!canRunNow(backup, backupRunning)}
                onClick={() => void backUpNow()}
              >
                Back up now
              </Button>
            </div>
          </>
        )}
      </Card>

      {settings && (
        <TokenBudgetCard
          settings={settings}
          editable={editable}
          draft={tokenDraftValue}
          busy={busy}
          onChange={(field, value) => setTokenDraft({ ...tokenDraftValue, [field]: value })}
          onSave={() => void save('defaultTokens', defaultTokensSave(tokenDraftValue))}
        />
      )}

      {settings && (
        <HeavyRowCard
          settings={settings}
          editable={editable}
          draft={heavyDraftValue}
          busy={busy}
          onChange={setHeavyDraft}
          onSave={() => void save('heavyRow', heavyRowSave(heavyDraftValue))}
        />
      )}

      {settings && (
        <PeckCard
          settings={settings}
          editable={editable}
          busy={busy}
          onChange={(on) => void save('peck', peckSave(on))}
        />
      )}

      {homeCardApplies(me) && (
        <HomeScreenCard
          checked={homeSaved ?? homeOf(me)}
          busy={homeBusy}
          error={homeError}
          onChoose={(home) => void onChooseHome(home)}
        />
      )}

      {homeCardApplies(me) && (
        <AwayCard
          awayUntil={awaySaved === undefined ? (me?.awayUntil ?? null) : awaySaved}
          value={awayValue}
          busy={awayBusy}
          error={awayError}
          onChange={setAwayValue}
          onSave={() => void onSaveAway()}
          onClear={() => void onClearAway()}
        />
      )}

      <ChatAccountsCard chat={chat} notice={chatNotice} now={chatNow} onChanged={() => void reloadChat()} />
      {chatError && homeCardApplies(me) && <p className="text-danger">{chatError}</p>}

      <Card>
        <h2 className="hatch-section-title">Confirmations</h2>
        <Field
          label="Close after"
          hint="How long a chicklet stays in the bottom-left corner after an issue is filed or a card is moved. It waits while the pointer or keyboard focus is on it, while a dialog is open, and while the tab is hidden. Remembered by this browser only, and it takes effect for the next one."
        >
          <select
            value={choiceOf(lifetime)}
            onChange={(e) => {
              const chosen = LIFETIME_CHOICES.find((c) => choiceOf(c.value) === e.target.value)?.value ?? null;
              setLifetime(chosen);
              writeLifetime(chosen);
            }}
          >
            {LIFETIME_CHOICES.map((c) => (
              <option key={choiceOf(c.value)} value={choiceOf(c.value)}>
                {c.label}
              </option>
            ))}
          </select>
        </Field>
      </Card>
    </div>
  );
}

/**
 * One agent's credential card. With no `HATCH_SECRET_KEY` the server refuses to
 * store a secret, so the card says so beside the field and Save is off before
 * anyone types; Remove is untouched, since clearing needs no key.
 */
export function CredentialCard({
  credential: c,
  settings,
  draft,
  busy,
  onDraft,
  onSave,
  onClear,
}: {
  credential: (typeof AGENT_CREDENTIALS)[number];
  settings: HatchSettings;
  draft: string;
  busy: Busy;
  onDraft: (value: string) => void;
  onSave: () => void;
  onClear: () => void;
}) {
  const blocked = secretsBlocked(settings);
  return (
    <Card>
      <h2 className="hatch-section-title">{c.title}</h2>
      <ol className="hatch-runner-needs">{c.steps}</ol>
      <Field label={c.label} hint={c.hint}>
        <input
          type="password"
          autoComplete="off"
          value={draft}
          placeholder={credentialPlaceholder(settings, c.field)}
          onChange={(e) => onDraft(e.target.value)}
        />
      </Field>
      {credentialIsUnreadable(settings, c.field) && (
        <p className="text-muted">
          {UNREADABLE_WORDS} <Link to="/docs/troubleshooting">Troubleshooting</Link>
        </p>
      )}
      {blocked && (
        <p className="text-muted">
          {SECRETS_BLOCKED_WORDS} <Link to="/docs/environment-variables">Environment variables</Link>
        </p>
      )}
      <div className="hatch-form-actions">
        <Button
          variant="primary"
          loading={busy === c.field}
          disabled={busy !== null || blocked || credentialSave(c.field, draft) === null}
          onClick={onSave}
        >
          Save {c.noun}
        </Button>
        {/* Its own button rather than "save a blank field", so a credential
            cannot be removed by tabbing through a form and pressing Save. */}
        <Button
          variant="danger"
          disabled={busy !== null || !credentialIsRemovable(settings, c.field)}
          onClick={onClear}
        >
          Remove {c.noun}
        </Button>
      </div>
    </Card>
  );
}

/** An option's value: a select's values are strings, and Never is null. */
const choiceOf = (value: Lifetime): string => (value === null ? 'never' : String(value));

export function TokenBudgetCard({
  settings,
  editable,
  draft,
  busy,
  onChange,
  onSave,
}: {
  settings: HatchSettings;
  editable: boolean;
  draft: Record<DefaultTokenField, string>;
  busy: Busy;
  onChange: (field: DefaultTokenField, value: string) => void;
  onSave: () => void;
}) {
  const problem = defaultTokensProblem(draft);
  return (
    <Card>
      <h2 className="hatch-section-title">Runner token budget</h2>
      {editable ? (
        <>
          <Field label="Default max tokens per run" hint={TOKEN_FIELD_HINT}>
            <input
              value={draft.defaultMaxTokens}
              onChange={(e) => onChange('defaultMaxTokens', e.target.value)}
              onBlur={(e) => onChange('defaultMaxTokens', groupedTokens(e.target.value))}
            />
          </Field>
          <Field label="Default max tokens per hour" hint={TOKEN_FIELD_HINT}>
            <input
              value={draft.defaultMaxTokensPerHour}
              onChange={(e) => onChange('defaultMaxTokensPerHour', e.target.value)}
              onBlur={(e) => onChange('defaultMaxTokensPerHour', groupedTokens(e.target.value))}
            />
          </Field>
          {problem && <p className="text-danger">{problem}</p>}
          <div className="hatch-form-actions">
            <Button
              variant="primary"
              loading={busy === 'defaultTokens'}
              disabled={busy !== null || !defaultTokensChanged(draft, settings) || problem !== null}
              onClick={onSave}
            >
              Save
            </Button>
          </div>
        </>
      ) : (
        <>
          <p>Default max tokens per run: {tokenWords(settings.defaultMaxTokens)}</p>
          <p>Default max tokens per hour: {tokenWords(settings.defaultMaxTokensPerHour)}</p>
          <p className="text-muted">Admins only.</p>
        </>
      )}
    </Card>
  );
}

/**
 * How much of the account's five-hour session window may be used before the
 * board holds heavy rows back. An admin - and, with the wall off, the person
 * at the machine - edits it; everybody else is told what it is.
 */
export function HeavyRowCard({
  settings,
  editable,
  draft,
  busy,
  onChange,
  onSave,
}: {
  settings: HatchSettings;
  editable: boolean;
  draft: string;
  busy: Busy;
  onChange: (value: string) => void;
  onSave: () => void;
}) {
  const problem = heavyRowProblem(draft);
  return (
    <Card>
      <h2 className="hatch-section-title">Heavy rows</h2>
      {editable ? (
        <>
          <Field
            label="Session window threshold (%)"
            hint="How much of the five-hour window may be used before heavy rows wait. 80 until changed."
          >
            <input inputMode="numeric" value={draft} onChange={(e) => onChange(e.target.value)} />
          </Field>
          {problem && <p className="text-danger">{problem}</p>}
          <div className="hatch-form-actions">
            <Button
              variant="primary"
              loading={busy === 'heavyRow'}
              disabled={busy !== null || !heavyRowChanged(draft, settings) || problem !== null}
              onClick={onSave}
            >
              Save threshold
            </Button>
          </div>
        </>
      ) : (
        <>
          <p>Session window threshold: {settings.heavyRowThreshold}%</p>
          <p className="text-muted">An admin sets this.</p>
        </>
      )}
    </Card>
  );
}

const tokenWords = (n: number | null): string => (n === null ? 'No cap' : `${compactTokens(n)} tokens`);

/**
 * Whether Peck is on. An admin - and, with the wall off, the person at the
 * machine - gets the switch, which saves as it is pressed. Everybody else is
 * told which way it is set.
 */
export function PeckCard({
  settings,
  editable,
  busy,
  onChange,
}: {
  settings: HatchSettings;
  editable: boolean;
  busy: Busy;
  onChange: (on: boolean) => void;
}) {
  return (
    <Card>
      <h2 className="hatch-section-title">Peck</h2>
      <p className="text-muted">
        Peck is the app at <code>/peck/</code>. Turning it off deletes nothing. <Link to="/docs/peck">About Peck</Link>
      </p>
      {editable ? (
        <fieldset className="hatch-landing-choice">
          <label>
            <input
              type="checkbox"
              checked={settings.peckEnabled}
              disabled={busy !== null}
              onChange={(e) => onChange(e.target.checked)}
            />
            Peck is on
          </label>
        </fieldset>
      ) : (
        <>
          <p>{settings.peckEnabled ? 'Peck is on.' : 'Peck is off.'}</p>
          <p className="text-muted">Only an admin can change this.</p>
        </>
      )}
    </Card>
  );
}

export function HomeScreenCard({
  checked,
  busy,
  error,
  onChoose,
}: {
  checked: Home;
  busy: boolean;
  error: string | null;
  onChoose: (home: Home) => void;
}) {
  const name = useId();
  return (
    <Card>
      <h2 className="hatch-section-title">Home screen</h2>
      <Field
        as="div"
        label="Opens at"
        hint="What the root address opens, and the Hatch logo at the left of the bar. It is the person's own - the same on every device they sign into - and Board is the default."
      >
        <fieldset className="hatch-landing-choice">
          {HOME_CHOICES.map((c) => (
            <label key={c.value}>
              <input
                type="radio"
                name={name}
                checked={checked === c.value}
                disabled={busy}
                onChange={() => onChoose(c.value)}
              />
              {c.label}
            </label>
          ))}
        </fieldset>
      </Field>
      {error && <p className="text-danger">{error}</p>}
    </Card>
  );
}

/**
 * Where a person says when they are back. While it holds, a question that waits
 * on every owner uses the project's away waits. A key cannot set it, so the
 * card is drawn where the home card is: for a person, not a program.
 */
export function AwayCard({
  awayUntil,
  value,
  busy,
  error,
  onChange,
  onSave,
  onClear,
}: {
  awayUntil: string | null;
  value: string;
  busy: boolean;
  error: string | null;
  onChange: (value: string) => void;
  onSave: () => void;
  onClear: () => void;
}) {
  const now = new Date();
  const away = awayLine(awayUntil, now) !== 'You are here';
  return (
    <Card className="hatch-away-card">
      <h2 className="hatch-section-title">Away</h2>
      <p className="hatch-away-line">{awayLine(awayUntil, now)}</p>
      <Field
        label="Back on"
        hint="Your date and time, up to 60 days ahead. While every owner of a project is away, its questions use the project's away waits. You are back when the time comes, or when you clear it."
      >
        <input
          type="datetime-local"
          value={value}
          min={awayMin(now)}
          max={awayMax(now)}
          disabled={busy}
          onChange={(e) => onChange(e.target.value)}
        />
      </Field>
      <div className="hatch-inline-form hatch-away-actions">
        <Button disabled={busy || awayInstant(value) === null} onClick={onSave}>
          Save
        </Button>
        {away && (
          <Button disabled={busy} onClick={onClear}>
            Clear
          </Button>
        )}
      </div>
      {error && <p className="text-danger">{error}</p>}
    </Card>
  );
}
