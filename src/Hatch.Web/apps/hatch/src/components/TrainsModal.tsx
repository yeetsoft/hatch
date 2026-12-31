import { useEffect, useId, useRef, useState } from 'react';
import type { CSSProperties, ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { Badge, Button, Modal, ProjectMark, Text } from '@hatch/ui';
import { projectLogoUrl } from '../lib/projectLogo';
import {
  actClause,
  approvedHeading,
  arriveAtLine,
  arrivalWords,
  buildWord,
  cardFor,
  chosenLine,
  failedLine,
  failingWords,
  folded,
  footWords,
  gateWords,
  heardClause,
  intervalWords,
  isHead,
  isSpur,
  lampCounts,
  lampWord,
  lastWordsLead,
  lines,
  MOVERS,
  moverChip,
  openKeyAfterPress,
  parkedHeading,
  priorityLabel,
  readLine,
  reviewHeading,
} from '../lib/trains';
import { MOVER_KEY, TRAIN_RULES } from '../lib/trainRules';
import type { RuleNumbers } from '../lib/trainRules';
import { MoverRing, PriorityMark, StateChip, TagChip } from './TrainChips';
import { TrainGlyph } from './TrainGlyph';
import { TrainsDriverPanel } from './TrainsDriverPanel';
import { TrainsPanel, trainsPanelId } from './TrainsPanel';
import { NO_PRESSES } from './TrainsPresses';
import type { PendingAsk, TrainPresses } from './TrainsPresses';
import type { Lamp } from '../lib/trains';
import type {
  IssueCard,
  Project,
  Train,
  TrainBounds,
  TrainDriver,
  TrainRow,
  TrainTest,
  TrainTrunk,
  TrainsRead,
} from '../types';

const RULES_ID = 'hatch-trains-rules';

const LAMP_TONE = { standing: 'danger', waiting: 'warn', moving: 'success', empty: 'muted' } as const;

/**
 * Every project's merge train in one dialog: the top of each line - what happens next, the trunk, and who
 * drives it.
 *
 * A pure view of `read`. Nothing here works out a lamp, an order or a sentence: the lines come in the read's
 * order, the Next sentence is the board's own, and the words that put a time or a build into a phrase are
 * `lib/trains`. Nothing moves while it is open: a read that changed no fact changes no node, so scroll and
 * focus stay where they are, and only the "Read N seconds ago" line - a small child with its own tick -
 * counts up between reads.
 */
export function TrainsModal({
  open,
  onClose,
  read,
  readAt,
  failedAt,
  error,
  everySeconds,
  onRetry,
  projects,
  at,
  cards,
  onTake,
  now,
  rulesOpen,
  presses = NO_PRESSES,
}: {
  open: boolean;
  onClose: () => void;
  read: TrainsRead | null;
  /** When `read` was made, in milliseconds. */
  readAt: number | null;
  /** When the newest read failed, or null where it worked. */
  failedAt: number | null;
  error: string | null;
  everySeconds: number;
  onRetry: () => void;
  /** Each project by key, for its name and colour; a project it lacks is drawn by its key. */
  projects: ReadonlyMap<string, Project>;
  /** The project whose line to bring into view and focus when the dialog opens: the attention panel's row for a
      stalled train. Done once for each opening, when the first read is drawn, and never by the re-reads. */
  at?: string | null;
  /** The board's own cards, for "Show it on the board" on a row's panel. */
  cards: readonly IssueCard[];
  onTake: (card: IssueCard) => void;
  /** The moment the ticking line starts from; left off, the clock's. For a test. */
  now?: number;
  /** Whether the page of rules starts open. For a test; the button turns it on and off. */
  rulesOpen?: boolean;
  /** The calls a press on a standing train makes; left off, none does anything. */
  presses?: TrainPresses;
}) {
  const [showRules, setShowRules] = useState(rulesOpen ?? false);
  const asOf = new Date(readAt ?? 0);
  const name = (key: string) => projects.get(key)?.name ?? key;
  const trains = read?.trains ?? [];
  const shown = lines(trains);
  const rest = folded(trains);
  const [openKey, setOpenKey] = useState<string | null>(null);
  useEffect(() => {
    if (!open) setOpenKey(null);
  }, [open]);
  const onPress = (key: string) => setOpenKey((was) => openKeyAfterPress(was, key));
  const onShow = (card: IssueCard) => {
    onClose();
    onTake(card);
  };

  /* The dialog opened at one line. A parent's effect runs after its child's, so this follows `Modal`'s own step
     of focusing the panel, and the line keeps the focus. The read may arrive after the dialog does, so it waits
     for one, and then does it once: the re-reads every few seconds must not scroll the person back. */
  const lineList = useRef<HTMLDivElement>(null);
  const arrived = useRef(false);
  useEffect(() => {
    if (!open) {
      arrived.current = false;
      return;
    }
    if (!at || read === null || arrived.current) return;
    arrived.current = true;
    arriveAtLine(lineList.current, at);
  }, [open, at, read]);

  return (
    <Modal
      open={open}
      onClose={onClose}
      width="wide"
      title={
        <span className="hatch-trains-title">
          <TrainGlyph className="hatch-trains-title-glyph" />
          Merge trains
        </span>
      }
    >
      <div className="hatch-trains">
        <div className="hatch-trains-top">
          {read !== null && readAt !== null && (
            <>
              <ul className="hatch-trains-tally" aria-label="Lines by lamp">
                {lampCounts(trains).map(({ lamp, words }) => (
                  <li key={lamp}>
                    <Badge tone={LAMP_TONE[lamp]}>{words}</Badge>
                  </li>
                ))}
              </ul>
              <Ticking now={now}>
                {(at) => (
                  <Text tone="muted" className="hatch-trains-read">
                    {readLine(readAt, everySeconds, at)}
                  </Text>
                )}
              </Ticking>
            </>
          )}
          <Button
            variant="secondary"
            className={`hatch-trains-how${read !== null && readAt !== null ? '' : ' hatch-trains-how--alone'}`}
            aria-expanded={showRules}
            aria-controls={RULES_ID}
            onClick={() => setShowRules((on) => !on)}
          >
            How a train runs
          </Button>
        </div>

        {read !== null && readAt !== null && failedAt !== null && (
          <div role="alert" className="hatch-trains-failed">
            <Ticking now={now}>{(at) => <span>{failedLine(readAt, at)}</span>}</Ticking>
            {error && <span className="hatch-trains-failed-why">{error}</span>}
            <Button variant="secondary" onClick={onRetry}>
              Try again
            </Button>
          </div>
        )}

        {read === null && failedAt !== null && (
          <div role="alert" className="hatch-trains-failed">
            <span>The merge trains could not be read{error ? `: ${error}` : '.'}</span>
            <Button variant="secondary" onClick={onRetry}>
              Try again
            </Button>
          </div>
        )}

        {read === null && failedAt === null && (
          <p role="status" className="hatch-trains-reading">
            Reading the merge trains…
          </p>
        )}

        {showRules && <TrainRules read={read} projects={projects} onClose={onClose} />}

        {read !== null && (
          <>
            {shown.length > 0 && (
              <div className="hatch-trains-lines" ref={lineList}>
                {shown.map((train) => (
                  <TrainLine
                    key={train.project}
                    train={train}
                    project={projects.get(train.project)}
                    tests={read.tests}
                    bounds={read.bounds}
                    asOf={asOf}
                    onClose={onClose}
                    openKey={openKey}
                    onPress={onPress}
                    cards={cards}
                    onShow={onShow}
                    presses={presses}
                  />
                ))}
              </div>
            )}

            {(rest.length > 0 || shown.length === 0) && (
              <div className="hatch-trains-foot">
                {shown.length === 0 ? (
                  <span>Nothing is approved or in review in any project.</span>
                ) : (
                  <span>Nothing in review or approved:</span>
                )}
                {shown.length > 0 && rest.map((t) => <Mark key={t.project} train={t} project={projects.get(t.project)} small />)}
                <span className="hatch-trains-foot-grow" />
                <span>{footWords(rest, name)}</span>
                {shown.length === 0 && (
                  <ul className="hatch-trains-foot-drivers" aria-label="Who drives each project">
                    {rest.map((t) => (
                      <li key={t.project}>
                        <Mark train={t} project={projects.get(t.project)} small />
                        <span>{t.driver.name === null ? 'no driver' : `driven by ${t.driver.name}`}</span>
                      </li>
                    ))}
                  </ul>
                )}
              </div>
            )}
          </>
        )}
      </div>
    </Modal>
  );
}

/** A sample of each kind of chip a rule speaks of, drawn by the same components the rows use. */
function TrainRules({ read, projects, onClose }: { read: TrainsRead | null; projects: ReadonlyMap<string, Project>; onClose: () => void }) {
  if (read === null) {
    return (
      <section id={RULES_ID} className="hatch-trains-how-page" aria-label="How a train runs">
        <p className="hatch-trains-reading">The rules are written from the board's read of the trains, which has not landed yet.</p>
      </section>
    );
  }
  const numbers: RuleNumbers = { bounds: read.bounds, interval: intervalWords(read.trains) };
  const driven = read.trains.find((t) => t.driver.name !== null);
  const samples: Record<number, ReactNode> = {
    1: read.trains.slice(0, 3).map((t) => <Mark key={t.project} train={t} project={projects.get(t.project)} small />),
    2: (
      <>
        <PriorityMark priority="emergency" />
        <PriorityMark priority="expedited" />
        <TagChip tag="fixes-trunk" />
        <span className="hatch-trains-place">1, 2, 3</span>
      </>
    ),
    3: ['ready', 'bringing-current', 'waiting-on-checks'].map((state) => <StateChip key={state} state={state} />),
    4: ['held-person', 'held-trunk', 'going-back'].map((state) => <StateChip key={state} state={state} />),
    5: ['needs-approval', 'boarding'].map((state) => <StateChip key={state} state={state} />),
    6: driven && (
      <>
        <TrainGlyph className="hatch-trains-driver-glyph" />
        <strong className="hatch-trains-driver-name">{driven.driver.name} drives</strong>
        {driven.driver.nextInLine && <span>next in line: {driven.driver.nextInLine}</span>}
      </>
    ),
  };

  return (
    <section id={RULES_ID} className="hatch-trains-how-page" aria-label="How a train runs">
      <h3 className="hatch-trains-how-head">How a train runs</h3>
      <ol className="hatch-trains-rules">
        {TRAIN_RULES.map((rule) => (
          <li key={rule.n} className="hatch-trains-rule">
            <h4 className="hatch-trains-rule-title">
              <span className="hatch-trains-rule-n" aria-hidden="true">
                {rule.n}
              </span>
              {rule.title}
            </h4>
            <div className="hatch-trains-rule-chips">{samples[rule.n]}</div>
            <p className="hatch-trains-rule-text">{rule.text(numbers)}</p>
          </li>
        ))}
      </ol>
      <ul className="hatch-trains-key" aria-label="Who moves a ticket next">
        {MOVER_KEY.map(({ kind, text }) => (
          <li key={kind} className={`hatch-trains-key-item${kind === 'nobody' ? ' hatch-trains-mover--nobody' : ''}`}>
            <span className="hatch-trains-key-who">
              <MoverRing kind={kind} />
              {MOVERS[kind].words}
            </span>
            <span className="hatch-trains-key-says">{text(numbers)}</span>
          </li>
        ))}
      </ul>
      <p className="hatch-trains-how-more">
        <Link to="/docs/review-pull-requests-and-the-merge-train#the-merge-train" onClick={onClose}>
          Read more in the docs: review, pull requests and the merge train
        </Link>
      </p>
    </section>
  );
}

/** A child that counts the seconds on its own, so the lines around it are never drawn again for it. */
function Ticking({ now, children }: { now?: number; children: (at: Date) => ReactNode }) {
  const [at, setAt] = useState(() => now ?? Date.now());
  useEffect(() => {
    const timer = setInterval(() => setAt(Date.now()), 1000);
    return () => clearInterval(timer);
  }, []);
  return <>{children(new Date(at))}</>;
}

function Mark({ train, project, small = false }: { train: Train; project: Project | undefined; small?: boolean }) {
  return (
    <ProjectMark
      size={small ? 'sm' : 'md'}
      letters={project?.key ?? train.project}
      color={project?.color ?? null}
      icon={project?.icon ?? null}
      logoUrl={project ? projectLogoUrl(project) : null}
      title={project?.name ?? train.project}
    />
  );
}

function TrainLine({
  train,
  project,
  tests,
  bounds,
  asOf,
  onClose,
  openKey,
  onPress,
  cards,
  onShow,
  presses,
}: {
  train: Train;
  project: Project | undefined;
  tests: readonly TrainTest[];
  bounds: TrainBounds;
  /** When the read was made. */
  asOf: Date;
  onClose: () => void;
  openKey: string | null;
  onPress: (key: string) => void;
  cards: readonly IssueCard[];
  onShow: (card: IssueCard) => void;
  presses: TrainPresses;
}) {
  /* The panel's state lives here, under the line's key, so a read that lands while it is open keeps it open. */
  const [open, setOpen] = useState(false);
  /* A restart asked for from the driver box: the panel opens and confirms it, and focus goes back to the box's button. */
  const [pending, setPending] = useState<PendingAsk | null>(null);
  const panelId = useId();
  const lamp = train.lamp as Lamp;
  const style: CSSProperties | undefined = project?.color ? ({ '--hue': project.color } as CSSProperties) : undefined;
  const head = train.approved.find((r) => r.place === 1)?.key ?? null;
  const several = train.trunks.length > 1;

  return (
    <section
      className="hatch-trains-line"
      style={style}
      tabIndex={-1}
      data-train={train.project}
      aria-label={`${project?.name ?? train.project} merge train`}>
      <header className="hatch-trains-line-head">
        <Mark train={train} project={project} />
        <span className="hatch-trains-line-name">{project?.name ?? train.project}</span>
        <span className="hatch-trains-signal">
          <span className={`hatch-trains-lamp hatch-trains-lamp--${lamp}`} aria-hidden="true" />
          {lampWord(train.lamp)}
        </span>
        <div className="hatch-trains-next">
          <div className="hatch-trains-next-label">Next</div>
          <div className="hatch-trains-next-say">{train.next}</div>
        </div>
      </header>

      <div className="hatch-trains-track">
        {train.trunks.map((trunk) => (
          <TrunkRow key={trunk.repository} trunk={trunk} named={several} asOf={asOf} onClose={onClose} />
        ))}
        <DriverBox
          driver={train.driver}
          standing={lamp === 'standing'}
          headKey={head}
          project={project?.name ?? train.project}
          asOf={asOf}
          open={open}
          panelId={panelId}
          onToggle={() => setOpen((was) => !was)}
          onRestart={(opener) => {
            setOpen(true);
            setPending({ opener });
          }}
          chosen={chosenLine(train.election.chosen)}
          mayPress={train.election.press.may}
        />
        {open && (
          <TrainsDriverPanel
            id={panelId}
            train={train}
            tests={tests}
            readAt={asOf.getTime()}
            bounds={bounds}
            project={train.project}
            driverName={train.driver.name}
            presses={presses}
            pending={pending}
            onTaken={() => setPending(null)}
          />
        )}
        <p className="hatch-trains-counts">
          <strong>{train.approvedCount}</strong> approved, <strong>{train.reviewCount}</strong> in review
        </p>
        {!train.landsOnTrunk && (
          <section className="hatch-trains-section" aria-label="Approved">
            <h3 className="hatch-trains-section-head">
              <span>Approved</span>
              <span className="hatch-trains-section-count">{approvedHeading(train.approved.length)}</span>
            </h3>
            {train.approved.length > 0 && (
              <TicketRows rows={train.approved} onClose={onClose} openKey={openKey} onPress={onPress} cards={cards} onShow={onShow} asOf={asOf} />
            )}
          </section>
        )}
        {!train.landsOnTrunk && (train.parked?.length ?? 0) > 0 && (
          <section className="hatch-trains-section" aria-label="Parked">
            <h3 className="hatch-trains-section-head">
              <span>Parked</span>
              <span className="hatch-trains-section-count">{parkedHeading(train.parked!.length)}</span>
            </h3>
            <TicketRows rows={train.parked!} dashed onClose={onClose} openKey={openKey} onPress={onPress} cards={cards} onShow={onShow} asOf={asOf} />
          </section>
        )}
        {!train.landsOnTrunk && <p className="hatch-trains-gate">{gateWords(train.boards)}</p>}
        <section className="hatch-trains-section" aria-label="In review">
          <h3 className="hatch-trains-section-head">
            <span>In review</span>
            <span className="hatch-trains-section-count">{reviewHeading(train.review.length, train.landsOnTrunk)}</span>
          </h3>
          {train.review.length > 0 && (
            <TicketRows rows={train.review} dashed onClose={onClose} openKey={openKey} onPress={onPress} cards={cards} onShow={onShow} asOf={asOf} />
          )}
        </section>
      </div>
    </section>
  );
}

/** A list of tickets on a rail, in the order given. A priority label stands over each run of one priority; nothing is sorted. */
function TicketRows({
  rows,
  dashed = false,
  onClose,
  openKey,
  onPress,
  cards,
  onShow,
  asOf,
}: {
  rows: TrainRow[];
  dashed?: boolean;
  onClose: () => void;
  openKey: string | null;
  onPress: (key: string) => void;
  cards: readonly IssueCard[];
  onShow: (card: IssueCard) => void;
  asOf: Date;
}) {
  return (
    <ol className={`hatch-trains-rail${dashed ? ' hatch-trains-rail--review' : ''}`}>
      {rows.map((row, i) => (
        <TicketRow
          key={row.key}
          row={row}
          label={i === 0 || rows[i - 1].priority !== row.priority}
          onClose={onClose}
          open={openKey === row.key}
          onPress={onPress}
          cards={cards}
          onShow={onShow}
          asOf={asOf}
        />
      ))}
    </ol>
  );
}

function TicketRow({
  row,
  label,
  onClose,
  open,
  onPress,
  cards,
  onShow,
  asOf,
}: {
  row: TrainRow;
  label: boolean;
  onClose: () => void;
  open: boolean;
  onPress: (key: string) => void;
  cards: readonly IssueCard[];
  onShow: (card: IssueCard) => void;
  asOf: Date;
}) {
  const head = isHead(row);
  const spur = isSpur(row);
  const back = row.state === 'going-back';
  const pressable = row.why != null;
  const cls = ['hatch-trains-row', head && 'hatch-trains-row--head', spur && 'hatch-trains-row--spur', back && 'hatch-trains-row--back']
    .filter(Boolean)
    .join(' ');
  const panelId = trainsPanelId(row.key);
  return (
    <>
      {label && <li className="hatch-trains-priority">{priorityLabel(row.priority)}</li>}
      <li className={cls}>
        {pressable && (
          <button
            type="button"
            className="hatch-trains-press"
            aria-expanded={open}
            aria-controls={panelId}
            aria-label={`Why ${row.key} is where it is`}
            onClick={() => onPress(row.key)}
          />
        )}
        <div className="hatch-trains-row-main">
          {row.place !== null && <span className="hatch-trains-place">{row.place}</span>}
          <Link className="hatch-card-key hatch-trains-row-key" to={`/issues/${row.key}`} onClick={onClose}>
            {row.key}
          </Link>
          <PriorityMark priority={row.priority} />
          <span className="hatch-trains-row-title">{row.title}</span>
          {row.tags.map((tag) => (
            <TagChip key={tag} tag={tag} />
          ))}
        </div>
        <div className="hatch-trains-row-state">
          <StateChip state={row.state} />
          <span className="hatch-trains-sentence">{row.sentence}</span>
        </div>
        <ul className="hatch-trains-movers" aria-label="Moves it next">
          {row.next.map((mover, n) => {
            const m = moverChip(mover);
            return (
              <li key={`${mover.kind}-${n}`} className={`hatch-trains-mover${mover.kind === 'nobody' ? ' hatch-trains-mover--nobody' : ''}`}>
                <MoverRing kind={mover.kind} />
                {m.words}
              </li>
            );
          })}
        </ul>
      </li>
      {open && pressable && <WhyPanel key={`${row.key}-why`} panelId={panelId} row={row} asOf={asOf} cards={cards} onShow={onShow} onClose={onClose} />}
    </>
  );
}

/** The sibling `<li>` a pressed row opens under it, a stable node as long as the row stays open - a new
    read changes nothing about where it sits, so its scroll stays where it was (criterion 10). */
function WhyPanel({
  panelId,
  row,
  asOf,
  cards,
  onShow,
  onClose,
}: {
  panelId: string;
  row: TrainRow;
  asOf: Date;
  cards: readonly IssueCard[];
  onShow: (card: IssueCard) => void;
  onClose: () => void;
}) {
  const card = cardFor(row.key, cards);
  return (
    <li id={panelId} className="hatch-trains-panel">
      <TrainsPanel row={row} now={asOf} card={card} onShow={() => card && onShow(card)} onClose={onClose} />
    </li>
  );
}

function TrunkRow({ trunk, named, asOf, onClose }: { trunk: TrainTrunk; named: boolean; asOf: Date; onClose: () => void }) {
  const build = buildWord(trunk.build);
  const failing = trunk.failing.length > 0;
  return (
    <div className="hatch-trains-trunk">
      <div className="hatch-trains-trunk-main">
        {named && <span className="hatch-trains-repo">{trunk.repository}</span>}
        <span className="hatch-trains-trunk-name">{trunk.trunk}</span>
        <Badge tone={build.tone}>{build.words}</Badge>
        {trunk.sha && (
          <span className="hatch-trains-trunk-at">
            at <code className="hatch-trains-sha">{trunk.sha.slice(0, 7)}</code>
          </span>
        )}
        {failing && (
          <span className="hatch-trains-trunk-failing">
            {failingWords(trunk)}
            {trunk.fixKey && (
              <>
                .{' '}
                <Link className="hatch-card-key" to={`/issues/${trunk.fixKey}`} onClick={onClose}>
                  {trunk.fixKey}
                </Link>{' '}
                is fixing it.
              </>
            )}
          </span>
        )}
      </div>
      {trunk.arrival && (
        <div className="hatch-trains-arrival">
          Last in:{' '}
          <Link className="hatch-card-key" to={`/issues/${trunk.arrival.key}`} onClick={onClose}>
            {trunk.arrival.key}
          </Link>
          , {arrivalWords(trunk.arrival, asOf)}
        </div>
      )}
    </div>
  );
}

function DriverBox({
  driver,
  standing,
  headKey,
  project,
  asOf,
  open,
  panelId,
  onToggle,
  onRestart,
  chosen,
  mayPress,
}: {
  driver: TrainDriver;
  standing: boolean;
  headKey: string | null;
  project: string;
  asOf: Date;
  /** Whether the panel under the box is showing. */
  open: boolean;
  /** The panel's id, for `aria-controls`. */
  panelId: string;
  onToggle: () => void;
  /** Asks to restart the train: the press that was pressed, so focus can come back to it. */
  onRestart: (opener: HTMLElement) => void;
  /** Where the chosen runner is not driving: who, why, and who drives instead. */
  chosen: string | null;
  /** Whether the caller may press: the read's, never worked out here. Where not, Restart is greyed, and the panel says why. */
  mayPress: boolean;
}) {
  return (
    <div className={`hatch-trains-driver${standing ? ' hatch-trains-driver--standing' : ''}`}>
      <TrainGlyph className="hatch-trains-driver-glyph" />
      <div className="hatch-trains-driver-body">
        <div className="hatch-trains-driver-facts">
          <strong className="hatch-trains-driver-name">{driver.name === null ? `Nobody can drive ${project}` : `${driver.name} drives`}</strong>
          {driver.name !== null && (
            <>
              <span>{heardClause(driver, asOf)}</span>
              <span>{actClause(driver.lastAct, asOf)}</span>
            </>
          )}
          {driver.nextInLine && <span>next in line: {driver.nextInLine}</span>}
          {chosen && <span className="hatch-trains-driver-chosen">{chosen}</span>}
        </div>
        {standing && driver.lastWords && (
          <blockquote className="hatch-trains-driver-words">
            <span className="hatch-trains-driver-lead">{lastWordsLead(driver, headKey, asOf)}</span> {driver.lastWords.text}
          </blockquote>
        )}
      </div>
      <div className="hatch-trains-driver-presses">
        {standing && (
          <Button variant="primary" className="hatch-trains-driver-restart" disabled={!mayPress} onClick={(e) => onRestart(e.currentTarget)}>
            Restart the train
          </Button>
        )}
        <Button variant="secondary" className="hatch-trains-driver-press" aria-expanded={open} aria-controls={open ? panelId : undefined} onClick={onToggle}>
          Driver
        </Button>
      </div>
    </div>
  );
}
