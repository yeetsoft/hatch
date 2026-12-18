/** Where a project's feed stands - the verdict's own sentence, drawn muted under the feed. Nothing where there is none. */
export function ProjectFeedStanding({ sentence }: { sentence: string | null }) {
  return sentence ? <p className="hatch-section-hint text-muted">{sentence}</p> : null;
}
