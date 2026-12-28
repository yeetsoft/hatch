import { describe, expect, it } from 'vitest';
import { pictureStep, picturesOffOptions, ticketPictures } from './ticketPictures';

// The sample and its expected list are the same, line for line, as
// TicketPicturesTests.cs pins on the server: change one and change the other.
const ID = '00000000-0000-4000-8000-0000000000';

const specification = [
  `Intro ![Board](/api/images/${ID}01) and [Card](https://hatch.example/api/images/${ID}02).`,
  `![](/api/images/${ID}03)`,
  `![Board again](/api/images/${ID}01)`,
  '![Upper](/api/images/0000000A-0000-4000-8000-00000000000B?w=400)',
  `[report.pdf](/api/attachments/${ID}99) and bare /api/images/${ID}98`,
].join('\n');

const description = [
  `![Again](/api/images/${ID}02)`,
  `![Titled](/api/images/${ID}04 "a title")`,
  `![a \\[b\\]](/api/images/${ID}05#top)`,
  `![](/api/images/${ID}06)`,
  `![](/api/images/${ID}07)`,
  `![](/api/images/${ID}08)`,
  `![](/api/images/${ID}09)`,
  `![](/api/images/${ID}10)`,
  `![](/api/images/${ID}11)`,
  `![thirteenth](/api/images/${ID}12)`,
].join('\n');

describe('ticketPictures', () => {
  it('gives the pinned list for the sample', () => {
    expect(ticketPictures(specification, description)).toEqual([
      { id: `${ID}01`, name: 'Board' },
      { id: `${ID}02`, name: 'Card' },
      { id: `${ID}03`, name: 'Picture 3' },
      { id: '0000000a-0000-4000-8000-00000000000b', name: 'Upper' },
      { id: `${ID}04`, name: 'Titled' },
      { id: `${ID}05`, name: 'a [b]' },
      { id: `${ID}06`, name: 'Picture 7' },
      { id: `${ID}07`, name: 'Picture 8' },
      { id: `${ID}08`, name: 'Picture 9' },
      { id: `${ID}09`, name: 'Picture 10' },
      { id: `${ID}10`, name: 'Picture 11' },
      { id: `${ID}11`, name: 'Picture 12' },
    ]);
  });

  it('finds no picture in no text, or in other links', () => {
    expect(ticketPictures(null, undefined)).toEqual([]);
    expect(ticketPictures('', 'words, and a [link](/issues/AER-1)')).toEqual([]);
  });
});

describe('picturesOffOptions', () => {
  const pictures = [
    { id: 'a', name: 'A' },
    { id: 'b', name: 'B' },
  ];
  const option = (picture?: string | null) => ({ label: `o ${picture}`, detail: null, recommended: false, picture });

  it('keeps the pictures no option shows', () => {
    expect(picturesOffOptions(pictures, [option('a'), option(null)])).toEqual([{ id: 'b', name: 'B' }]);
    expect(picturesOffOptions(pictures, [option('a'), option('b')])).toEqual([]);
  });

  it('keeps them all where no option has one, and none where there are none', () => {
    expect(picturesOffOptions(pictures, [option()])).toEqual(pictures);
    expect(picturesOffOptions(pictures, null)).toEqual(pictures);
    expect(picturesOffOptions(undefined, [option('a')])).toEqual([]);
  });
});

describe('pictureStep', () => {
  it('steps with the arrows and stops at either end', () => {
    expect(pictureStep('ArrowRight', 0, 2)).toBe(1);
    expect(pictureStep('ArrowLeft', 1, 2)).toBe(0);
    expect(pictureStep('ArrowLeft', 0, 2)).toBeNull();
    expect(pictureStep('ArrowRight', 1, 2)).toBeNull();
    expect(pictureStep('Enter', 0, 2)).toBeNull();
  });
});
