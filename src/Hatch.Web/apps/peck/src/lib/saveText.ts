/** Saves `text` as a file the browser's own way: an invisible link to a Blob address, clicked once and then let go. */
export function saveText(text: string, fileName: string, type = 'text/markdown;charset=utf-8'): void {
  const url = URL.createObjectURL(new Blob([text], { type }));
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.style.display = 'none';
  document.body.appendChild(link);
  link.click();
  link.remove();
  /* The click has been handed to the browser; the address is let go once it has had the file. */
  setTimeout(() => URL.revokeObjectURL(url), 60_000);
}
