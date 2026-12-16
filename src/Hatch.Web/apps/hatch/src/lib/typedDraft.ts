/* What a box that follows the address does with the address's text.

   A search box holds what the person typed, spaces included. The address
   holds the same text trimmed, since a space at either end of a query means
   nothing to the route. So a change of the address is not always a change of
   the box: most often it is the box's own text, written back. These two
   functions tell the two apart. They know nothing of any page's other
   filters, so any page with such a box can use them. */

/** The box's text once the address's `q` has changed. The draft when the
    address holds the draft trimmed - the page's own write, or a link that
    differs from the draft only by spaces - and the address's `q` otherwise,
    which is Back or a link from elsewhere. An empty `addressQ` against a
    draft of spaces keeps the draft. */
export function draftAfterAddress(draft: string, addressQ: string): string {
  return addressQ === draft.trim() ? draft : addressQ;
}

/** Whether the address already holds the draft, as far as the address can:
    the draft trimmed is the address's `q`. The page writes when this is
    false. */
export function draftIsWritten(draft: string, addressQ: string): boolean {
  return draft.trim() === addressQ;
}
