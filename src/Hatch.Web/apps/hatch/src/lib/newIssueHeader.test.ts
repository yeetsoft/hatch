import { describe, expect, it } from 'vitest';
import { PROBABLE_KEY_HINT, newIssueTitle, probableKey } from './newIssueHeader';

const AERIE = { key: 'AER', name: 'Aerie', lastIssueNumber: 12 };
const ZED = { key: 'ZED', name: 'Zed Works', lastIssueNumber: 0 };

describe('newIssueTitle', () => {
  it('reads the type and the project in words', () => {
    expect(newIssueTitle('epic', AERIE)).toBe('New epic in AER Aerie');
  });

  it('changes with the project', () => {
    expect(newIssueTitle('epic', ZED)).toBe('New epic in ZED Zed Works');
    expect(newIssueTitle('epic', ZED)).not.toBe(newIssueTitle('epic', AERIE));
  });

  it('changes its first word after "New" with the type', () => {
    expect(newIssueTitle('story', AERIE).split(' ')[1]).toBe('story');
    expect(newIssueTitle('bug', AERIE).split(' ')[1]).toBe('bug');
  });

  it('is the plain "New issue" with no project', () => {
    expect(newIssueTitle('epic', null)).toBe('New issue');
    expect(newIssueTitle('epic', undefined)).toBe('New issue');
  });
});

describe('probableKey', () => {
  it('is the project key and the number after the last one handed out', () => {
    expect(probableKey(AERIE)).toBe('AER-13');
    expect(probableKey(ZED)).toBe('ZED-1');
  });

  it('is null with no project', () => {
    expect(probableKey(null)).toBeNull();
  });

  it('comes with a hint saying another filing may take the number', () => {
    expect(PROBABLE_KEY_HINT).toContain('Another filing may take the number first');
  });
});
