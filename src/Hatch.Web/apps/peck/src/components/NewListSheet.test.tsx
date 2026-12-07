import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { errorsFor, NEEDS_SIGNAL, NewListForm } from './NewListSheet';

const draw = (over: Partial<Parameters<typeof NewListForm>[0]> = {}) =>
  renderToStaticMarkup(<NewListForm name="Weekend Projects" keyText="WP" errors={{}} signal busy={false} {...over} />);

describe('<NewListForm>', () => {
  it('asks for a name and a key, and offers Make list', () => {
    const markup = draw();

    expect(markup).toContain('Name');
    expect(markup).toContain('value="Weekend Projects"');
    expect(markup).toContain('Key');
    expect(markup).toContain('value="WP"');
    expect(markup).toMatch(/<button[^>]*type="submit"[^>]*>Make list<\/button>/);
    expect(markup).not.toContain('disabled=""');
    expect(markup).not.toContain('role="alert"');
  });

  it('shows what Hatch said beside the key it is about, and marks the key', () => {
    const markup = draw({ errors: { key: 'WP is already taken' } });

    expect(markup).toContain('role="alert"');
    expect(markup).toContain('WP is already taken');
    expect(markup).toContain('aria-invalid="true"');
    expect(markup).toContain('aria-describedby="peck-new-list-key-error"');
    expect(markup.indexOf('WP is already taken')).toBeGreaterThan(markup.indexOf('name="key"'));
  });

  it('shows what Hatch said beside the name where it is the name', () => {
    const markup = draw({ errors: { name: 'a list needs a name' } });

    expect(markup.indexOf('a list needs a name')).toBeLessThan(markup.indexOf('name="key"'));
    expect(markup.indexOf('a list needs a name')).toBeGreaterThan(markup.indexOf('name="name"'));
  });

  it('with no signal, says so and disables the button', () => {
    const markup = draw({ signal: false });

    expect(markup).toContain(NEEDS_SIGNAL);
    expect(markup).toMatch(/<button[^>]*disabled=""[^>]*>Make list<\/button>/);
  });

  it('disables the button while a list is being made, and with no name or key', () => {
    expect(draw({ busy: true })).toMatch(/<button[^>]*disabled=""[^>]*>Make list/);
    expect(draw({ name: '' })).toMatch(/<button[^>]*disabled=""[^>]*>Make list/);
    expect(draw({ keyText: '' })).toMatch(/<button[^>]*disabled=""[^>]*>Make list/);
  });
});

describe('errorsFor', () => {
  it('puts a key already taken beside the key, in Hatch’s own words', () => {
    expect(errorsFor({ kind: 'refused', status: 409, sentence: 'ABC is already taken' })).toEqual({ key: 'ABC is already taken' });
  });

  it('puts a refused name beside the name', () => {
    expect(errorsFor({ kind: 'refused', status: 400, sentence: 'a list needs a name' })).toEqual({ name: 'a list needs a name' });
  });

  it('says what each of the other ends is', () => {
    expect(errorsFor({ kind: 'no-signal' })).toEqual({ form: NEEDS_SIGNAL });
    expect(errorsFor({ kind: 'signed-out' }).form).toContain('Sign in');
    expect(errorsFor({ kind: 'failed' }).form).toContain('could not');
  });
});
