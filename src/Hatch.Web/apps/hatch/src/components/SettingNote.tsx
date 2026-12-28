import { Text } from '@hatch/ui';

/**
 * What a saved setting says beside itself: **Not saved** while its box differs from what is
 * stored, **Saved** once a save has gone through, nothing otherwise. A refusal's sentence takes
 * the place of **Saved**, in the caller's own class so that setting's layout holds.
 */
export function SettingNote({
  dirty,
  saved,
  failure,
  failureClassName,
}: {
  /** The box differs from what is saved. Beats `saved`. */
  dirty: boolean;
  /** A save went through and nothing has changed since. */
  saved: boolean;
  /** The server's sentence when the save was refused. */
  failure?: string | null;
  failureClassName?: string;
}) {
  if (failure) {
    return <p className={`text-danger ${failureClassName ?? ''}`.trim()}>{failure}</p>;
  }
  if (!dirty && !saved) return null;
  return (
    <Text as="span" tone="muted" className="hatch-setting-note" role="status">
      {dirty ? 'Not saved' : 'Saved'}
    </Text>
  );
}
