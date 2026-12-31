/**
 * Wraps `run` so that it runs once for each object. Asked again for the same
 * one, while its run is under way or long after, it hands back that run's
 * promise and runs nothing, so a caller can still wait for it to end. It goes
 * by the object, not by what is in it: two that read alike each run.
 */
export function onceEach<T extends object>(run: (item: T) => Promise<void>): (item: T) => Promise<void> {
  const runs = new WeakMap<T, Promise<void>>();
  return (item) => {
    let made = runs.get(item);
    if (!made) {
      made = run(item);
      runs.set(item, made);
    }
    return made;
  };
}
