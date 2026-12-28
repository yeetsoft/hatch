import { Link } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { minutesPhrase, type TakeoverView } from '../lib/assistantTakeover';
import { agoPhrase } from '../lib/claim';
import { runnerGlyphLabel, runnerGlyphOf, runnerStateWord, type Touched } from '../lib/conversationLines';
import { rowPercent, rowResetPhrase, usageVars, worstRow } from '../lib/utilization';
import { moneyPhrase } from '../lib/workLog';
import type { ConversationRunnerState, Utilization } from '../types';
import { TicketsTouched } from './AssistantReceipt';
import { RunnerGlyph } from './RunnerGlyph';

export const WALL_OFF_NOTE = 'With the wall off, whoever can reach this board’s address can talk to or take over any runner.';

export interface CardRunner {
  name: string;
  state: ConversationRunnerState;
  claimKey: string | null;
  machine: string | null;
  agent: string | null;
  /** Why an off runner offers no conversations. */
  why: string | null;
}

export interface CardTotals {
  turns: number;
  tokens: number;
  cost: number;
  createdAt: string;
}

/** What a conversation runs on, and what it has cost. */
export function AssistantRunnerCard({
  runner,
  usage,
  totals,
  wallOff,
  now,
  touched = [],
  takeover = null,
  onTake,
  onGive,
}: {
  runner: CardRunner | null;
  /** Null where no runner has reported a reading. */
  usage: Utilization | null;
  /** Null for a conversation not yet started. */
  totals: CardTotals | null;
  wallOff: boolean;
  now: Date;
  /** The tickets the conversation touched, for the block under the totals; none draws none. */
  touched?: readonly Touched[];
  /** Where the takeover stands; null draws no control, as before a conversation starts. */
  takeover?: TakeoverView | null;
  onTake?: () => void;
  onGive?: () => void;
}) {
  const worst = worstRow(usage, now);
  const percent = worst ? rowPercent(worst, now) : 0;

  return (
    <aside className="hatch-assistant-rail" aria-label="What this runs on">
      {runner && (
        <div className={`hatch-assistant-card${takeover?.kind === 'held' ? ' hatch-assistant-card--held' : ''}`}>
          <h3>Running on</h3>
          <div className="hatch-assistant-card__name">
            <RunnerGlyph state={runnerGlyphOf(runner.state)} label={runnerGlyphLabel(runner.name, runner.state)} />
            {runner.name}
          </div>
          {takeover?.kind === 'held' ? (
            <p className="hatch-assistant-card__held">Taken over by you · {minutesPhrase(takeover.minutes)}</p>
          ) : (
            <p className="text-muted">
              {runner.state === 'working' && runner.claimKey ? (
                <>
                  Working <Link to={`/issues/${runner.claimKey}`}>{runner.claimKey}</Link> beside this conversation
                </>
              ) : (
                runnerStateWord(runner.state)
              )}
            </p>
          )}
          {runner.state === 'off' && runner.why && <p className="text-muted">{runner.why}</p>}
          <dl className="hatch-assistant-facts">
            {takeover?.kind === 'held' && <Fact name="Its loop" value="stopped" />}
            {runner.machine && <Fact name="Machine" value={runner.machine} mono />}
            {runner.agent && <Fact name="Agent" value={runner.agent} />}
            {worst && <Fact name="Account usage" value={`${Math.round(percent)}% · ${rowResetPhrase(worst, now)}`} />}
          </dl>
          {worst && (
            <div className="hatch-assistant-usage" aria-hidden="true">
              <div style={{ ...usageVars(percent), width: `${Math.min(100, percent)}%` }} />
            </div>
          )}
          {takeover?.kind === 'held' && <Button onClick={onGive}>Give back</Button>}
          {(takeover?.kind === 'none' || takeover?.kind === 'offer') && <Button onClick={onTake}>Take over {runner.name}</Button>}
        </div>
      )}
      {totals && (
        <div className="hatch-assistant-card">
          <h3>This conversation</h3>
          <dl className="hatch-assistant-facts">
            <Fact name="Turns" value={totals.turns.toLocaleString()} />
            <Fact name="Tokens" value={totals.tokens.toLocaleString()} />
            <Fact name="Notional cost" value={moneyPhrase(totals.cost)} />
            <Fact name="Started" value={agoPhrase(totals.createdAt, now)} />
          </dl>
        </div>
      )}
      <TicketsTouched touched={touched} />
      {wallOff && <p className="hatch-assistant-note">{WALL_OFF_NOTE}</p>}
    </aside>
  );
}

function Fact({ name, value, mono = false }: { name: string; value: string; mono?: boolean }) {
  return (
    <div className="hatch-assistant-fact">
      <dt>{name}</dt>
      <dd className={mono ? 'hatch-assistant-fact--mono' : undefined}>{value}</dd>
    </div>
  );
}
