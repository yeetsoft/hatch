---
title: Holiday looks
section: Concepts
order: 100
summary: The days when the bar dresses up, the quiet looks for observances, what a look leaves alone, and how to try one.
---

On some days of the year Hatch wears a holiday look. It comes on and goes off
by itself, with nothing to reload.

Four winter days are on out of the box. Seven observances, the days of
remembrance among them, have a quiet look that is **off until switched on**.

## What a look changes

A winter look changes:

- The top bar: its two colours and its glow.
- The egg in the bar, which gets a costume.
- Three column heads on the board, which wear a small icon where the colour dot stands,
  in the column's own colour. On Christmas Eve and Christmas Day they are a sack
  on the column just left of where code gets written, a sleigh on that column,
  and a present on each column that means shipped. On New Year's Eve and New
  Year's Day they are a clock, a rocket and a burst. With no look on, every
  column shows its dot.
- The **New** button on the bar.
- The paper: the page ground, the cards, the text, the muted text and the lines.
  Each takes a slight tint. Printing keeps the house paper.

A quiet look, for an observance, changes less:

- The top bar: its two colours and its glow.
- The egg in the bar, in a warm white, with a small emblem beside it.
- The **New** button on the bar.

It has no costume and no paper tint. The paper stays as it was, whether that is
the house's or your own.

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

The observances are off until switched on:

| Look | Day | Id | Emblem |
| --- | --- | --- | --- |
| Martin Luther King Jr. Day | Third Monday of January | `mlk-day` | A dove |
| Presidents' Day | Third Monday of February | `presidents-day` | A star |
| Memorial Day | Last Monday of May | `memorial-day` | A red poppy |
| Juneteenth | June 19 | `juneteenth` | A star and its burst |
| Labor Day | First Monday of September | `labor-day` | A wrench |
| Columbus Day / Indigenous Peoples' Day | Second Monday of October | `second-monday-of-october` | A leaf |
| Veterans Day | November 11 | `veterans-day` | A star on a ribbon |

## Forced colours

Where your system forces its own colours (Windows contrast themes, for one),
Hatch wears no look.

## Trying one

Add `?holiday=<id>` to the address of the board, the sign-in page or the API
docs, with an id from either table. The look goes on, and `holiday` comes off the
address. It lasts as long as the tab, on any day. An id that is in neither table
changes nothing.

Print pages and the theme tuner never wear a look.
