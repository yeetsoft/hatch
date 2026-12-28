import type { ReactNode } from 'react';

/** One 16px line icon, drawn in the text colour and hidden from assistive
    tech: the button that holds it carries the name. */
function Glyph({ children }: { children: ReactNode }) {
  return (
    <svg
      viewBox="0 0 16 16"
      width={16}
      height={16}
      fill="none"
      stroke="currentColor"
      strokeWidth={1.5}
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      {children}
    </svg>
  );
}

/** A plus: the panel's New conversation. */
export function PlusGlyph() {
  return (
    <Glyph>
      <path d="M8 3.5v9M3.5 8h9" />
    </Glyph>
  );
}

/** Two arrows leaving a corner each: the panel's Open as a page. */
export function ExpandGlyph() {
  return (
    <Glyph>
      <path d="M9.5 2.5h4v4M13.5 2.5L9 7M6.5 13.5h-4v-4M2.5 13.5L7 9" />
    </Glyph>
  );
}

/** A cross: the panel's Close. */
export function CloseGlyph() {
  return (
    <Glyph>
      <path d="M3.5 3.5l9 9M12.5 3.5l-9 9" />
    </Glyph>
  );
}
