import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { IssueActions } from './IssuePage';

/* No DOM runner, the same reason IssuePage.capabilities.test.tsx gives. */
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

describe('IssueActions', () => {
  it('draws Pull in beside Delete when Peck is on', () => {
    const html = renderToStaticMarkup(<IssueActions peck onPullIn={() => {}} onDelete={() => {}} />);

    expect(html).toContain('>Pull in</button>');
    expect(html.indexOf('>Pull in</button>')).toBeLessThan(html.indexOf('>Delete</button>'));
  });

  it('draws no Pull in with Peck off, but still draws Delete', () => {
    const html = renderToStaticMarkup(<IssueActions peck={false} onPullIn={() => {}} onDelete={() => {}} />);

    expect(html).not.toContain('Pull in');
    expect(html).toContain('>Delete</button>');
  });
});
