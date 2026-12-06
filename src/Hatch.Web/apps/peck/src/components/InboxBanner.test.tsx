import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { InboxBanner } from './InboxBanner';

describe('<InboxBanner>', () => {
  it('draws nothing with an empty inbox', () => {
    expect(renderToStaticMarkup(<InboxBanner listKey="AAA" count={0} />)).toBe('');
  });

  it('says the count, "To sort", and links Sort to the list’s own address', () => {
    const markup = renderToStaticMarkup(<InboxBanner listKey="AAA" count={5} />);

    expect(markup).toContain('>5<');
    expect(markup).toContain('To sort');
    expect(markup).toContain('href="/peck/lists/AAA/sort"');
    expect(markup).toContain('>Sort<');
  });

  it('never says how long the list is', () => {
    const markup = renderToStaticMarkup(<InboxBanner listKey="AAA" count={5} />);

    expect(markup.toLowerCase()).not.toContain('list is');
  });
});
