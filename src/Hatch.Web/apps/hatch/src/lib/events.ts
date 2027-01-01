import { categoryWord } from './category';
import { titleLevelStep, titleLevelWord } from './titleLevel';
import { overrideLine } from './wipOverride';
import type { IssueEvent } from '../types';

/**
 * One line saying what an event did. Long values are cut rather than wrapped -
 * a description edit carries both whole texts in its payload, and the trail is
 * a list of what happened, not a diff viewer.
 *
 * In `lib/` rather than on the issue page, so it can be tested with no DOM -
 * the web test run has neither, and any decision that grows lives here.
 */
export function describe(event: IssueEvent): string {
  const { from, to } = event.payload ?? {};

  /* A delivery names the runner it was handed to and nothing it changed from. */
  if (event.kind === 'message_delivered') return to === undefined ? '' : `to ${short(to)}`;

  /* A release that carried the failure the increment ended on: { failure,
     failureWhy }. The words naming the runner and the kind are drawn by
     releaseFailureWords beside the link to the runner, which needs JSX; this is
     what follows them, what the tool said. */
  if (event.kind === 'claim_released' && typeof event.payload?.failure === 'string') {
    const why = event.payload.failureWhy;
    return typeof why === 'string' && why !== '' ? `the tool said: ${why}` : '';
  }

  /* The hop: a move the loop made itself, with nobody reading the ticket
     first - see docs/hatch.md, "The hop". Six kinds now carry it: express,
     a child its parent pulled (HA-149's `pulled`, never rendered before this -
     a pre-existing gap this closes rather than opens), an epic entering the
     WIP section, a story or bug carried under a running epic, a childless
     issue whose brief is over its playbook's BriefLimit sent back a column
     (HA-394's `sendback`, carrying the brief's length and the limit it
     crossed), and an approve or close hop carried by a pre-approval
     (WorkController's `HopKinds.Approve`/`.Close`, both writing the same
     `preapproved` flag), and a close the project's own setting made, with no
     pre-approval behind it (`approved: 'setting'`), and a declared childless
     ticket the project's no-code setting closed (`approved: 'nocode'`). Beside them, and not a hop:
     a pass WorkController's `VerdictWork` lands in the merge column, because
     the project has *A passing check approves the merge* on, carries
     `approved: 'check'` - a person never reads the ticket before it moves -
     but is rendered here too, as another variant of the plain from/to line.
     Rendered before the ordinary from/to line, which it is a variant of. */
  if (event.kind === 'status_changed' && event.payload?.express === true) {
    return `${short(from)} → ${short(to)}, express`;
  }
  if (event.kind === 'status_changed' && event.payload?.pulled === true) {
    return `${short(from)} → ${short(to)}, parent pulled`;
  }
  if (event.kind === 'status_changed' && event.payload?.epic === true) {
    return `${short(from)} → ${short(to)}, epic`;
  }
  if (event.kind === 'status_changed' && typeof event.payload?.under === 'string') {
    return `${short(from)} → ${short(to)}, under ${short(event.payload.under)}`;
  }
  if (event.kind === 'status_changed' && event.payload?.sendback === true) {
    const { length, limit } = event.payload;
    return typeof length === 'number' && typeof limit === 'number'
      ? `${short(from)} → ${short(to)}, sent back - brief is ${length} characters, limit ${limit}`
      : `${short(from)} → ${short(to)}, sent back`;
  }
  if (event.kind === 'status_changed' && event.payload?.preapproved === true) {
    return `${short(from)} → ${short(to)}, pre-approved`;
  }
  if (event.kind === 'status_changed' && event.payload?.approved === 'setting') {
    return `${short(from)} → ${short(to)}, closed by the project's setting`;
  }
  if (event.kind === 'status_changed' && event.payload?.approved === 'nocode') {
    return `${short(from)} → ${short(to)}, closed by the project's no-code setting`;
  }
  if (event.kind === 'status_changed' && event.payload?.approved === 'check') {
    return `${short(from)} → ${short(to)}, approved by a passing check`;
  }

  /* express_changed is retired - HA-538 renamed its controller - but old rows
     still carry the boolean pair it used to write. expressFact's own words. */
  if (event.kind === 'express_changed') {
    return `${from ? 'Express' : 'Not express'} → ${to ? 'Express' : 'Not express'}`;
  }

  /* A created row from before HA-469 named an express parent by key rather
     than carrying from/to at all. */
  if (event.kind === 'created' && typeof event.payload?.expressFrom === 'string') {
    return `express, inherited from ${short(event.payload.expressFrom)}`;
  }

  /* A mark set on an owner's agent allowance - pre_approval_changed and design_changed carry
     { from, to, member, via: 'allowance', key }: whose allowance, and the key that spent it. */
  if (event.payload?.via === 'allowance') {
    const { member, key } = event.payload;
    return `${short(from)} → ${short(to)}, on ${short(member)}'s allowance, by ${short(key)}`;
  }

  /* An override carries { limit, load, to } - no `from` - so it falls through
     to here unless it is read first. */
  if (event.kind === 'wip_overridden') return overrideLine(event.payload) ?? '';

  /* A human note changed: { from, to }, each a { do, minutes, with } or null. Without a line of its own it prints
     [object Object]. */
  if (event.kind === 'human_note_changed') return `${noteWords(from)} → ${noteWords(to)}`;

  /* An epic's own ceiling on how many stories run at once - see
     EfHatchIssue.WipLimit. An unset side reads as "no limit", the same way
     IssueCommands.ShowAsync prints it. */
  if (event.kind === 'wip_limit_changed') {
    const fromLimit = typeof from === 'number' ? from : 'no limit';
    const toLimit = typeof to === 'number' ? to : 'no limit';
    return `stories at once: ${fromLimit} → ${toLimit}`;
  }

  /* A takeover of a lease that lapsed rather than was let go: { from, heardAt },
     no `to` - the holder that stopped answering, and when it was last heard
     from. The claim_taken row right after it says who holds it now. */
  if (event.kind === 'claim_lapsed') {
    const heardAt = event.payload?.heardAt;
    return `${short(from)} stopped answering, last heard from ${short(heardAt)}`;
  }

  /* project_changed carries { from, to } on every issue the move touched,
     plus { descendants } on the root - a count of how many others moved
     with it. No descendants, or zero, falls through to the generic line. */
  if (event.kind === 'project_changed' && typeof event.payload?.descendants === 'number' && event.payload.descendants > 0) {
    return `${short(from)} → ${short(to)}, ${event.payload.descendants} more moved with it`;
  }

  /* stalled carries { why } - no from/to - so it falls through to the blank
     line below unless it is read first. held/resumed carry { from, to } as
     booleans, which the generic line would draw as "false → true": technically
     not wrong, just not a sentence worth reading next to a badge that already
     says "held". */
  if (event.kind === 'stalled') return typeof event.payload?.why === 'string' ? event.payload.why : '';
  if (event.kind === 'held' || event.kind === 'resumed') return '';

  /* A person's mark to split a ticket (split_asked { questionId }), its end by itself or by their hand
     (split_unasked { reason }), and a session declining it (split_declined - the reason is the comment beside it). */
  if (event.kind === 'split_asked') {
    return typeof event.payload?.questionId === 'number' ? `asked for a split, on question ${event.payload.questionId}` : 'asked for a split';
  }
  if (event.kind === 'split_unasked') {
    const words: Record<string, string> = {
      withdrawn: 'taken back',
      split: 'the ticket was split',
      answered: 'the question was answered',
      child: 'the ticket gained a ticket under it',
      finished: 'the ticket was finished',
      deferred: 'the ticket was set aside',
      parked: 'the ticket was parked',
    };
    const reason = event.payload?.reason;
    return typeof reason === 'string' ? `the request to split ended: ${words[reason] ?? reason}` : 'the request to split ended';
  }
  if (event.kind === 'split_declined') return 'declined to split';

  /* stall_declined carries { why, because } - the board left a runner's stall
     mark off because the session spent nothing (see docs/hatch.md, "The stall
     mark"). The runner's own sentence follows when it sent one. */
  if (event.kind === 'stall_declined') {
    const why = typeof event.payload?.why === 'string' ? event.payload.why : '';
    const lead = 'No stall mark: the session spent nothing';
    return why === '' ? lead : `${lead} (the runner said: ${short(why)})`;
  }

  /* ordered carries { runner, by } - no from/to - a person's own order from
     the Runners page, placed on the issue it names. */
  if (event.kind === 'ordered') {
    const { runner, by } = event.payload ?? {};
    return typeof runner === 'string' && typeof by === 'string' ? `ordered ${runner} to work, by ${by}` : '';
  }

  /* A capability event names the row it touched, by position and words. An add
     and a removal carry { id, position, statement }; an edit carries whole
     { statement, howToTell, name } values each side; a name alone carries the name each side; a reorder carries the ids in
     the old and the new order - no words, so it says how many moved. */
  if (event.kind === 'capability_added' || event.kind === 'capability_removed') {
    const { position, statement } = event.payload ?? {};
    const verb = event.kind === 'capability_added' ? 'added as' : 'removed from';
    return typeof position === 'number' ? `${verb} #${position}: ${short(statement)}` : '';
  }
  if (event.kind === 'capability_edited') {
    const { position } = event.payload ?? {};
    const was = from as { statement?: unknown; howToTell?: unknown; name?: unknown } | undefined;
    const now = to as { statement?: unknown; howToTell?: unknown; name?: unknown } | undefined;
    if (typeof position !== 'number' || was === undefined || now === undefined) return '';
    /* An event written before a capability had a name carries none on either side. */
    const changed = [
      was.statement !== now.statement ? 'statement' : null,
      was.howToTell !== now.howToTell ? 'how to tell' : null,
      (was.name ?? null) !== (now.name ?? null) ? 'name' : null,
    ]
      .filter((x) => x !== null)
      .join(' and ');
    return `#${position}: ${changed} changed, now ${short(now.statement)}`;
  }
  /* A name alone carries { id, position, from, to }, each side the name or null. */
  if (event.kind === 'capability_named') {
    const { position } = event.payload ?? {};
    if (typeof position !== 'number') return '';
    return to === null || to === undefined ? `#${position}: name cleared` : `#${position}: named ${JSON.stringify(String(to))}`;
  }
  if (event.kind === 'capability_moved') {
    const before = Array.isArray(from) ? from : [];
    const after = Array.isArray(to) ? to : [];
    const moved = after.filter((id, i) => before[i] !== id).length;
    return `${moved} of ${after.length} capabilities moved`;
  }

  /* A capability verdict carries { id, position, verdict, sha, author }. */
  if (event.kind === 'capability_judged') {
    const { position, verdict, sha } = event.payload ?? {};
    if (typeof position !== 'number' || typeof verdict !== 'string' || typeof sha !== 'string') return '';
    return `#${position} judged ${verdict} at ${sha.slice(0, 7)}`;
  }

  /* An outcome on this epic, from a change to the ambition above it. Carries
     { ambition, changeEventId, outcome, why } - no from/to. */
  if (event.kind === 'change_outcome_recorded') {
    const { ambition, outcome, why } = event.payload ?? {};
    const words: Record<string, string> = {
      carries_on: 'carries on',
      not_touched: 'not touched',
      serves_nothing: 'serves nothing',
    };
    if (typeof ambition !== 'string' || typeof outcome !== 'string' || words[outcome] === undefined) return '';
    return `change to ${short(ambition)}: ${words[outcome]} - ${short(why)}`;
  }

  /* A person's decision on this epic's outcome. Carries
     { ambition, changeEventId, decision } - no from/to. */
  if (event.kind === 'change_decided') {
    const { ambition, decision } = event.payload ?? {};
    const words: Record<string, string> = { shelve: 'shelved', keep: 'kept running' };
    if (typeof ambition !== 'string' || typeof decision !== 'string' || words[decision] === undefined) return '';
    return `change to ${short(ambition)}: ${words[decision]}`;
  }

  /* A serves change carries the capability ids each side. Either side may be
     empty, which the generic arrow would draw as a bare blank. */
  if (event.kind === 'serves_changed') {
    const before = Array.isArray(from) ? from.length : 0;
    const after = Array.isArray(to) ? to.length : 0;
    return `serves ${after} ${after === 1 ? 'capability' : 'capabilities'}, was ${before}`;
  }

  /* A title-level change carries { from, to }, each the level's name. Said as
     the two words and what the new level allows, so the row reads as a
     sentence rather than as `tidy → locked`. */
  if (event.kind === 'title_level_changed') {
    if (from === undefined && to === undefined) return '';
    const next = titleLevelStep(typeof to === 'string' ? to : null);
    const allows = typeof to === 'string' && next.name === to ? `: ${next.allows.replace(/^A session /, 'a session ').replace(/\.$/, '')}` : '';
    return `${titleLevelWord(from)} → ${titleLevelWord(to)}${allows}`;
  }

  /* A category change carries { from, to }, each the category's name. Said as
     the two words, `None → Bug`. */
  if (event.kind === 'category_changed') {
    if (from === undefined && to === undefined) return '';
    return `${categoryWord(from)} → ${categoryWord(to)}`;
  }

  /* The upgrade that split old tickets carries { from, to }, each side the pair
     { description, specification }. Said in words, since an arrow between two
     texts would say nothing a person could read: what became the
     Specification, and what came back as the description. */
  if (event.kind === 'texts_split') {
    const side = (value: unknown): { description: string; specification: string } | null => {
      if (typeof value !== 'object' || value === null) return null;
      const { description, specification } = value as Record<string, unknown>;
      return {
        description: typeof description === 'string' ? description : '',
        specification: typeof specification === 'string' ? specification : '',
      };
    };
    const before = side(from);
    const after = side(to);
    if (before === null || after === null) return '';
    const heldBefore = before.specification.trim() !== '';
    const cameBack = after.description.trim() !== '';
    if (!heldBefore && cameBack) return "the session's description became the Specification, and the person's last description came back";
    if (heldBefore && cameBack) return "the person's last description came back, and the Specification it held was kept";
    if (!heldBefore) return "the session's description became the Specification, and no person's description was found";
    return "the Specification it held was kept, and no person's description was found";
  }

  /* A board upgraded before HA-2972 had already split this ticket's texts
     while part of its history was written under "operator" (HA-2973). Said
     in words for the same reason texts_split is: an arrow between two texts
     would say nothing a person could read. */
  if (event.kind === 'texts_put_back') {
    return 'both texts were put back as they stood before the split, since part of the history was written under "operator"';
  }

  /* A todo asked for again: { askedBy: { name, personId } | null, meeting: string | null }.
     Said as "by Dana in Fernhill weekly", either half alone, or nothing where the ask
     named neither. It has no from and to, so it never reaches the arrow below. */
  if (event.kind === 'repeat_asked') {
    const askedBy = event.payload?.askedBy;
    const name =
      typeof askedBy === 'object' && askedBy !== null && typeof (askedBy as { name?: unknown }).name === 'string'
        ? (askedBy as { name: string }).name.trim()
        : '';
    const meeting = typeof event.payload?.meeting === 'string' ? event.payload.meeting.trim() : '';
    return [name !== '' ? `by ${name}` : '', meeting !== '' ? `in ${meeting}` : ''].filter((part) => part !== '').join(' ');
  }

  /* A runner omitted from the ticket, or the reason for it rewritten:
     { runner, reason, from }, where `from` is the reason it replaced and not a
     column, so it must not reach the arrow below. A runner omitting itself is a
     recusal. The reason is said whole: once a move has ended the recusal, this
     row is the only place on the page that still holds it, so it never goes
     through `short`. */
  if (event.kind === 'runner_omitted') {
    const runner = typeof event.payload?.runner === 'string' ? event.payload.runner : 'a runner';
    const reason = typeof event.payload?.reason === 'string' ? event.payload.reason.trim() : '';
    const own = event.actor === runner;
    const said = own ? `${runner} recused itself` : `${runner} omitted`;
    return reason !== '' ? `${said}: ${reason}` : said;
  }

  /* An omission lifted: { runner, moved? }. `moved` is the column the ticket
     moved into, present only where the move ended the runner's own recusal. */
  if (event.kind === 'runner_omission_lifted') {
    const runner = typeof event.payload?.runner === 'string' ? event.payload.runner : 'a runner';
    const moved = event.payload?.moved;
    return typeof moved === 'string' && moved !== ''
      ? `${runner}'s recusal ended when the ticket moved to ${moved}`
      : `${runner}'s omission lifted`;
  }

  /* A pick changed: { model?: { from, to }, effort?: { from, to } }, only the
     halves that changed, so there is no from and to for the arrow below. */
  if (event.kind === 'planning_pick_changed' || event.kind === 'coding_pick_changed') {
    return (['model', 'effort'] as const)
      .flatMap((half) => {
        const change = event.payload?.[half] as { from?: unknown; to?: unknown } | null | undefined;
        return change ? [`${half} ${short(change.from)} → ${short(change.to)}`] : [];
      })
      .join(', ');
  }

  /* A question's level changed. Where the board settled it, the payload names the option it went
     ahead on, said whole, and whether the recommendation needed a person. */
  if (event.kind === 'question_level_changed' && typeof event.payload?.option === 'string') {
    const needed = event.payload.needsPerson === true ? ': the recommendation needed a person' : '';
    return `${short(from)} → ${short(to)}, went ahead on ${event.payload.option}${needed}`;
  }

  if (from === undefined && to === undefined) return '';
  return `${short(from)} → ${short(to)}`;
}

/** A human note as one phrase, for the history: its sentence, its minutes and what it is done with, or none. */
function noteWords(note: unknown): string {
  if (note === null || typeof note !== 'object') return 'none';
  const { do: doing, minutes, with: withWords } = note as { do?: unknown; minutes?: unknown; with?: unknown };
  const parts = [
    typeof doing === 'string' && doing !== '' ? short(doing) : null,
    typeof minutes === 'number' ? `${minutes} min` : null,
    typeof withWords === 'string' && withWords !== '' ? `with ${short(withWords)}` : null,
  ].filter((part): part is string => part !== null);
  return parts.length === 0 ? 'none' : parts.join(', ');
}

export function short(value: unknown): string {
  if (value === null || value === undefined) return 'none';
  const text = String(value);
  return text.length > 60 ? `${text.slice(0, 60)}…` : text;
}

/** The badge on a history row: the kind's own name with its underscores as
    spaces, except where that would read as a sentence about nothing - a title
    level change is badged `title level`, since the row says what changed. */
export function kindBadge(kind: string): string {
  if (kind === 'title_level_changed') return 'title level';
  if (kind === 'category_changed') return 'category';
  return kind.replaceAll('_', ' ');
}
