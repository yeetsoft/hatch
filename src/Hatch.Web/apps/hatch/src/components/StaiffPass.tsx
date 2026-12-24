import { useEffect, useState } from 'react';
import { Link } from 'react-router-dom';
import { getStaiffPass } from '../api/client';
import { message } from '../lib/errors';
import {
  changeWords,
  costWords,
  didDetailWords,
  droppedLines,
  notebookDiff,
  notebookNotKeptWords,
  parseProposals,
  parseRead,
  parseSay,
  passRowWords,
  readingPassWords,
} from '../lib/staiff';
import { StaiffRow } from './StaiffRow';
import type { PartPassDetail, PartPassRow } from '../types';

/* Everything a pass wrote is drawn as React text children and nothing else: no
   markup, no markdown. A pass reads what strangers wrote, so what it says back
   can carry anything, and none of it does anything here. */

/** A ticket's key as a link, or nothing where there is none. */
/** A ticket's key links to it. What else a proposal is about (`project:AER`, `finding:12`, `runner:name:3`) has no page of its own, so it is text. */
const TICKET_KEY = /^[A-Za-z][A-Za-z0-9]*-[0-9]+$/;

function TicketLink({ ticket }: { ticket: string | null }) {
  if (!ticket) return null;
  if (!TICKET_KEY.test(ticket)) return <span>{ticket}</span>;
  return <Link to={`/issues/${ticket}`}>{ticket}</Link>;
}

/** A block of text kept as it came: line breaks stay, nothing is read as markup. */
function Words({ text }: { text: string }) {
  return <pre className="hatch-staiff-text">{text}</pre>;
}

function Said({ say }: { say: string | null }) {
  const lines = parseSay(say);
  if (say === null || say.trim() === '') return <p className="hatch-staiff-note">It said nothing.</p>;
  if (lines === null) return <Words text={say} />;
  if (lines.length === 0) return <p className="hatch-staiff-note">It said nothing.</p>;
  return (
    <ul className="hatch-staiff-lines">
      {lines.map((l, i) => (
        <li key={i}>
          <span className="hatch-staiff-line-text">{l.text}</span> <TicketLink ticket={l.ticket} />
        </li>
      ))}
    </ul>
  );
}

function Proposed({ proposals }: { proposals: string | null }) {
  const lines = parseProposals(proposals);
  if (proposals === null || proposals.trim() === '') return null;
  if (lines === null) return <Words text={proposals} />;
  if (lines.length === 0) return null;
  return (
    <ul className="hatch-staiff-lines">
      {lines.map((l, i) => (
        <li key={i}>
          <span className="hatch-staiff-kind">{l.kind}</span> <TicketLink ticket={l.ticket || null} />{' '}
          <span className="hatch-staiff-line-text">{l.reason}</span>
        </li>
      ))}
    </ul>
  );
}

/** What the pass proposed and the part dropped, with why, apart from what it proposed. Nothing where it dropped none. */
function Dropped({ why }: { why: string | null }) {
  const lines = droppedLines(why);
  if (lines.length === 0) return null;
  return (
    <>
      <h5 className="hatch-staiff-label">Dropped</h5>
      <ul className="hatch-staiff-lines">
        {lines.map((l, i) => (
          <li key={i}>{l}</li>
        ))}
      </ul>
    </>
  );
}

function Notebook({ detail }: { detail: PartPassDetail }) {
  const rows = notebookDiff(detail.notebookBefore, detail.notebookAfter);
  if (rows === null) return <p className="hatch-staiff-note">{notebookNotKeptWords()}</p>;
  if (rows.length === 0) return <p className="hatch-staiff-note">The notebook was empty.</p>;
  return (
    <ul className="hatch-staiff-lines">
      {rows.map((r) => (
        <li key={r.thread.id} className={`hatch-staiff-note-row hatch-staiff-note-row--${r.change}`}>
          {r.change !== 'same' && <span className="hatch-staiff-mark">{changeWords(r.change)}</span>}{' '}
          <span className="hatch-staiff-kind">{r.thread.subject}</span>{' '}
          <span className="hatch-staiff-line-text">
            Watching {r.thread.watching}. Expects {r.thread.expects}.
          </span>
          {r.before && (
            <span className="hatch-staiff-was">
              {' '}
              Was: watching {r.before.watching}, expecting {r.before.expects}.
            </span>
          )}
        </li>
      ))}
    </ul>
  );
}

/** What one pass was given, said and did, read once its row is opened. */
function PassBody({ row }: { row: PartPassRow }) {
  const [detail, setDetail] = useState<PartPassDetail | null>(null);
  const [error, setError] = useState<string | null>(null);

  // Again when the pass moves on: a glance that asks for a closer look is the same pass.
  useEffect(() => {
    let alive = true;
    getStaiffPass(row.id).then(
      (d) => {
        if (!alive) return;
        setDetail(d);
        setError(null);
      },
      (err) => {
        if (alive) setError(message(err));
      },
    );
    return () => {
      alive = false;
    };
  }, [row.id, row.stage, row.endedAt]);

  if (error && !detail) return <p className="text-danger">{error}</p>;
  if (!detail) return <p className="hatch-staiff-note">{readingPassWords()}</p>;

  return <StaiffPassDetail detail={detail} />;
}

/** A pass's detail, drawn: what it was given, said and did. Pure of any read, so a test can draw it. */
export function StaiffPassDetail({ detail }: { detail: PartPassDetail }) {
  return (
    <>
      <h4 className="hatch-staiff-label">Given</h4>
      <Words text={detail.glanceText} />
      {detail.lookText && <Words text={detail.lookText} />}

      <h4 className="hatch-staiff-label">Said</h4>
      <Said say={detail.say} />

      <h4 className="hatch-staiff-label">Did</h4>
      <p className="hatch-staiff-note">{didDetailWords(detail)}.</p>
      <Proposed proposals={detail.proposals} />
      <Dropped why={detail.pass.why} />
      {(parseRead(detail.read) ?? []).length > 0 && (
        <p className="hatch-staiff-note">
          Asked to read: {(parseRead(detail.read) ?? []).map((k, i) => (
            <span key={k}>
              {i > 0 && ', '}
              <TicketLink ticket={k} />
            </span>
          ))}
        </p>
      )}

      <h4 className="hatch-staiff-label">Cost</h4>
      <p className="hatch-staiff-note">
        {costWords(detail.pass)}
        {detail.pass.glanceModel ? `. Glance: ${detail.pass.glanceModel}` : ''}
        {detail.pass.lookModel ? `. Closer look: ${detail.pass.lookModel}` : ''}
      </p>

      <h4 className="hatch-staiff-label">Notebook</h4>
      <Notebook detail={detail} />

      {(detail.glanceAnswer || detail.lookAnswer) && (
        <>
          <h4 className="hatch-staiff-label">Its answers, as they came</h4>
          {detail.glanceAnswer && <Words text={detail.glanceAnswer} />}
          {detail.lookAnswer && <Words text={detail.lookAnswer} />}
        </>
      )}
    </>
  );
}

/** One pass: its row, and what it was given, said and did once opened. */
export function StaiffPass({ pass, now }: { pass: PartPassRow; now: Date }) {
  const words = passRowWords(pass, now);
  const failed = pass.outcome !== null && pass.outcome !== 'done';

  return (
    <StaiffRow
      head={
        <>
          <span className="hatch-staiff-title" title={new Date(pass.createdAt).toLocaleString()}>
            {words.when.charAt(0).toUpperCase() + words.when.slice(1)}: {words.woke}
          </span>
          <span className="hatch-staiff-meta">
            <span className={failed ? 'text-danger' : undefined}>{words.outcome}</span>
            {' · '}
            {words.cost}
            {' · '}
            {words.did}
          </span>
        </>
      }
    >
      <PassBody row={pass} />
    </StaiffRow>
  );
}
