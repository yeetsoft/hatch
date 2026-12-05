import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import type { Stranger } from '../keep';
import { StrangerBlock } from './StrangerBlock';

const stranger: Stranger = { owner: { kind: 'person', name: 'Mary' }, now: { kind: 'person', name: 'Susan' }, unsent: 3 };

const markup = renderToStaticMarkup(<StrangerBlock stranger={stranger} onClear={async () => 'done'} onSignOut={async () => 'done'} />);

describe('<StrangerBlock>', () => {
  it('says whose lists the phone holds and how many of their changes were never sent', () => {
    expect(markup).toContain('These lists are Mary’s');
    expect(markup).toContain('This phone holds Mary’s lists. You are signed in as Susan.');
    expect(markup).toContain('3 of Mary’s changes were never sent.');
  });

  it('offers to clear them and carry on, or to sign out so the first person can sign in', () => {
    expect(markup).toMatch(/<button type="button" class="peck-button">Clear them and carry on<\/button>/);
    expect(markup).toMatch(/<button type="button" class="peck-button peck-button--quiet">Sign out so Mary can sign in<\/button>/);
  });

  it('warns that clearing is for good', () => {
    expect(markup).toContain('Clearing them deletes those lists, and any changes never sent, from this phone for good.');
  });

  it('shows no failure before anything was tried', () => {
    expect(markup).not.toContain('role="alert"');
  });
});
