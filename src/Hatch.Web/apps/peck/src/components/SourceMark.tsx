const LABELS: Record<string, string> = {
  meeting: 'From a meeting',
  slack: 'From Slack',
  email: 'From email',
};

const OTHER = 'From elsewhere';

/** The words for where an ask came from, the same ones the mark is named for a screen reader with. */
export const sourceLabel = (kind: string): string => LABELS[kind] ?? OTHER;

/**
 * The sentence a todo's page draws for where it came from. A name reads as
 * "From {name}", with Slack and email saying where the name is, so "From
 * Fernhill weekly" and "From #support on Slack" read the same way a person
 * would say them. With no name it is {@link sourceLabel}.
 */
export function sourceSentence(kind: string, name: string | null): string {
  const trimmed = name?.trim();
  if (!trimmed) return sourceLabel(kind);

  switch (kind) {
    case 'slack':
      return `From ${trimmed} on Slack`;
    case 'email':
      return `From ${trimmed} in email`;
    default:
      return `From ${trimmed}`;
  }
}

/** The shape for `kind`; unknown or blank reads as `other`, the same as the label does. */
function shapeFor(kind: string) {
  switch (kind) {
    case 'meeting':
      return <path d="M2.5 3.5h11v9h-11z M5 1.5v4 M11 1.5v4 M2.5 6.5h11" fill="none" stroke="currentColor" strokeWidth={1.4} strokeLinecap="round" strokeLinejoin="round" />;
    case 'slack':
      // A hash: never the speech bubble the comments mark draws, so the two are told apart at a glance.
      return <path d="M5.5 2v12 M10.5 2v12 M2 6h12 M2 10h12" fill="none" stroke="currentColor" strokeWidth={1.4} strokeLinecap="round" />;
    case 'email':
      return <path d="M2 4h12v8H2z M2.5 4.5l5.5 5 5.5-5" fill="none" stroke="currentColor" strokeWidth={1.4} strokeLinecap="round" strokeLinejoin="round" />;
    default:
      return <circle cx={8} cy={8} r={5.5} fill="none" stroke="currentColor" strokeWidth={1.4} />;
  }
}

/**
 * Where a todo's ask came from: a mark named for a screen reader, drawn
 * differently for a meeting, Slack, email or anywhere else. Decoration beside
 * the row's own text otherwise, so it carries its own name rather than lean on
 * a sibling.
 */
export function SourceMark({ kind, className }: { kind: string; className?: string }) {
  const label = sourceLabel(kind);

  return (
    <svg className={className} width={16} height={16} viewBox="0 0 16 16" role="img" aria-label={label} focusable="false">
      {shapeFor(kind)}
    </svg>
  );
}
