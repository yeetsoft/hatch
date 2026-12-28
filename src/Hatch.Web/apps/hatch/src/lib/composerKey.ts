/** Whether a key press in the message box sends. Shift+Enter breaks the line,
    and an Enter that only closes an input method's composition is not a send.
    Safari reports that one with `keyCode` 229 and `isComposing` already false. */
export function sendsMessage(press: { key: string; shiftKey: boolean; isComposing: boolean; keyCode?: number }): boolean {
  return press.key === 'Enter' && !press.shiftKey && !press.isComposing && press.keyCode !== 229;
}
