import { describe, expect, it } from 'vitest';
import {
  fileChord,
  isEscapeShortcut,
  isGoToShortcut,
  isHelpShortcut,
  isNewIssueShortcut,
  isNewTabShortcut,
  isMacCaretChord,
  isMacPlatform,
  isPrintShortcut,
  isTypingTarget,
  isUndoShortcut,
  postShortcutLabel,
  printShortcutLabel,
  undoShortcutLabel,
} from './shortcuts';

const chord = (key: string, mods: Partial<Record<'metaKey' | 'ctrlKey' | 'shiftKey' | 'altKey', boolean>> = {}) => ({
  key,
  metaKey: false,
  ctrlKey: false,
  shiftKey: false,
  altKey: false,
  ...mods,
});

describe('isGoToShortcut', () => {
  it('is a bare slash', () => {
    expect(isGoToShortcut(chord('/'))).toBe(true);
  });

  it('allows Shift, which some layouts need to type a slash', () => {
    expect(isGoToShortcut(chord('/', { shiftKey: true }))).toBe(true);
  });

  it('steps aside for Meta, Ctrl and Alt', () => {
    expect(isGoToShortcut(chord('/', { metaKey: true }))).toBe(false);
    expect(isGoToShortcut(chord('/', { ctrlKey: true }))).toBe(false);
    expect(isGoToShortcut(chord('/', { altKey: true }))).toBe(false);
  });

  it('is not any other key', () => {
    expect(isGoToShortcut(chord('?', { shiftKey: true }))).toBe(false);
    expect(isGoToShortcut(chord('z'))).toBe(false);
  });
});

describe('isHelpShortcut', () => {
  it('is a question mark, which most layouts type with Shift', () => {
    expect(isHelpShortcut(chord('?'))).toBe(true);
    expect(isHelpShortcut(chord('?', { shiftKey: true }))).toBe(true);
  });

  it('steps aside for Meta, Ctrl and Alt', () => {
    expect(isHelpShortcut(chord('?', { metaKey: true }))).toBe(false);
    expect(isHelpShortcut(chord('?', { ctrlKey: true }))).toBe(false);
    expect(isHelpShortcut(chord('?', { altKey: true }))).toBe(false);
  });

  it('is not any other key', () => {
    expect(isHelpShortcut(chord('/'))).toBe(false);
    expect(isHelpShortcut(chord('h'))).toBe(false);
  });
});

describe('isNewTabShortcut', () => {
  it('is not a bare Enter', () => {
    expect(isNewTabShortcut(chord('Enter'))).toBe(false);
  });

  it('is Enter with any one of Shift, Ctrl, Alt or Meta', () => {
    expect(isNewTabShortcut(chord('Enter', { shiftKey: true }))).toBe(true);
    expect(isNewTabShortcut(chord('Enter', { ctrlKey: true }))).toBe(true);
    expect(isNewTabShortcut(chord('Enter', { altKey: true }))).toBe(true);
    expect(isNewTabShortcut(chord('Enter', { metaKey: true }))).toBe(true);
  });

  it('is Enter with two held together', () => {
    expect(isNewTabShortcut(chord('Enter', { ctrlKey: true, shiftKey: true }))).toBe(true);
  });

  it('is not any other key, modified or not', () => {
    expect(isNewTabShortcut(chord('a', { metaKey: true }))).toBe(false);
    expect(isNewTabShortcut(chord(' ', { ctrlKey: true }))).toBe(false);
  });
});

describe('isNewIssueShortcut', () => {
  it('is a bare c', () => {
    expect(isNewIssueShortcut(chord('c'))).toBe(true);
  });

  it('accepts a capital C, which Caps Lock and Shift send', () => {
    expect(isNewIssueShortcut(chord('C'))).toBe(true);
    expect(isNewIssueShortcut(chord('C', { shiftKey: true }))).toBe(true);
  });

  it('steps aside for Meta, Ctrl and Alt, so copy still copies', () => {
    expect(isNewIssueShortcut(chord('c', { metaKey: true }))).toBe(false);
    expect(isNewIssueShortcut(chord('c', { ctrlKey: true }))).toBe(false);
    expect(isNewIssueShortcut(chord('c', { altKey: true }))).toBe(false);
  });

  it('is not any other key', () => {
    expect(isNewIssueShortcut(chord('v'))).toBe(false);
    expect(isNewIssueShortcut(chord('/'))).toBe(false);
  });
});

describe('isEscapeShortcut', () => {
  it('is a bare Escape', () => {
    expect(isEscapeShortcut(chord('Escape'))).toBe(true);
  });

  it('steps aside for any modifier', () => {
    expect(isEscapeShortcut(chord('Escape', { metaKey: true }))).toBe(false);
    expect(isEscapeShortcut(chord('Escape', { ctrlKey: true }))).toBe(false);
    expect(isEscapeShortcut(chord('Escape', { altKey: true }))).toBe(false);
    expect(isEscapeShortcut(chord('Escape', { shiftKey: true }))).toBe(false);
  });

  it('is not any other key', () => {
    expect(isEscapeShortcut(chord('Enter'))).toBe(false);
  });
});

describe('isUndoShortcut', () => {
  it('is Cmd+Z on a Mac and Ctrl+Z everywhere else', () => {
    expect(isUndoShortcut(chord('z', { metaKey: true }))).toBe(true);
    expect(isUndoShortcut(chord('z', { ctrlKey: true }))).toBe(true);
  });

  it('reads the capital a held Caps Lock sends', () => {
    expect(isUndoShortcut(chord('Z', { ctrlKey: true }))).toBe(true);
  });

  it('is not a bare z', () => {
    expect(isUndoShortcut(chord('z'))).toBe(false);
  });

  /* Redo is a different gesture, and nothing here answers it. */
  it('is not Redo', () => {
    expect(isUndoShortcut(chord('z', { metaKey: true, shiftKey: true }))).toBe(false);
    expect(isUndoShortcut(chord('Z', { ctrlKey: true, shiftKey: true }))).toBe(false);
    expect(isUndoShortcut(chord('y', { ctrlKey: true }))).toBe(false);
  });

  it('is not Alt+Ctrl+Z, which some layouts type a character with', () => {
    expect(isUndoShortcut(chord('z', { ctrlKey: true, altKey: true }))).toBe(false);
  });

  it('is not another key with the modifier held', () => {
    expect(isUndoShortcut(chord('x', { metaKey: true }))).toBe(false);
  });
});

describe('isTypingTarget', () => {
  it('is any place text is typed', () => {
    expect(isTypingTarget({ tagName: 'INPUT', type: 'text' })).toBe(true);
    expect(isTypingTarget({ tagName: 'INPUT', type: 'search' })).toBe(true);
    expect(isTypingTarget({ tagName: 'INPUT' })).toBe(true);
    expect(isTypingTarget({ tagName: 'TEXTAREA' })).toBe(true);
    expect(isTypingTarget({ tagName: 'SELECT' })).toBe(true);
    expect(isTypingTarget({ tagName: 'DIV', isContentEditable: true })).toBe(true);
  });

  it('is an element with an EditContext, which is how Chromium focuses Monaco', () => {
    expect(isTypingTarget({ tagName: 'DIV', isContentEditable: false, editContext: {} })).toBe(true);
  });

  it('is not an input that is a button in disguise', () => {
    for (const type of ['button', 'checkbox', 'radio', 'submit', 'range']) {
      expect(isTypingTarget({ tagName: 'INPUT', type })).toBe(false);
    }
  });

  it('is not the page, a button or a card', () => {
    expect(isTypingTarget(null)).toBe(false);
    expect(isTypingTarget({ tagName: 'BODY' })).toBe(false);
    expect(isTypingTarget({ tagName: 'BUTTON' })).toBe(false);
    expect(isTypingTarget({ tagName: 'DIV', isContentEditable: false })).toBe(false);
    expect(isTypingTarget({ tagName: 'DIV', editContext: null })).toBe(false);
  });
});

describe('undoShortcutLabel', () => {
  it('says Cmd on the platforms that have one', () => {
    for (const platform of ['MacIntel', 'macOS', 'iPhone', 'iPad']) {
      expect(undoShortcutLabel(platform)).toBe('⌘Z');
    }
  });

  it('says Ctrl everywhere else, and where the platform is unknown', () => {
    for (const platform of ['Win32', 'Windows', 'Linux x86_64', '']) {
      expect(undoShortcutLabel(platform)).toBe('Ctrl+Z');
    }
  });
});

describe('postShortcutLabel', () => {
  it('says Cmd on the platforms that have one', () => {
    for (const platform of ['MacIntel', 'macOS', 'iPhone', 'iPad']) {
      expect(postShortcutLabel(platform)).toBe('⌘↵');
    }
  });

  it('says Ctrl+Enter on Windows, Linux and where the platform is unknown', () => {
    for (const platform of ['Win32', 'Windows', 'Linux x86_64', '']) {
      expect(postShortcutLabel(platform)).toBe('Ctrl+Enter');
    }
  });
});

describe('isPrintShortcut', () => {
  it('is p with Meta or Ctrl', () => {
    expect(isPrintShortcut(chord('p', { metaKey: true }))).toBe(true);
    expect(isPrintShortcut(chord('p', { ctrlKey: true }))).toBe(true);
  });

  it('accepts the capital Caps Lock sends', () => {
    expect(isPrintShortcut(chord('P', { metaKey: true }))).toBe(true);
    expect(isPrintShortcut(chord('P', { ctrlKey: true }))).toBe(true);
  });

  it('refuses a bare p', () => {
    expect(isPrintShortcut(chord('p'))).toBe(false);
  });

  it('refuses Shift and Alt, which are other chords', () => {
    expect(isPrintShortcut(chord('p', { metaKey: true, shiftKey: true }))).toBe(false);
    expect(isPrintShortcut(chord('P', { ctrlKey: true, shiftKey: true }))).toBe(false);
    expect(isPrintShortcut(chord('p', { ctrlKey: true, altKey: true }))).toBe(false);
    expect(isPrintShortcut(chord('p', { metaKey: true, altKey: true }))).toBe(false);
  });

  it('refuses another key', () => {
    expect(isPrintShortcut(chord('o', { metaKey: true }))).toBe(false);
  });
});

describe('printShortcutLabel', () => {
  it('says ⌘P on a Mac, an iPhone and an iPad', () => {
    for (const platform of ['MacIntel', 'macOS', 'iPhone', 'iPad']) {
      expect(printShortcutLabel(platform)).toBe('⌘P');
    }
  });

  it('says Ctrl+P on Windows, Linux and where the platform is unknown', () => {
    for (const platform of ['Win32', 'Windows', 'Linux x86_64', '']) {
      expect(printShortcutLabel(platform)).toBe('Ctrl+P');
    }
  });
});

describe('isMacPlatform', () => {
  it('knows a Mac from the rest', () => {
    expect(isMacPlatform('MacIntel')).toBe(true);
    expect(isMacPlatform('Win32')).toBe(false);
  });
});

describe('isMacCaretChord', () => {
  it('is Ctrl without Meta on a Mac', () => {
    expect(isMacCaretChord(chord('p', { ctrlKey: true }), 'MacIntel')).toBe(true);
    expect(isMacCaretChord(chord('p', { ctrlKey: true }), 'macOS')).toBe(true);
  });

  it('is not Meta on a Mac, or both held', () => {
    expect(isMacCaretChord(chord('p', { metaKey: true }), 'MacIntel')).toBe(false);
    expect(isMacCaretChord(chord('p', { metaKey: true, ctrlKey: true }), 'MacIntel')).toBe(false);
  });

  it('is never so on Windows or Linux', () => {
    expect(isMacCaretChord(chord('p', { ctrlKey: true }), 'Win32')).toBe(false);
    expect(isMacCaretChord(chord('p', { ctrlKey: true }), 'Linux x86_64')).toBe(false);
  });
});

describe('fileChord', () => {
  it('is File it for Cmd+Enter and Ctrl+Enter', () => {
    expect(fileChord(chord('Enter', { metaKey: true }))).toBe('file');
    expect(fileChord(chord('Enter', { ctrlKey: true }))).toBe('file');
  });

  it('is File and open with Shift held as well', () => {
    expect(fileChord(chord('Enter', { metaKey: true, shiftKey: true }))).toBe('open');
    expect(fileChord(chord('Enter', { ctrlKey: true, shiftKey: true }))).toBe('open');
  });

  it('steps aside for Alt', () => {
    expect(fileChord(chord('Enter', { ctrlKey: true, altKey: true }))).toBeNull();
    expect(fileChord(chord('Enter', { metaKey: true, shiftKey: true, altKey: true }))).toBeNull();
  });

  it('is not a bare Enter, or Shift+Enter', () => {
    expect(fileChord(chord('Enter'))).toBeNull();
    expect(fileChord(chord('Enter', { shiftKey: true }))).toBeNull();
  });

  it('is not any other key', () => {
    expect(fileChord(chord('s', { ctrlKey: true }))).toBeNull();
    expect(fileChord(chord(' ', { metaKey: true }))).toBeNull();
  });
});
