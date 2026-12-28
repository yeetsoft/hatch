---
title: Holiday looks
section: Concepts
order: 100
summary: The days when the bar dresses up, the quiet looks for observances, who chooses which days, what a look leaves alone, and how to try one.
---

On some days of the year Hatch wears a holiday look. It comes on and goes off
by itself, with nothing to reload.

Ten days are on out of the box: four in winter, then Valentine's Day, St. Patrick's Day, Easter, July 4, Halloween and
Thanksgiving. Seven observances, the days of remembrance among them, have a quiet look that is **off until switched on**.

## What a look changes

A full look changes:

- The top bar: its two colours and its glow.
- The egg in the bar, which gets a costume.
- Three column heads on the board, which wear a small icon where the colour dot stands,
  in the column's own colour. On Christmas Eve and Christmas Day they are a sack
  on the column just left of where code gets written, a sleigh on that column,
  and a present on each column that means shipped. On New Year's Eve and New
  Year's Day they are a clock, a rocket and a burst. On Valentine's Day they are an envelope, an arrow and a heart. On St. Patrick's Day they are a
  shamrock, a rainbow and a pot of gold. On Easter they are a basket, a rabbit and a chick. On July 4 they are a
  sparkler, a rocket and a burst. On Halloween they are a cauldron, a broomstick and a sweet. On Thanksgiving they
  are an acorn, a falling leaf and a pie. With no look on, every column shows its dot.
- The browser tab's icon, on the board and the sign-in page: the blue egg in the
  same costume. July 4 and Halloween keep their own shell in the tab, because a
  flag on a blue egg and a pumpkin on a blue egg do not read.
- Your phone's status bar, which takes the top bar's colour.
- The **New** button on the bar.
- A texture under the whole bar: stars, a string of lights, confetti, hearts and small letters, shamrocks, grass and tiny eggs, white
  stars on July 4, small bats on Halloween or falling leaves on Thanksgiving. New Year's Day has none.
- A picture just left of the bar's right-hand group: a sleigh, a tree and
  presents, fireworks, a low sun, an arrow through a heart beside a sealed letter, a rainbow coming down to a pot of gold,
  painted eggs in the grass, a string of bunting, a moon and bats, or pumpkins and leaves. It shows only where the bar
  has free space, so a phone does not draw it.
- The paper: the page ground, the cards, the text, the muted text and the lines.
  Each takes a slight tint. Printing keeps the house paper.

The icon files, the installed app's icon, [Peck](peck.md) and the API docs keep
their own icon.

A quiet look, for an observance, changes less:

- The top bar: its two colours and its glow.
- The egg in the bar, in a warm white, with a small emblem beside it.
- Your phone's status bar, which takes the top bar's colour.
- The **New** button on the bar.

It has no costume and no paper tint, so the browser tab keeps its own icon. The paper stays as it was, whether that is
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
| Valentine's Day | February 14 | `valentines-day` |
| St. Patrick's Day | March 17 | `st-patricks-day` |
| Easter | Easter Sunday | `easter` |
| Independence Day | July 4 | `independence-day` |
| Halloween | October 31 | `halloween` |
| Thanksgiving | Fourth Thursday of November | `thanksgiving` |

The egg's costume on each of the three:

| Look | The egg |
| --- | --- |
| Independence Day | Stars on a blue cap, stripes on the shell. |
| Halloween | An orange jack-o'-lantern. The crack is its lid. |
| Thanksgiving | A turkey's face, in front of a fan of six feathers. |

## Who chooses

The installation chooses which holidays it keeps, and every browser that uses
it follows on its next load. An admin sets it through the API, `GET` and
`PATCH /holidays`, until the Settings page has a place for it; see
[Holidays](api-reference#holidays).

- A celebration is on until an admin switches it off. An observance is off
  until an admin switches it on.
- An admin can also turn every look off. Their choices are kept for when they
  turn looks back on.
- A browser's first visit shows the house look for a moment: it has not yet
  heard what the installation chose. After that it dresses from the last
  answer it heard, from the first frame.
- The sign-in page and the API docs use what this browser last heard, since
  they cannot ask.
- A change reaches a page the next time it loads. A page already open keeps
  what it was wearing.
- An id that Hatch has no look for is kept and changes nothing on screen.

The observances, which are off until an admin switches them on:

| Look | Day | Id | Emblem |
| --- | --- | --- | --- |
| Martin Luther King Jr. Day | Third Monday of January | `mlk-day` | A dove |
| Presidents' Day | Third Monday of February | `presidents-day` | A star |
| Memorial Day | Last Monday of May | `memorial-day` | A red poppy |
| Juneteenth | June 19 | `juneteenth` | A star and its burst |
| Labor Day | First Monday of September | `labor-day` | A wrench |
| Columbus Day / Indigenous Peoples' Day | Second Monday of October | `second-monday-of-october` | A leaf |
| Veterans Day | November 11 | `veterans-day` | A star on a ribbon |

## The Holidays page

Open **Manage**, then **Holidays**. The page has three cards.

**Holiday looks** is the switch for the whole installation. Off keeps every
choice below and puts no look on any page. Someone who is not an admin reads it
as a sentence, `Holiday looks are on.`, with `Only an admin can change this.`
under it. The server refuses their write as well.

**Today** appears only on a day with a kept look. It says the look is on until
midnight by this browser's clock. Where you switched looks off in the gear, it
says that instead. On an ordinary day there is no card.

**The year** lists every holiday that has a look, the soonest first. Each row
shows:

- the look's colours and egg, drawn small;
- the name, and whether it is a **Celebration** or an **Observance** (a quiet
  look, off until an admin switches it on);
- the rule that finds its day, such as `Fourth Thursday of November`;
- when it next falls, as `Today`, `Tomorrow` or `In 52 days`, with the date;
- **Try it on**, and a switch.

An admin presses a switch and the page says `Saved`. If the save fails, the
switch goes back and the reason is written at the top of the page. **All on** and
**All off** set every holiday in the list. **Defaults** forgets every choice, so
celebrations are on and observances are off again. Someone who is not an admin
sees the word On or Off in place of each switch.

The choice is the installation's, but the day is each browser's own. A person in
another time zone sees the look change at their own midnight.

**Try it on** puts that look on this tab at once, on any day. The look stays
through the board and back, and ends with the tab. The Today card then says which
look it is, and **Take it off** ends it. Nobody else sees it and nothing is
saved, so anybody can use it, admin or not. It works the same way as
`?holiday=<id>`, below.

## Forced colours

Where your system forces its own colours (Windows contrast themes, for one),
Hatch wears no look.

## Trying one

Add `?holiday=<id>` to the address of the board, the sign-in page or the API
docs, with an id from either table. The look goes on, and `holiday` comes off the
address. It lasts as long as the tab, on any day, and even where the
installation has looks off. An id that is in neither table
changes nothing.

Print pages and the theme tuner never wear a look.

## Switching looks off

If you would rather Hatch stayed plain, open the gear and switch off
**Holidays**. It is the line under Random. The page loses its look at once, with
no reload, and switching it on puts the look back.

The note at the far end of the line says where things stand:

| The note says | When |
| --- | --- |
| **Christmas Eve** today | The switch is on and today has a look. The name is in bold. |
| Next: New Year's Eve, Dec 31 | The switch is on and today is an ordinary day. It names the next day that has a look. |
| Off in this browser | The switch is off. |
| Trying on **New Year's Eve** | A look is being tried (see above). A **Take it off** button comes with it. |

**Take it off** ends the try-on at once and shows what today really is. The
switch keeps whatever answer it had.

The switch is kept in this browser, and every Hatch page at the same address
shares it: switch it off on the board and the API docs open plain. A tab already
open follows on its next load. It is never sent to the server, so it is yours
alone, and clearing the browser's site data puts it back on.

A holiday with no look is never named. Where no holiday that has a look is kept,
and no look is being tried, the line is not drawn at all.
