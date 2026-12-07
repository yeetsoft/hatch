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

  it('says nothing more with nothing landed', () => {
    const markup = renderToStaticMarkup(<InboxBanner listKey="AAA" count={5} />);

    expect(markup).not.toContain('landed');
  });

  it('says so on a line of its own while the inbox holds a todo whose ticket landed, and the Sort button keeps the whole count', () => {
    const markup = renderToStaticMarkup(<InboxBanner listKey="AAA" count={3} landed={1} />);

    expect(markup).toContain('<p class="peck-inbox-banner-text">To sort</p>');
    expect(markup).toContain('<p class="peck-inbox-banner-landed">1 ticket landed</p>');
    expect(markup).toContain('>3<');
    expect(markup).toContain('Sort: 3 todos to sort');
  });

  it('says how many were shelved', () => {
    const markup = renderToStaticMarkup(<InboxBanner listKey="AAA" count={3} landed={2} shelved={1} />);

    expect(markup).toContain('2 tickets landed · 1 shelved');
  });

  it('never says how long the list is', () => {
    const markup = renderToStaticMarkup(<InboxBanner listKey="AAA" count={5} />);

    expect(markup.toLowerCase()).not.toContain('list is');
  });
});
