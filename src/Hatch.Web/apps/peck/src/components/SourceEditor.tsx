import { useEffect, useId, useRef, useState } from 'react';
import type { SourceValue } from '../keep/changes';
import type { TodoFull } from '../keep/types';
import { useDraft } from '../lib/useDraft';
import { isWebLink, kindOf, SOURCE_KINDS, sourceOutcome, type SourcePatch } from '../lib/sourceEdit';
import { sourceLabel, sourceSentence } from './SourceMark';

export interface SourceViewProps {
  source: TodoFull['source'];
  quote: string;
  link: string;
  name: string;
  /** The sentence for a link that is not a web address, or null. */
  error: string | null;
  onKind: (kind: string | null) => void;
  onQuote: (text: string) => void;
  onQuoteBlur: () => void;
  onLink: (text: string) => void;
  onLinkCommit: () => void;
  onName: (text: string) => void;
  onNameBlur: () => void;
}

/** Where the ask came from, as drawn: the four kinds and None as a radio group, a name, the quote and the link as fields. Pure, given what `SourceEditor` holds. */
export function SourceView({ source, quote, link, name, error, onKind, onQuote, onQuoteBlur, onLink, onLinkCommit, onName, onNameBlur }: SourceViewProps) {
  const kind = kindOf(source);
  const nameId = useId();
  const quoteId = useId();
  const linkId = useId();
  const errorId = useId();
  const saved = source?.link?.trim() ?? '';
  const held = source?.name?.trim();

  return (
    <>
      <div role="radiogroup" aria-label="Where it came from" className="peck-kinds">
        {SOURCE_KINDS.map((one) => (
          <button key={one} type="button" role="radio" aria-checked={kind === one} className="peck-kind" onClick={() => onKind(one)}>
            {sourceLabel(one)}
          </button>
        ))}
        <button type="button" role="radio" aria-checked={kind === null} className="peck-kind" onClick={() => onKind(null)}>
          None
        </button>
      </div>

      {held && kind !== null && <p className="peck-source-sentence">{sourceSentence(kind, held)}</p>}

      <label className="peck-field-name" htmlFor={nameId}>
        Name of the meeting, channel or thread
      </label>
      <input
        id={nameId}
        className="peck-field-input"
        type="text"
        value={name}
        onChange={(event) => onName(event.target.value)}
        onBlur={onNameBlur}
      />

      <label className="peck-field-name" htmlFor={quoteId}>
        What was said
      </label>
      <textarea
        id={quoteId}
        className="peck-field-input peck-quote-input"
        rows={2}
        value={quote}
        onChange={(event) => onQuote(event.target.value)}
        onBlur={onQuoteBlur}
      />

      <label className="peck-field-name" htmlFor={linkId}>
        Link to where it was asked
      </label>
      <input
        id={linkId}
        className="peck-field-input"
        type="url"
        inputMode="url"
        autoComplete="off"
        autoCapitalize="none"
        spellCheck={false}
        enterKeyHint="done"
        aria-invalid={error ? true : undefined}
        aria-describedby={error ? errorId : undefined}
        value={link}
        onChange={(event) => onLink(event.target.value)}
        onBlur={onLinkCommit}
        onKeyDown={(event) => {
          if (event.key !== 'Enter') return;
          event.preventDefault();
          onLinkCommit();
        }}
      />
      {error && (
        <p id={errorId} role="alert" className="peck-field-error">
          {error}
        </p>
      )}
      {saved !== '' && isWebLink(saved) && (
        <p>
          <a href={saved} target="_blank" rel="noopener noreferrer">
            Open where it was asked
          </a>
        </p>
      )}
    </>
  );
}

/**
 * Where a todo's ask came from, changed where it stands. Hatch takes a source
 * whole, so each control sends all four parts, the ones it did not touch as they
 * stand (`lib/sourceEdit.ts`). The kind saves on a tap; the name, the quote and
 * the link on leaving them, and the link on Enter as well.
 */
export function SourceEditor({ source, onSave }: { source: TodoFull['source']; onSave: (to: SourceValue) => void }) {
  const [name, setName] = useDraft(source?.name ?? '');
  const [quote, setQuote] = useDraft(source?.quote ?? '');
  const [link, setLink] = useDraft(source?.link ?? '');
  const [error, setError] = useState<string | null>(null);

  // What the next change is made against. Leaving the quote and tapping a kind come a moment apart, before the page has drawn the first: the second must build on it, not on the source the page last drew.
  const latest = useRef(source);
  const drawn = JSON.stringify(source);
  useEffect(() => {
    latest.current = source;
    // Only a source that is different matters; the object itself is a fresh one each time it is read.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [drawn]);

  const change = (patch: SourcePatch) => {
    const outcome = sourceOutcome(latest.current, patch);
    if (outcome.kind === 'refused') {
      setError(outcome.sentence);
      return;
    }
    if (patch === null || patch.link !== undefined) setError(null);
    if (outcome.kind !== 'save') return;

    const { kind, quote: said, link: where, name: calledThis } = outcome.source;
    latest.current =
      kind === undefined ? null : { kind, quote: said?.trim() || null, link: where?.trim() || null, name: calledThis?.trim() || null };
    onSave(outcome.source);
  };

  return (
    <SourceView
      source={source}
      quote={quote}
      link={link}
      name={name}
      error={error}
      onKind={(kind) => {
        change(kind === null ? null : { kind });
        if (kind === null) {
          setName('');
          setQuote('');
          setLink('');
        }
      }}
      onName={setName}
      onNameBlur={() => change({ name })}
      onQuote={setQuote}
      onQuoteBlur={() => change({ quote })}
      onLink={(text) => {
        setLink(text);
        setError(null);
      }}
      onLinkCommit={() => change({ link })}
    />
  );
}
