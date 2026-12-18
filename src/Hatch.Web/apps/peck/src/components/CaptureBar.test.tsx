import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import { CAPTURE_SOURCE } from '../lib/captureLine';
import type { ChangeInput } from '../keep/changes';
import type { Reading } from '../lib/readLine';
import { CaptureView, LEGEND, queueCapture } from './CaptureBar';

const draw = (text: string, error: string | null = null) =>
  renderToStaticMarkup(<CaptureView text={text} error={error} onType={() => {}} onSubmit={() => {}} />);

describe('<CaptureView>', () => {
  it('is a form of one text input, never a textarea, and a submit button', () => {
    const markup = draw('');

    expect(markup).toContain('<form class="peck-capture-bar"');
    expect(markup).toContain('type="text"');
    expect(markup).not.toContain('<textarea');
    expect(markup).toContain('type="submit"');
  });

  it('has a placeholder and a name for the field and the button', () => {
    const markup = draw('');

    expect(markup).toContain('placeholder="Add a todo"');
    expect(markup).toContain('aria-label="Add a todo"');
    expect(markup).toContain('aria-label="Add"');
  });

  it('shows what was typed, left as typed', () => {
    expect(draw('  Buy seed  ')).toContain('value="  Buy seed  "');
  });

  it('says nothing of an error where there is none', () => {
    const markup = draw('Buy seed');

    expect(markup).not.toContain('role="alert"');
    expect(markup).not.toContain('aria-invalid');
  });

  it('puts a refused line’s sentence in an alert under the field, and ties it to the field', () => {
    const markup = draw('x', 'Too long.');

    expect(markup).toContain('role="alert"');
    expect(markup).toContain('>Too long.<');
    expect(markup).toContain('aria-invalid="true"');
    expect(markup).toMatch(/aria-describedby="([^"]+)"[\s\S]*<p id="\1"/);
    expect(markup.indexOf('peck-capture-row')).toBeLessThan(markup.indexOf('role="alert"'));
  });
});

describe('a todo made from the bar', () => {
  it('has the source kind other; meeting mode sets meeting instead', () => {
    expect(CAPTURE_SOURCE).toEqual({ kind: 'other' });
  });
});

describe('the names offered under the bar', () => {
  const drawWith = (suggestions?: string[]) =>
    renderToStaticMarkup(<CaptureView text="@" error={null} onType={() => {}} onSubmit={() => {}} suggestions={suggestions} onPick={() => {}} />);

  it('draws each name as a button with its avatar, in the order given, above the line', () => {
    const markup = drawWith(['Mary Hale', 'Theo']);

    expect(markup.indexOf('Mary Hale')).toBeLessThan(markup.indexOf('Theo'));
    expect(markup.match(/<button type="button" class="peck-capture-name"/g)).toHaveLength(2);
    expect(markup.match(/class="peck-avatar peck-avatar--small"/g)).toHaveLength(2);
    expect(markup).toContain('>M</span>');
    expect(markup.indexOf('peck-capture-names')).toBeLessThan(markup.indexOf('peck-capture-row'));
  });

  it.each([undefined, []])('draws nothing without names (%j)', (suggestions) => {
    expect(drawWith(suggestions)).not.toContain('peck-capture-names');
  });
});

const reading = (overrides: Partial<Reading> = {}): Reading => ({ title: 'Buy seed', today: false, needsTicket: false, ...overrides });
const drawRead = (read: Reading, focused = false) =>
  renderToStaticMarkup(<CaptureView text="x" error={null} onType={() => {}} onSubmit={() => {}} read={read} now={new Date(2026, 11, 6)} focused={focused} />);

describe('the chips under the bar', () => {
  it('draw nothing for a line that sets nothing', () => {
    expect(drawRead(reading())).not.toContain('peck-capture-chips');
    expect(draw('x')).not.toContain('peck-capture-chips');
  });

  it('draw one chip for each field the line sets, under the field', () => {
    const markup = drawRead(
      reading({
        askedBy: { name: 'Dana Smith', personId: 'u-dana' },
        assignee: { personId: 'u-sam', name: 'Sam' },
        today: true,
        needsTicket: true,
        dueAt: '2026-12-11',
      }),
    );

    expect(markup.match(/<li class="peck-chip peck-capture-chip"/g)).toHaveLength(5);
    expect(markup.indexOf('peck-capture-row')).toBeLessThan(markup.indexOf('peck-capture-chips'));
    expect(markup).toContain('>Dana Smith</span>');
    expect(markup).toContain('>D</span>');
    expect(markup).toContain('>Sam</span>');
    expect(markup).toContain('>!</span>today');
    expect(markup).toContain('>#</span>ticket');
    expect(markup).toContain('>^</span>Fri');
  });

  it('draw only the chips the line sets', () => {
    const markup = drawRead(reading({ needsTicket: true }));

    expect(markup.match(/peck-capture-chip"/g)).toHaveLength(1);
    expect(markup).not.toContain('>!<');
  });
});

describe('the legend of the marks', () => {
  it('is drawn above the field while it has focus, and not without', () => {
    const markup = drawRead(reading(), true);

    expect(markup.indexOf('peck-capture-legend')).toBeLessThan(markup.indexOf('peck-capture-row'));
    expect(markup.replace(/<[^>]+>/g, '')).toContain('@ who asked → who does it ! today # ticket ^ due');
    expect(drawRead(reading(), false)).not.toContain('peck-capture-legend');
  });

  it('says each of the marks', () => {
    expect(LEGEND).toEqual([
      ['@', 'who asked'],
      ['→', 'who does it'],
      ['!', 'today'],
      ['#', 'ticket'],
      ['^', 'due'],
    ]);
  });

  it('is below the names offered', () => {
    const markup = renderToStaticMarkup(<CaptureView text="@" error={null} onType={() => {}} onSubmit={() => {}} suggestions={['Theo']} focused />);

    expect(markup.indexOf('peck-capture-names')).toBeLessThan(markup.indexOf('peck-capture-legend'));
  });
});

describe('queueCapture', () => {
  const fields = { title: 'Buy seed', source: { kind: 'other' } };
  const full = { key: 'FERN', todayAfterKey: 'AAA-1', open: [{ key: 'AAA-1', inInbox: false }, { key: 'AAA-2', inInbox: false }], closed: [] };

  const queue = () => {
    const sent: ChangeInput[] = [];
    return {
      sent,
      change: vi.fn(async (input: ChangeInput) => {
        sent.push(input);
        return { id: `id-${sent.length}`, ...input };
      }),
      shownList: vi.fn(async () => ({ full })),
    };
  };
  const run = (q: ReturnType<typeof queue>, placeToday: boolean) =>
    // The fakes carry only what the code under test reads.
    queueCapture(q as unknown as Parameters<typeof queueCapture>[0], 'FERN', { fields, placeToday });

  it('queues one make where there is no !', async () => {
    const q = queue();
    await run(q, false);

    expect(q.sent).toEqual([{ kind: 'make', list: 'FERN', fields }]);
    expect(q.shownList).not.toHaveBeenCalled();
  });

  it('queues the make, a place and a today, in that order, with !', async () => {
    const q = queue();
    await run(q, true);

    expect(q.sent).toEqual([
      { kind: 'make', list: 'FERN', fields },
      { kind: 'place', todo: 'id-1', above: ['AAA-1'], below: ['AAA-2'] },
      { kind: 'today', list: 'FERN', after: 'id-1' },
    ]);
  });

  it('places by the key when the sender has already settled the make and renamed its id', async () => {
    const q = queue();
    const settled = { key: 'FERN', todayAfterKey: 'AAA-1', open: [{ key: 'AAA-1', inInbox: false }, { key: 'AAA-2', inInbox: false }, { key: 'FERN-7', inInbox: true }], closed: [] };
    q.shownList.mockResolvedValue({ full: settled, madeKeys: { 'id-1': 'FERN-7' } } as never);
    // The queue refuses what it can no longer find: the id has gone from the list.
    q.change.mockImplementation(async (input: ChangeInput) => {
      if (input.kind !== 'make' && JSON.stringify(input).includes('"id-1"')) throw new Error('The phone holds no todo id-1.');
      q.sent.push(input);
      return { id: `id-${q.sent.length}`, ...input };
    });

    await run(q, true);

    expect(q.sent).toEqual([
      { kind: 'make', list: 'FERN', fields },
      { kind: 'place', todo: 'FERN-7', above: ['AAA-1'], below: ['AAA-2'] },
      { kind: 'today', list: 'FERN', after: 'FERN-7' },
    ]);
  });

  it('warns, and still resolves, when the placing fails', async () => {
    const q = queue();
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {});
    q.shownList.mockRejectedValueOnce(new Error('gone'));

    await expect(run(q, true)).resolves.toBeUndefined();
    expect(warn).toHaveBeenCalledWith(expect.stringContaining('placing'), expect.objectContaining({ message: 'gone' }));
    warn.mockRestore();
  });

  it('warns, and still resolves, when the phone does not hold the list', async () => {
    const q = queue();
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {});
    q.shownList.mockResolvedValueOnce(undefined as never);

    await expect(run(q, true)).resolves.toBeUndefined();
    expect(warn).toHaveBeenCalledWith(expect.stringContaining('does not hold its list'));
    expect(q.sent).toHaveLength(1);
    warn.mockRestore();
  });

  it('leaves the todo made when the placing fails', async () => {
    const q = queue();
    q.shownList.mockRejectedValueOnce(new Error('gone'));

    await expect(run(q, true)).resolves.toBeUndefined();
    expect(q.sent).toHaveLength(1);
  });

  it('rejects where the make is not kept, so the line can go back', async () => {
    const q = queue();
    q.change.mockRejectedValueOnce(new Error('no'));

    await expect(run(q, true)).rejects.toThrow('no');
  });
});

describe('queueCapture in a meeting', () => {
  const fields = { title: 'Buy seed', source: { kind: 'meeting', name: 'Fernhill weekly' } };

  it('makes the todo with the function it is given, and not a plain make', async () => {
    const change = vi.fn(async () => ({ id: 'plain' }));
    const make = vi.fn(async () => ({ id: 'in-meeting' }));

    await queueCapture({ change, shownList: vi.fn() } as unknown as Parameters<typeof queueCapture>[0], 'FERN', { fields, placeToday: false }, make);

    expect(make).toHaveBeenCalledWith(fields);
    expect(change).not.toHaveBeenCalled();
  });

  it('places by the id the meeting’s make answered with', async () => {
    const sent: ChangeInput[] = [];
    const queue = {
      change: vi.fn(async (input: ChangeInput) => {
        sent.push(input);
        return { id: 'x' };
      }),
      shownList: vi.fn(async () => ({ full: { key: 'FERN', todayAfterKey: null, open: [], closed: [] } })),
    };

    await queueCapture(queue as unknown as Parameters<typeof queueCapture>[0], 'FERN', { fields, placeToday: true }, async () => ({ id: 'in-meeting' }));

    expect(sent).toEqual([expect.objectContaining({ kind: 'place', todo: 'in-meeting' }), expect.objectContaining({ kind: 'today', after: 'in-meeting' })]);
  });
});
