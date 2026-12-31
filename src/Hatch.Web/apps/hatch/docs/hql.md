---
title: HQL
section: Reference
order: 35
summary: The Hatch Query Language - ask search for exactly the issues you mean, with and, or, not and brackets.
---

HQL, the Hatch Query Language, is how a caller asks `GET /api/search` for
exactly the issues it means. Search by words and five filters only combines
with "and"; a query can say "epics or stories", "everything not in Done" and
"issues with no parent".

```
type = epic and project = AER
type = bug or type = task and project = AER
under = AER-1 and status not in (done, "in progress") and parent is not empty
type = bug and text ~ timeout and not title ~ flaky
```

The first lists the epics of project AER. The second lists every bug, and the
tasks of AER - `and` binds tighter than `or`. The third lists what hangs
anywhere under AER-1, bar what stands in Done or In Progress, and has a parent.
The fourth lists the bugs that mention a timeout anywhere, bar those with
"flaky" in the title.

Send it as `q`, and search reads it as a query because it is one:

```
GET /api/search?q=type = epic and project = AER
```

`mode` says how `q` is read: `auto` (the default, and what a blank `mode`
means), `text` or `hql`. [How search decides](#how-search-decides) says what
`auto` does. Any other `mode` is a `400`:
`a mode is auto, text or hql - not "x"`.

## How search decides

One search box takes both languages. With no `mode`, search reads `q` as a
query when it parses as one and every field it names is a field. Otherwise it
reads `q` as words, as search always has. The answer says which, in `readAs`
(`hql` or `text`; null when `q` is blank, since nothing was read). A query may
end in an [`order by`](#ordering-hits), or be one alone (`order by due`); under
`auto` its fields must be ones that sort, and `order by colour` is words.

Where `q` is read as words although it opens like a query, the answer also
carries `hqlHint`: the sentence `mode=hql` would refuse the same `q` with. A
`q` opens like a query when it starts with a word and then `=`, `!=`, `<`,
`<=`, `>`, `>=`, `~` or `!~`; or with a field and then `in`, `not in`,
`is empty` or `is not empty`. Any other words have no hint.

| `q` | Read as | `hqlHint` |
|---|---|---|
| `drill garage` | `text` | null |
| `AER-12` | `text` | null |
| `what is the merge train` | `text` | null |
| `type = epic` | `hql` | null |
| `type = bug order by created asc` | `hql` | null |
| `order by due` | `hql` | null |
| `order by colour` | `text` | null |
| `TYPE = Epic AND project = aer` | `hql` | null |
| `type = epic and` | `text` | `column 16: a field is missing at the end of the query` |
| `typ = epic` | `text` | `column 1: typ is not a field - the fields are ...` |
| `type = epik` | a `400`, as `mode=hql` answers | |
| `type < epic` | a `400`, as `mode=hql` answers | |

Two things decide it, and they differ on purpose:

- **A name that is not a field falls back to words.** `e = mc2` is a search for
  `e` and `mc2`, with a hint saying `e` is not a field.
- **A bad value, or an operator the field does not take, is refused.**
  `type = epik` was meant as a query, and a search for the words "type" and
  "epik" would say nothing useful.

A `q` of more than 1,000 characters is read as words, not refused. If it opens
like a query, `hqlHint` is the sentence for it being too long.

The hint is told without reading a row, so it names the shape of the first
problem: an unknown field, or an operator the field does not take. Where an
earlier clause's value is also bad, `mode=hql` names that value, and the hint
names the shape.

To force a reading, send `mode`:

- `mode=text` reads any `q` as words. `readAs` is `text` and `hqlHint` is null.
- `mode=hql` reads any `q` as a query, and refuses it as
  [below](#what-is-refused) where it is not one. `readAs` is `hql` and
  `hqlHint` is null.

## How a query is built

A query is clauses joined by `and`, `or` and `not`, with brackets to group.
`not` binds tightest, then `and`, then `or`:

| Written | Read as |
|---|---|
| `a = 1 or b = 2 and c = 3` | `a = 1 or (b = 2 and c = 3)` |
| `not a = 1 and b = 2` | `(not a = 1) and b = 2` |
| `not (a = 1 or b = 2)` | the issues neither says |

A clause is a field, an operator and a value: `type = epic`. A list takes
brackets and commas: `type in (epic, story)`.

Keywords, field names and values are read in any case: `TYPE = Epic AND NOT
project IN (aer)`. A value is a bare word or a quoted one. A bare word is
letters, digits and `-` `_` `.` `:` `+`, so a key (`AER-12`) needs no quotes.
A quoted value takes either quote, `"To Do"` or `'To Do'`, and a backslash
escapes the quote inside it. A keyword is not a bare value: write `"in"`, not
`in`.

Every clause is true or false for every issue, never unknown. So `!=` lists
exactly the issues `=` leaves out, and `not in` exactly those `in` leaves out
- `parent != AER-1` lists the issues with no parent too.

The route's other parameters still apply, by "and": `projectId`, `type`,
`statusId`, the four date bounds, `limit` and `offset`. `total` counts every
match. A blank `q` is the whole list. For the order of the hits, or to set it
yourself, see [ordering hits](#ordering-hits).

## Operators

The language has twelve:

| Operator | Reads |
|---|---|
| `=` and `!=` | is, and is not, this one |
| `in (a, b)` and `not in (a, b)` | is, and is not, one of these |
| `is empty` and `is not empty` | has nothing, and has something, in the field |
| `<` `<=` `>` `>=` | before or after, or below and above in the field's own order - the five dates (below) and `priority` take these |
| `~` and `!~` | has these words, and does not - `text` and `title` take these |

The parser reads all twelve. A field takes only the ones it makes sense of,
and refuses the rest in a sentence naming the ones it does take.

## Fields

### The issue and where it stands

| Field | What it reads | Value | Takes |
|---|---|---|---|
| `key` | The issue's own key | `AER-12` | `=` `!=` `in` `not in` |
| `project` | The project it is in | The project's key, `AER` | `=` `!=` `in` `not in` |
| `type` | Its type | `ambition`, `epic`, `reflection`, `story`, `task` or `bug` | `=` `!=` `in` `not in` |
| `category` | Its own [category](issues#category), not its type | `feature`, `bug` or `none`, in any case | `=` `!=` `in` `not in` |
| `status`, also `column` | The column it stands in | A column's name | `=` `!=` `in` `not in` |

A column's name matches on its letters and digits alone, as `hatch move`
reads one: `todo`, `To-Do` and `"to do"` are one column. Where two columns
share a name that way, an issue in either matches.

### Where it hangs

| Field | What it reads | Value | Takes |
|---|---|---|---|
| `parent` | The issue directly above it | A key | `=` `!=` `in` `not in` `is empty` `is not empty` |
| `under` | Any issue above it, at any depth | A key | `=` `!=` `in` `not in` |

`under = AER-1` lists what `GET /api/issues?ancestorKey=AER-1` lists: every
issue below AER-1, and not AER-1 itself.

### People

| Field | What it reads | Value | Takes |
|---|---|---|---|
| `assignee` | Who the issue's card names as holding it | A person's or a key's name, or `me` | `=` `!=` `in` `not in` `is empty` `is not empty` |
| `creator` | The name the issue was filed under | A name, or `me` | `=` `!=` `in` `not in` |

```
assignee = me and closed is empty
assignee = me and status not in (done)
assignee in (ada, cron) or creator = bram
assignee is empty and type = bug
```

A name is read in any case, and is quoted where it holds a space:
`assignee = "Night Shift"`.

`me` is the caller: the person signed in, or the key. `assignee = me` lists
the caller's issues, and `creator = me` compares the caller's name. A bare
`me` and a quoted `"me"` read alike, so nobody called me can be named.

`assignee` names a person or a key, as `GET /api/assignees` lists them. Where a
person and a key share a name, the clause means both. A name nobody on that
list has is refused. `assignee != ada` lists exactly the issues
`assignee = ada` leaves out, the unassigned ones included.

`assignee is empty` lists the issues whose card shows nobody. That is an issue
never assigned, and also one assigned to a person who has been deleted or a key
that has been revoked, since the card shows nobody for those too. A todo held
by a key counts as held only while the key still reaches the todo's list.
`assignee is not empty` is what it leaves out.

`creator` compares the name the issue was filed under, as the card's
`createdBy` shows it. A name that filed nothing lists nothing and is not
refused: whoever filed an issue may be long gone.

### Where it came from

| Field | What it reads | Takes |
|---|---|---|
| `contribution` | Whether the issue carries a record of coming from outside | `is empty` `is not empty` |
| `question` | Whether the issue holds a question nobody has answered | `is empty` `is not empty` |

```
contribution is not empty
contribution is empty
contribution is not empty and closed is empty
```

`contribution is not empty` lists every issue with a contribution record, and
`contribution is empty` every issue without one. The first is the board's
**Contributions** filter at **Alone**, and the second is **Hidden**. The last
example lists the outside work still open. The field takes no value, so
`contribution = x` is refused.

```
question is not empty
question is empty
assignee = me and question is not empty
```

`question is not empty` lists every issue holding a question nobody has
answered, and `question is empty` every issue that holds none. The first reads
a question by the rule the board's **Needs a person** uses for its questions: a question a person has answered
does not count, nor one on an issue in a deferred column, nor a look back on an
issue a person closed; a question only a program has answered still counts. The
last example is a morning query for what waits on you. The field takes no value,
so `question = x` is refused. An epic is not grouped with its stories here: the
field is per issue, so Search may list more issues than the board's **Needs a person**
count.

### Dates

| Field | What it reads |
|---|---|
| `created` | When the issue was made |
| `updated` | When the issue was last written to |
| `closed` | When it was closed; empty while it is open |
| `ready` | The date it becomes ready; empty if none was set |
| `due` | The date it is due; empty if none was set |

Each takes `=` `!=` `<` `<=` `>` `>=` `is empty` and `is not empty`. `in`,
`not in`, `~` and `!~` are refused on a date.

A value is one of four things:

| Value | Reads as |
|---|---|
| A date, `2026-12-01` | That whole day, in UTC |
| An instant, `2026-12-01T17:00:00Z` | That moment, exactly. Any form a due date takes is read; one with no offset is UTC |
| `today` | The current day in UTC, as a date |
| A time before now: `-12h`, `-7d` or `-2w` | The moment that many hours, days or weeks before the request, exactly |

A date is the whole day in UTC, as `createdFrom` and its siblings read one:

| Written | Lists the issues |
|---|---|
| `created = 2026-12-01` | made during that day |
| `created >= 2026-12-01` | made from the start of that day |
| `created <= 2026-12-01` | made through the end of that day |
| `created > 2026-12-01` | made after the end of that day |
| `created < 2026-12-01` | made before the start of that day |

So `created >= 2026-12-01 and created <= 2026-12-07` lists what
`createdFrom=2026-12-01&createdTo=2026-12-07` lists, and the same for `closed`.
An instant and a time before now are compared exactly, with no day around them.
The reader's own time zone is never consulted.

An empty date matches no comparison but `!=`: `closed is empty` lists the open
issues, and so does `not (closed >= 2026-12-01)`. `created` and `updated` are
never empty, so `created is empty` lists nothing and `created is not empty`
lists everything.

`updated` moves on any write to the issue - a title, a column, a comment, an
assignee - so it is when somebody last touched it, not when its description
last changed.

```
due < today and closed is empty
updated < -30d and status != done
created >= -2w
```

The first lists the open issues that are overdue. The second lists what
nobody has touched in thirty days and is not in Done. The third lists what
was made in the last two weeks.

### Words

| Field | What it reads | Value | Takes |
|---|---|---|---|
| `text` | Everything search reads: the title, previous titles, the description, the Specification, comments and the work log | Words, `drill garage` | `~` `!~` |
| `title` | The current title alone | Words, `flaky` | `~` `!~` |

`text ~ "drill garage"` lists the same issues, with the same total and in the
same order, as `q=drill garage` with `mode=text`. `!~` lists exactly the issues
`~` leaves out, and the other operators are refused: `text = x` is a `400`.

The words are read as the search box reads them. Each is the start of a word,
all of them must be present, and case and punctuation are ignored, so `"DRILL,
gar"` finds a drill in the garage. At most 8 words are read, from the first 200
characters. A value with no letter or digit in it is refused.

A reader finds through a comment or a work-log entry only what they could read
there, as in search by words.

### How urgent it is

| Field | What it reads | Value | Takes |
|---|---|---|---|
| `priority` | The level the issue runs at | `paused`, `economy`, `low`, `normal`, `expedited` or `emergency` | `=` `!=` `<` `<=` `>` `>=` `in` `not in` |

`priority` is the level the issue's card shows: its own, or the one it takes
from an issue above it. The six values run lowest to highest, as listed, so
`priority >= expedited` lists the issues at expedited and at emergency, and
`priority < normal` those at low, economy and paused. A bound with no level
beyond it, `priority > emergency`, lists nothing. `priority != normal` lists
exactly the issues `priority = normal` leaves out.

`inherit` is not a value: it is a setting an issue can hold, and every issue
runs at one of the six. For the same reason `priority is empty` is refused.

## Ordering hits

`order by` comes last in a query, and may be the whole query: `order by due`
lists every issue, soonest due first. It takes one to three fields, separated
by commas, each followed by `asc` or `desc` - `asc` where neither is written:

```
type = bug order by created asc
order by due
order by status, created desc
```

Seven fields sort: `key` (the project's key, then the number), `created`,
`updated`, `closed`, `ready`, `due` and `status` - `column` is `status` here
too, as it is among the fields above. An issue with an empty date sorts last,
whether the field reads ascending or descending. Ties break the same way every
time - after the fields named, newest made first, then by id - so a page never
repeats or skips a hit.

`order by` is written as two words, with any whitespace between them, read in
any case; `order` and `by` on their own are still ordinary words, so `title ~
order` and `order = x` read as they did before.

With `order by`, the best-match order below does not apply, even where the
query also holds a `~` clause; without it, the order is exactly what it was
before this.

## The order of hits

A query with no `~` clause lists newest first, as a search with no words does:
by closed date, or created where still open.

A query with a `~` clause that no `not` holds lists the best match first. The
rank is the issue's own, against the words of every such clause, joined by
"or". Ties break as they do in search by words: closed ahead of open, then
newest closed, then newest made. `!~` counts as under a `not`, so a clause that
only leaves issues out never ranks, and nor does one inside `not (...)`.

Each hit's `matched` says where those same words were found, and is empty for a
query with no such clause. Neither of these apply where the query ends in an
`order by`: see [ordering hits](#ordering-hits).

## What is refused

A query that cannot be read is a `400` with one sentence - under `mode=hql`
always, and under `auto` where it parses as a query of fields but a value or an
operator is wrong. (A `q` that does not parse, or names no field, is words under
`auto`: its sentence is the `hqlHint`.) It opens with the
column in `q` it is about, counted from 1, then says what was expected or what
is allowed:

| Query | Sentence |
|---|---|
| `type =` | `column 7: a value is missing after =` |
| `drill garage` | `column 7: an operator is missing after drill - use one of ...` |
| `type = "epic` | `column 8: the " opened here is never closed` |
| `(type = epic` | `column 13: a bracket is opened and never closed` |
| `type in ()` | `column 10: a list needs at least one value` |
| `colour = red` | `column 1: colour is not a field - the fields are key, project, ...` |
| `type = epik` | `column 8: an issue is one of ambition, epic, ... - not "epik"` |
| `type = todo` | the same sentence: a todo is not a board type |
| `status = nowhere` | `column 10: there is no column "nowhere" - the columns are ...` |
| `project = ZZZ` | `column 11: there is no project ZZZ` |
| `parent = ZZZ-1` | `column 10: there is no ZZZ-1` |
| `type < epic` | `column 6: type does not take < - it takes =, !=, in, not in` |
| `assignee = nobody` | `column 12: nobody is called "nobody"` |
| `assignee = me`, where the caller is not live | `column 12: there is nobody to be me` |
| `creator is empty` | `column 9: creator does not take is empty - it takes =, !=, in, not in` |
| `contribution = x` | `column 14: contribution does not take = - it takes is empty, is not empty` |
| `question = x` | `column 10: question does not take = - it takes is empty, is not empty` |
| `text = x` | `column 6: text does not take = - it takes ~, !~` |
| `text ~ "!!"` | `column 8: words need a letter or a digit - "!!" has none` |
| `order by` | `column 9: order by is missing a field` |
| `order created` | `column 7: to sort, write order by` |
| `order by created sideways` | `column 18: sideways is not a direction - write asc or desc` |
| a fourth field | `column N: order by takes at most 3 fields` |
| `order by colour` | `column 10: colour is not a field that sorts - the fields that sort are key, created, ...` |
| `priority = urgent` | `column 12: a priority is one of paused, economy, low, normal, expedited, emergency - not "urgent"` |
| `priority = inherit` | `column 12: inherit is a setting, not a level - an issue runs at one of paused, ...` |
| `priority is empty` | `column 10: priority does not take is empty - it takes =, !=, <, <=, >, >=, in, not in` |

A reader finds nothing they could not find before. A project or an issue
beyond the reader's scope is refused with the sentence a missing one gets.

A query is at most 1,000 characters, 50 clauses, and 100 values in a list, and
brackets and `not`s nest at most 32 deep; one past a limit is refused, and the
sentence names the limit.

See [the API reference](api-reference#search-the-plan-and-assignees) for the
route and its other parameters.

## The Search page

The Search page's one box takes either language, the way the route does: type
`type = epic and project = AER` and it lists that project's epics; type plain
words and it searches as it always has. The page parses none of it - the
route decides, and the page shows what it decided.

Under the box, a line says how the query was read: **Read as HQL.** or
**Read as words.** It is not drawn for an empty box, unless the board sent the
search (below). Where the answer carries
an `hqlHint`, that sentence follows on the same line, so a person who meant
HQL sees what stopped it. A query the route refuses shows the route's
sentence instead, and no table of hits.

The box keeps what was typed, spaces at either end included, however long the
person pauses. The address and the query carry it trimmed, since the route
skips those spaces anyway, so a space typed at the end of the box writes
nothing and runs no search. Back, and a link opened with its own `q`, still
put that `q` in the box.

Beside the box, a control named **Read the box as** offers three choices -
**Auto**, **Text** and **HQL** - and Auto is the default. The choice lives in
the address as `mode=text` or `mode=hql`; Auto writes nothing, a `mode` that
is neither reads as Auto, a pasted link reproduces the choice, Back undoes a
change of it, and **Reset** clears it along with everything else. The filters
beside the box still apply, combined with the query by "and". An **About
HQL** link beside the control opens this page.

The board's **Open in Search** arrives at `/search?q=…&from=board`, with one
`left=` for each part of the board's filter that Search cannot ask: only
`needs-person`. The reading line then ends with
**Carried from the board.**, and says what stayed behind and why, so a search
that came from the board reads **Read as HQL. Carried from the board.** With an
empty `q` (only **Needs a person** was set) that sentence stands alone. Neither is a
filter: the first change to the search drops both, **Reset** included, while
turning **Bulk edit** on or off keeps them. Any other `left` is ignored.

Every hit has a tick, and a **Bulk edit** button on the results line turns on
the **Change** form above the table, so one edit can be applied to the ticked
hits (see [Import and bulk edit](issues#import-and-bulk-edit)). It puts `bulk=1` in
the address, which is not a filter and which **Reset** leaves alone. The
Find filters the old Bulk edit page had are the box's now: `parent = KEY` finds
what hangs directly under an issue, `under = KEY` everything below it at every
level, and `title ~ "words"` a title's words. The page parses none of it.

**Download CSV**, beside **Bulk edit** on the results line, saves every match of
the search as one file, `issues-<date>.csv`, whatever is ticked and however many
pages are loaded. A script with a key can pull the same file from
`GET /api/search.csv` with the same `q`; see
[the API reference](api-reference#search-the-plan-and-assignees).

[The console](the-board-and-its-columns#the-console)'s **Search everything**
row carries what was typed to this box verbatim, so a query typed there opens
Search read the same way.
