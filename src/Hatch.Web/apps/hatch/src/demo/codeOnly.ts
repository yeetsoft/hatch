/* Source text with its comments and the insides of its strings blanked, so what
   is left is code. The two source-hygiene tests, the sample's and the
   backend's, read through it: prose that says "as a sentence" is not a cast. */

/** The source with every comment and every string's contents blanked to spaces,
    so what is left is code. Template literals are followed into their `${ }`. */
export function codeOnly(source: string): string {
  const out: string[] = [];
  const blank = (text: string): string => text.replace(/[^\n]/g, ' ');
  const resume: number[] = []; // the brace depth at which each open `${` hands back to its template
  let braces = 0;
  let i = 0;

  const readTemplate = (): void => {
    // At entry `i` is just past the opening backtick or the closing brace of a `${ }`.
    const start = i;
    while (i < source.length && source[i] !== '`') {
      if (source[i] === '\\') i += 1;
      else if (source[i] === '$' && source[i + 1] === '{') {
        out.push(blank(source.slice(start, i)), '${');
        resume.push(braces);
        braces += 1;
        i += 2;
        return;
      }
      i += 1;
    }
    out.push(blank(source.slice(start, i)), '`');
    i += 1;
  };

  while (i < source.length) {
    const here = source[i];
    const next = source[i + 1];
    if (here === '/' && next === '/') {
      const end = source.indexOf('\n', i);
      const stop = end < 0 ? source.length : end;
      out.push(blank(source.slice(i, stop)));
      i = stop;
    } else if (here === '/' && next === '*') {
      const end = source.indexOf('*/', i + 2);
      const stop = end < 0 ? source.length : end + 2;
      out.push(blank(source.slice(i, stop)));
      i = stop;
    } else if (here === "'" || here === '"') {
      let j = i + 1;
      while (j < source.length && source[j] !== here && source[j] !== '\n') j += source[j] === '\\' ? 2 : 1;
      out.push(here, blank(source.slice(i + 1, j)), here);
      i = j + 1;
    } else if (here === '`') {
      out.push('`');
      i += 1;
      readTemplate();
    } else if (here === '{') {
      braces += 1;
      out.push(here);
      i += 1;
    } else if (here === '}') {
      braces -= 1;
      out.push(here);
      i += 1;
      if (resume.length > 0 && resume[resume.length - 1] === braces) {
        resume.pop();
        readTemplate();
      }
    } else {
      out.push(here);
      i += 1;
    }
  }
  return out.join('');
}
