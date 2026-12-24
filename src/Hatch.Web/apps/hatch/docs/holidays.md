---
title: Holiday looks
section: Concepts
order: 100
summary: Four winter days when the bar and the page dress up, what a look leaves alone, and how to try one.
---

On four days of the year Hatch wears a holiday look. It comes on by itself and
goes off by itself, with nothing to reload.

## What a look changes

- The top bar: its two colours and its glow.
- The egg in the bar, which gets a costume.
- Three column heads on the board, which wear a small icon where the colour dot stands,
  in the column's own colour. On Christmas Eve and Christmas Day they are a sack
  on the column just left of where code gets written, a sleigh on that column,
  and a present on each column that means shipped. On New Year's Eve and New
  Year's Day they are a clock, a rocket and a burst. With no look on, every
  column shows its dot.
- The **New** button on the bar.
- A texture under the whole bar: stars, a string of lights or confetti. New
  Year's Day has none.
- A picture just left of the bar's right-hand group: a sleigh, a tree and
  presents, fireworks or a low sun. It shows only where the bar has free space,
  so a phone does not draw it.
- The paper: the page ground, the cards, the text, the muted text and the lines.
  Each takes a slight tint. Printing keeps the house paper.

## What it never does

- It never moves a colour with a meaning: primary, danger, success, warn,
  issue types, column colours, the usage ramp or the chart series.
- It changes no word.
- It moves nothing. Every control stays where it was.

## The days

The day is the local date in your browser, and a look changes at your midnight.

| Look | Day | Id |
| --- | --- | --- |
| Christmas Eve | December 24 | `christmas-eve` |
| Christmas Day | December 25 | `christmas-day` |
| New Year's Eve | December 31 | `new-years-eve` |
| New Year's Day | January 1 | `new-years-day` |

## Forced colours

Where your system forces its own colours (Windows contrast themes, for one),
Hatch wears no look.

## Trying one

Add `?holiday=<id>` to the address of the board, the sign-in page or the API
docs, with an id from the table. The look goes on, and `holiday` comes off the
address. It lasts as long as the tab, on any day. An id that is not in the table
changes nothing.

Print pages and the theme tuner never wear a look.
