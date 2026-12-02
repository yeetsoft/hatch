import { afterEach, describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { Texts } from './IssuePage';
import { PeekTexts } from '../components/IssuePeek';
import type { Issue } from '../types';

/* No DOM runner, so these pin what reaches the markup, not what a press does:
   the fold's press and a Specification save are checked in the browser. The
   stubs are the ones IssuePage.comments.test.tsx gives its own renders. */
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));
vi.mock('../lib/markdown', () => ({ renderMarkdown: (source: string) => source }));

const noop = () => undefined;

const stubWindow = () =>
  vi.stubGlobal('window', {
    matchMedia: () => ({ matches: false, addEventListener: noop, removeEventListener: noop }),
    navigator: {},
    location: { pathname: '/' },
    localStorage: { getItem: () => null, setItem: noop },
  });

afterEach(() => vi.unstubAllGlobals());

const texts = (over: Partial<Pick<Issue, 'description' | 'specification' | 'descriptionWrittenByKind' | 'specificationWrittenByKind'>> = {}) => ({
  description: 'What a person asked for.',
  specification: '',
  descriptionWrittenByKind: null,
  specificationWrittenByKind: null,
  ...over,
});

const page = (over: Parameters<typeof texts>[0]) => {
  stubWindow();
  return renderToStaticMarkup(
    <Texts issue={{ projectId: 1, ...texts(over) } as Issue} onSave={() => Promise.resolve(true)} />,
  );
};

const peek = (over: Parameters<typeof texts>[0]) => {
  stubWindow();
  return renderToStaticMarkup(
    <PeekTexts cardKey="HA-1" texts={texts(over)} onSave={() => Promise.resolve(true)} />,
  );
};

const BLANKS = ['', '  \n '];

describe('the issue page texts', () => {
  it('stands a line and a button where a Specification has no description', () => {
    for (const description of BLANKS) {
      const html = page({
        description,
        descriptionWrittenByKind: 'person',
        specification: 'What Hatch says.',
        specificationWrittenByKind: 'key',
      });

      const line = html.indexOf('No person has written a description.');
      expect(line).toBeGreaterThanOrEqual(0);
      expect(html.indexOf('Add a description')).toBeGreaterThan(-1);
      const specification = html.indexOf('Specification, written by Hatch');
      expect(line).toBeLessThan(specification);
      expect(html.indexOf('Add a description')).toBeLessThan(specification);
      // The only <details> is the Specification's own, open: no fold for the description, no empty box, no writer.
      const [only, ...rest] = html.split('<details').slice(1);
      expect(rest).toHaveLength(0);
      expect(only).toMatch(/^[^>]*\sopen=""/);
      expect(html.indexOf('<details')).toBeGreaterThan(line);
      expect(html).not.toContain('<textarea');
      expect(html).not.toContain('No description yet.');
      expect(html).not.toContain('written by a person');
    }
  });

  it('keeps the folded description while one exists beside a Specification', () => {
    const html = page({ specification: 'What Hatch says.', specificationWrittenByKind: 'key' });

    expect(html).not.toContain('No person has written a description.');
    expect(html).not.toContain('Add a description');
  });

  it('draws the description first, folded, then the highlighted Specification', () => {
    const html = page({ specification: 'What Hatch says.', specificationWrittenByKind: 'key' });

    const description = html.indexOf('Description');
    const specification = html.indexOf('Specification, written by Hatch');
    expect(description).toBeGreaterThanOrEqual(0);
    expect(specification).toBeGreaterThan(description);
    // The first <details> is the description's and is closed; the second is open.
    const [first, second] = html.split('<details').slice(1);
    expect(first).not.toMatch(/^[^>]*\sopen=""/);
    expect(second).toMatch(/^[^>]*\sopen=""/);
    expect(second).toContain('hatch-issue-section--highlight');
    expect(first).not.toContain('hatch-issue-section--highlight');
  });

  it('says a person wrote the description only for a person', () => {
    expect(page({ descriptionWrittenByKind: 'person' })).toContain('Description, written by a person');
    expect(page({ descriptionWrittenByKind: 'key' })).not.toContain('written by a person');
    expect(page({ descriptionWrittenByKind: null })).not.toContain('written by a person');
  });

  it('says a person edited the Specification', () => {
    expect(page({ specification: 'x', specificationWrittenByKind: 'person' })).toContain(
      'Specification, edited by a person',
    );
  });

  it('draws no Specification section without one, and the description is open', () => {
    const html = page({});

    expect(html).not.toContain('Specification');
    expect(html.split('<details')).toHaveLength(2);
    expect(html).toMatch(/<details[^>]*\sopen=""/);
  });
});

describe('the peek texts', () => {
  it('stands a line and a button where a Specification has no description', () => {
    for (const description of BLANKS) {
      const html = peek({
        description,
        descriptionWrittenByKind: 'person',
        specification: 'What Hatch says.',
        specificationWrittenByKind: 'key',
      });

      const specification = html.indexOf('Specification, written by Hatch');
      expect(html.indexOf('No person has written a description.')).toBeGreaterThanOrEqual(0);
      expect(html.indexOf('No person has written a description.')).toBeLessThan(specification);
      expect(html.indexOf('Add a description')).toBeGreaterThan(-1);
      expect(html.indexOf('Add a description')).toBeLessThan(specification);
      expect(html).not.toContain('<textarea');
      expect(html).not.toContain('No description yet.');
      expect(html).not.toContain('written by a person');
    }
  });

  it('keeps an empty description with no Specification as it was', () => {
    const html = peek({ description: '' });

    expect(html).not.toContain('Add a description');
    expect(html).toContain('No description yet.');
  });

  it('draws both, the Specification second and highlighted, neither folded', () => {
    const html = peek({
      specification: 'What Hatch says.',
      descriptionWrittenByKind: 'person',
      specificationWrittenByKind: 'person',
    });

    expect(html.indexOf('Description, written by a person')).toBeLessThan(
      html.indexOf('Specification, edited by a person'),
    );
    expect(html).toContain('hatch-issue-section--highlight');
    expect(html).not.toContain('<details');
  });

  it('draws no Specification section without one', () => {
    const html = peek({});

    expect(html).not.toContain('Specification');
    expect(html).not.toContain('hatch-issue-section--highlight');
  });

  it('says only Description for a description a key wrote', () => {
    expect(peek({ descriptionWrittenByKind: 'key' })).not.toContain('written by a person');
  });
});

describe('the line on a ticket left whole', () => {
  const unescape = (html: string) => html.replaceAll('&quot;', '"').replaceAll('&#x27;', "'").replaceAll('&amp;', '&');
  const TAIL = ' Editing the description takes this line away.';
  const PREFIX = 'Left whole when old tickets were split: ';

  const cases: Array<[string, string | null, string]> = [
    ['unknown_writer', 'Nell', 'the name "Nell" in its history is no person\'s and no key\'s today'],
    ['unknown_writer', 'operator', 'part of its history was written under "operator", the name Hatch gives a caller it cannot identify'],
    ['shared_name', 'Nell', 'the name "Nell" in its history is both a person\'s and a key\'s'],
    ['person_after_session', null, 'a person edited the description after a session rewrote it'],
    ['broken_history', null, 'its history does not join up'],
  ];

  const left = (reason: string | null, name: string | null) => ({
    ...texts(),
    leftWholeReason: reason,
    leftWholeName: name,
  });

  const onPage = (over: object) => {
    stubWindow();
    return unescape(
      renderToStaticMarkup(<Texts issue={{ projectId: 1, ...texts(), ...over } as Issue} onSave={() => Promise.resolve(true)} />),
    );
  };
  const onPeek = (over: object) => {
    stubWindow();
    return unescape(renderToStaticMarkup(<PeekTexts cardKey="HA-1" texts={{ ...texts(), ...over }} onSave={() => Promise.resolve(true)} />));
  };

  it.each(cases)('draws the line for %s on the page and the peek, after the heading and before the editor', (reason, name, sentence) => {
    const over = left(reason, name);
    for (const html of [onPage(over), onPeek(over)]) {
      const line = `${PREFIX}${sentence}.${TAIL}`;
      expect(html).toContain(`<p class="text-muted">${line}</p>`);
      expect(html.indexOf('Description')).toBeLessThan(html.indexOf(line));
      expect(html.indexOf(line)).toBeLessThan(html.indexOf('What a person asked for.'));
    }
  });

  it('says a name where a name reason arrives with none', () => {
    expect(onPage(left('unknown_writer', null))).toContain(`${PREFIX}a name in its history is no person's and no key's today.`);
    expect(onPeek(left('shared_name', null))).toContain(`${PREFIX}a name in its history is both a person's and a key's.`);
  });

  it('draws no line for a null reason, an absent one or a word it does not know', () => {
    for (const over of [left(null, null), {}, left('mystery', 'Nell')]) {
      expect(onPage(over)).not.toContain('Left whole');
      expect(onPeek(over)).not.toContain('Left whole');
    }
  });
});
