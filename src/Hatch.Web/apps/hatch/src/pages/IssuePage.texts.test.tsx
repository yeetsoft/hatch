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

describe('the issue page texts', () => {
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
