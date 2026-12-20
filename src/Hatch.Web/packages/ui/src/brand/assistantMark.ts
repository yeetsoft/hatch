/* The Assistant mark.
   ---------------------------------------------------------------------------
   The Hatch egg's shell, broken into three pieces round a four-point spark, in
   a box 100 wide and 100 tall. A joke on the egg: where the Hatch mark is one
   egg with a crack, this is the shell already open and something lit inside.
   It is round, with no egg outline, so it is not taken for the Hatch mark at
   the size the bar draws it.

   The three shards are one shard turned 0, 120 and 240 degrees about the
   centre (50,50): a ring segment 46 out and 28 in, about 84 degrees long, its
   inner ends cut a little short. They are turned so that a gap, not a shard,
   falls at the top right, where the bar draws its white or amber mark over the
   entry's corner. Every path is closed and filled - no stroke, clip or mask -
   so any renderer draws it in whatever ink it is given.

   Drawn at 20px beside the Search glass, then at 24 and 96 in the design
   gallery's marks section: the shards stay apart from each other and from the
   spark at 20.

   This file is the geometry's one source. <AssistantMark>
   (components/AssistantMark.tsx) draws it in currentColor, or with paint="bar"
   in the yolk and shell colours App.css gives the bar.

   It imports nothing, so Node can strip its types and run it from a script. */

export const ASSISTANT_MARK_VIEWBOX = '0 0 100 100';

/** The shell: three closed pieces of a ring. */
export const ASSISTANT_MARK_SHARDS: readonly string[] = [
  'M11.42 24.95A46 46 0 0 1 70.88 9.01L60.03 23.86A28 28 0 0 0 28.24 32.38Z',
  'M90.99 29.12A46 46 0 0 1 75.05 88.58L67.62 71.76A28 28 0 0 0 76.14 39.97Z',
  'M47.59 95.94A46 46 0 0 1 4.06 52.41L22.34 54.38A28 28 0 0 0 45.62 77.66Z',
];

/** The spark: a four-point star, tips 17 from the centre. */
export const ASSISTANT_MARK_SPARK = 'M50 33L54.5 45.5L67 50L54.5 54.5L50 67L45.5 54.5L33 50L45.5 45.5Z';
