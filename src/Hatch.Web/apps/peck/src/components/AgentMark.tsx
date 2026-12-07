/**
 * The mark of a person's agent: a four-point spark in a ring, drawn in the text colour so it follows light and
 * dark. Decoration only: the words "Your agent" sit beside it wherever it is shown, so it is hidden from
 * screen readers and is never the only thing that names the agent.
 */
export function AgentMark({ className = 'peck-agent-mark' }: { className?: string }) {
  return (
    <svg className={className} viewBox="0 0 24 24" width="24" height="24" aria-hidden="true" focusable="false">
      <circle cx="12" cy="12" r="10.25" fill="none" stroke="currentColor" strokeWidth="1.5" />
      <path d="M12 5.5c.6 3.6 1.9 4.9 5.5 6.5-3.6 1.6-4.9 2.9-5.5 6.5-.6-3.6-1.9-4.9-5.5-6.5 3.6-1.6 4.9-2.9 5.5-6.5z" fill="currentColor" />
    </svg>
  );
}
