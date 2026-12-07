import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { MeetingBanner, NOT_STARTED, ReplaceSheet, StartSheet } from './MeetingEntry';

describe('<MeetingBanner>', () => {
  it('names the meeting and links back to it', () => {
    const markup = renderToStaticMarkup(<MeetingBanner name="Fernhill weekly" list="FERN" />);

    expect(markup).toContain('Meeting running');
    expect(markup).toContain('Fernhill weekly');
    expect(markup).toContain('href="/peck/lists/FERN/meeting"');
  });
});

describe('<StartSheet>', () => {
  const draw = (props: Partial<Parameters<typeof StartSheet>[0]> = {}) =>
    renderToStaticMarkup(<StartSheet initial="Fernhill 6 Dec" replacing={false} failed={false} onStart={() => {}} onClose={() => {}} {...props} />);

  it('offers the name given in a field of at most 200 characters, and Start', () => {
    const markup = draw();

    expect(markup).toContain('Start a meeting');
    expect(markup).toContain('value="Fernhill 6 Dec"');
    expect(markup).toContain('maxLength="200"');
    expect(markup).toContain('>Start<');
  });

  it('will not start a blank name', () => {
    expect(draw({ initial: '  ' })).toMatch(/<button type="submit"[^>]*disabled/);
    expect(draw()).not.toMatch(/<button type="submit"[^>]*disabled/);
  });

  it('says it ends the running meeting where it replaces one', () => {
    expect(draw({ replacing: true })).toContain('End it and start');
  });

  it('says so where the meeting could not be started', () => {
    expect(draw({ failed: true })).toContain(NOT_STARTED);
    expect(draw()).not.toContain('role="alert"');
  });
});

describe('<ReplaceSheet>', () => {
  it('names the running meeting and offers to end it or keep it going', () => {
    const markup = renderToStaticMarkup(<ReplaceSheet name="Fernhill weekly" onEnd={() => {}} onClose={() => {}} />);

    expect(markup).toContain('Fernhill weekly is still running.');
    expect(markup).toContain('End it and start');
    expect(markup).toContain('Keep it going');
  });
});
