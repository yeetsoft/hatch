import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import type { ClashField } from '../keep/changes';
import { AskedByField } from './AskedByField';
import { ChoiceList } from './FieldSheet';
import { DueField } from './DueField';
import { openPicker } from '../lib/openPicker';
import { NeedsTicketField } from './NeedsTicketField';
import { NeedsYou } from './NeedsYou';
import { SourceView } from './SourceEditor';
import { TitleView } from './EditableTitle';
import { WhoDoesItField } from './WhoDoesItField';

const noop = () => {};

describe('<TitleView>', () => {
  const view = (state: Partial<Parameters<typeof TitleView>[0]['state']> = {}) =>
    renderToStaticMarkup(
      <TitleView
        title="Buy seed"
        state={{ editing: false, draft: 'Buy seed', error: null, ...state }}
        onOpen={noop}
        onType={noop}
        onEnter={noop}
        onBlur={noop}
        onEscape={noop}
      />,
    );

  it('is a button inside the heading, named for a screen reader as the title and what a tap does', () => {
    const markup = view();

    expect(markup).toMatch(/^<h1[^>]*><button[^>]*aria-label="Title: Buy seed\. Edit"[^>]*>Buy seed<\/button><\/h1>$/);
  });

  it('is a labelled textarea holding the draft while it is edited, with no button', () => {
    const markup = view({ editing: true, draft: 'Buy oats' });

    expect(markup).toContain('aria-label="Title"');
    expect(markup).toContain('>Buy oats</textarea>');
    expect(markup).not.toContain('<button');
  });

  it('says the sentence in an alert beside the field, and marks the field invalid', () => {
    const markup = view({ editing: true, draft: '', error: 'A todo needs a title.' });

    expect(markup).toContain('role="alert"');
    expect(markup).toContain('A todo needs a title.');
    expect(markup).toContain('aria-invalid="true"');
  });
});

describe('<ChoiceList>', () => {
  it('marks the one that holds now, and only that one', () => {
    const markup = renderToStaticMarkup(
      <ChoiceList
        choices={[
          { id: 'a', label: 'Ana', current: false },
          { id: 'b', label: 'Ben', current: true },
        ]}
        onChoose={noop}
      />,
    );

    expect(markup.match(/aria-current="true"/g)).toHaveLength(1);
    expect(markup).toMatch(/aria-current="true"[^>]*><span class="peck-choice-label">Ben/);
  });
});

describe('<AskedByField>', () => {
  it('names who asked on its button, so a screen reader says the field and the value', () => {
    const markup = renderToStaticMarkup(<AskedByField askedBy={{ name: 'Theo', personId: null }} askers={['Theo']} onSave={noop} />);

    expect(markup).toContain('aria-label="Asked by: Theo. Change"');
    expect(markup).toContain('aria-haspopup="dialog"');
  });

  it('says nobody said, where nobody did', () => {
    const markup = renderToStaticMarkup(<AskedByField askedBy={null} askers={[]} onSave={noop} />);

    expect(markup).toContain('aria-label="Asked by: nobody. Change"');
    expect(markup).toContain('Nobody said');
  });
});

describe('<WhoDoesItField>', () => {
  it('says You for the owner', () => {
    const markup = renderToStaticMarkup(
      <WhoDoesItField assignee={{ kind: 'person', id: 'p1', name: 'Mary' }} members={[]} ownerName="Mary" onSave={noop} />,
    );

    expect(markup).toContain('aria-label="Who does it: You. Change"');
    expect(markup).not.toContain('Take it back');
  });

  const members = [
    { personId: 'p1', name: 'Mary Peck', role: 'owner', agent: 'mary-agent' },
    { personId: 'p2', name: 'Sam', role: 'member' },
  ];
  const agent = { kind: 'key', id: 'k1', name: 'mary-agent' };

  it('says Your agent, and offers Take it back, while the reader’s own agent has the todo', () => {
    const markup = renderToStaticMarkup(<WhoDoesItField assignee={agent} members={members} ownerName="Mary Peck" onSave={noop} />);

    expect(markup).toContain('aria-label="Who does it: Your agent. Change"');
    expect(markup).toContain('>Take it back</button>');
  });

  it('names another member’s agent and offers no Take it back to the reader', () => {
    const markup = renderToStaticMarkup(<WhoDoesItField assignee={agent} members={members} ownerName="Sam" onSave={noop} />);

    expect(markup).toContain('aria-label="Who does it: Mary Peck’s agent. Change"');
    expect(markup).not.toContain('Take it back');
  });

  it("says Your agent has it where the owner's own agent has the todo", () => {
    const members = [{ personId: 'p1', name: 'Mary', role: 'owner', agent: 'Barn Helper', agentId: 'k1' }];
    const markup = renderToStaticMarkup(
      <WhoDoesItField assignee={{ kind: 'key', id: 'k1', name: 'Barn Helper' }} members={members} ownerName="Mary" onSave={noop} />,
    );

    expect(markup).toContain('aria-label="Who does it: Your agent has it. Change"');
  });
});

describe('<SourceView>', () => {
  const view = (over: Partial<Parameters<typeof SourceView>[0]> = {}) =>
    renderToStaticMarkup(
      <SourceView
        source={{ kind: 'slack', quote: 'Can you?', link: 'https://x.test/1', name: null }}
        quote="Can you?"
        link="https://x.test/1"
        name=""
        error={null}
        onKind={noop}
        onQuote={noop}
        onQuoteBlur={noop}
        onLink={noop}
        onLinkCommit={noop}
        onName={noop}
        onNameBlur={noop}
        {...over}
      />,
    );

  it('offers the four kinds and None as one radio group, and checks the one it has', () => {
    const markup = view();

    expect(markup).toContain('role="radiogroup"');
    expect(markup.match(/role="radio"/g)).toHaveLength(5);
    expect(markup.match(/aria-checked="true"/g)).toHaveLength(1);
    expect(markup).toMatch(/aria-checked="true"[^>]*>From Slack</);
  });

  it('checks None where there is no source', () => {
    expect(view({ source: null, quote: '', link: '' })).toMatch(/aria-checked="true"[^>]*>None</);
  });

  it('draws a kind Hatch does not know as elsewhere', () => {
    expect(view({ source: { kind: 'pigeon', quote: null, link: null, name: null } })).toMatch(/aria-checked="true"[^>]*>From elsewhere</);
  });

  it('has a labelled quote and a labelled link of type url', () => {
    const markup = view();

    expect(markup).toContain('What was said');
    expect(markup).toContain('Link to where it was asked');
    expect(markup).toContain('type="url"');
  });

  it('says a refused link in an alert and marks the link invalid', () => {
    const markup = view({ link: 'ftp://x', error: 'A link has to start with http:// or https://.' });

    expect(markup).toContain('role="alert"');
    expect(markup).toContain('aria-invalid="true"');
  });

  it('links only a saved web link', () => {
    expect(view()).toContain('href="https://x.test/1"');
    expect(view({ source: { kind: 'slack', quote: null, link: 'javascript:alert(1)', name: null } })).not.toContain('href="javascript:');
  });

  it('has a labelled name field', () => {
    expect(view()).toContain('Name of the meeting, channel or thread');
  });

  it('draws the sentence for a held name, and none for no name', () => {
    expect(view({ source: { kind: 'slack', quote: 'Can you?', link: null, name: '#support' } })).toContain('From #support on Slack');
    expect(view()).not.toContain('peck-source-sentence');
  });
});

describe('<DueField>', () => {
  const draw = (dueAt: string | null, overdue = false) => renderToStaticMarkup(<DueField dueAt={dueAt} overdue={overdue} onSave={noop} />);

  it('says there is no date and offers to pick one, with no Clear', () => {
    const markup = draw(null);

    expect(markup).toContain('aria-label="Due: No date. Pick a date"');
    expect(markup).not.toContain('Clear');
  });

  it('shows the date, and Clear, where there is one; the picker holds its day', () => {
    const markup = draw('2026-12-24T17:30:00+00:00');

    expect(markup).toContain('Change"');
    expect(markup).toContain('>Clear<');
    expect(markup).toContain('type="date"');
    expect(markup).toContain('value="2026-12-24"');
  });

  it('says overdue in words', () => {
    expect(draw('2020-01-01', true)).toContain('Overdue');
  });

  it('keeps the picker where a screen reader finds it, labelled, and out of the tab order', () => {
    expect(draw(null)).toMatch(/<input[^>]*aria-label="Due date"[^>]*tabindex="-1"/);
  });
});

describe('openPicker', () => {
  const field = (showPicker?: () => void) => ({ showPicker, focus: vi.fn(), click: vi.fn() }) as unknown as HTMLInputElement;

  it('asks the browser for its own picker', () => {
    const show = vi.fn();
    const input = field(show);

    openPicker(input);

    expect(show).toHaveBeenCalledOnce();
    expect(input.click).not.toHaveBeenCalled();
  });

  it('focuses and clicks the field where the browser has no showPicker', () => {
    const input = field(undefined);

    openPicker(input);

    expect(input.focus).toHaveBeenCalled();
    expect(input.click).toHaveBeenCalled();
  });

  it('does the same where showPicker throws', () => {
    const input = field(() => {
      throw new DOMException('not now', 'NotAllowedError');
    });

    openPicker(input);

    expect(input.click).toHaveBeenCalled();
  });
});

describe('<NeedsYou>', () => {
  const draw = (field: ClashField, waiting: ClashField[]) => renderToStaticMarkup(<NeedsYou field={field} needsYou={new Set(waiting)} names={['TODO-3']} />);

  it('says Needs you in words for a field with a clash waiting, as a button that opens the screen for it', () => {
    const markup = draw('dueAt', ['dueAt']);

    expect(markup).toContain('needs you');
    expect(markup).toContain('aria-label="Needs you: the due date. Open"');
    expect(markup).toContain('aria-haspopup="dialog"');
  });

  it('says nothing for a field with none, though another has', () => {
    expect(draw('title', ['dueAt'])).toBe('');
  });
});

describe('<NeedsTicketField>', () => {
  const draw = (needsTicket: boolean) => renderToStaticMarkup(<NeedsTicketField needsTicket={needsTicket} onSave={noop} />);

  it('says No, unpressed, and offers to change it', () => {
    const markup = draw(false);

    expect(markup).toContain('aria-pressed="false"');
    expect(markup).toContain('aria-label="Needs a ticket: no. Change"');
    expect(markup).toContain('>No<');
  });

  it('says Yes, pressed, where the todo needs one', () => {
    const markup = draw(true);

    expect(markup).toContain('aria-pressed="true"');
    expect(markup).toContain('aria-label="Needs a ticket: yes. Change"');
    expect(markup).toContain('>Yes<');
  });

  it('sends the opposite of what is shown, once per tap, never the value already held', () => {
    for (const shown of [false, true]) {
      const onSave = vi.fn();
      const button = NeedsTicketField({ needsTicket: shown, onSave });

      button.props.onClick();

      expect(onSave).toHaveBeenCalledTimes(1);
      expect(onSave).toHaveBeenCalledWith(!shown);
    }
  });
});
