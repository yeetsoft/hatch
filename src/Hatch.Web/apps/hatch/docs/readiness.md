---
title: Portfolio
section: Concepts
order: 28
summary: What an area is, what a readiness level means, and the scale every install shares, from level 1 to level 9.
---

The screen was called Readiness before it was called Portfolio. An old `/readiness` link still opens it, on the same view, with its query kept.

A project holds many [capabilities](ambitions#capabilities), and a list of them does not say how ready the product is. Readiness answers that. A person shapes a project into **areas**, such as *Alerts* or *Billing*, puts each capability in one of them, and says at which **level** of a nine-step scale it is proven. This page says what an area is and what the levels mean. The scale is the same on every install.

## Areas

An area is a named group of a project's capabilities. It has a name of one line, up to 60 characters, and an optional summary of up to 300. A name is unique in its project, however it is cased and wherever the area sits.

- **One level deep.** An area can sit under another, so *Email alerts* can sit under *Alerts*. An area under another takes none under it. Off the chart it is named with the one above it first: *Alerts › Email alerts*.
- **In order.** Areas that share a parent have a position, 1 to n. A person puts them in the order they want.
- **Nothing rolls up.** Each area counts its own capabilities and is read on its own. An area with others under it does not add theirs.
- **A capability sits in at most one area, at a level from 1 to 9.** It has a level exactly when it has an area. A capability an ambition drives can be placed in an area and keeps its ambition.
- **A person shapes them.** A person adds, renames, moves, orders and removes areas, sets goals and notes, and places capabilities. An agent's key reads every area, may add an area and rename one (see [Adding and arranging areas](#adding-and-arranging-areas)), may record a verdict on a capability in one and may [post numbers](#numbers-on-an-area) on one, and is refused the rest of the area itself. An area that holds a capability, or has an area under it, cannot be removed.
- **A key may draft above the goal.** A key may add a capability to an area, edit its words or name, move it, take it out of the area and remove it, wherever every level the write touches is above the area's goal. Where the area has no goal, any level is allowed. At or below the goal it is refused with `403` and one sentence naming the area and the goal, such as *TRL 4 is within Billing's goal of TRL 6, so writing there is a person's call, not an agent's*, and nothing is written. A move is checked at both ends. A person is never refused, and a key's verdict never is. A capability an ambition drives also keeps the ambition's own rule.

[The API reference](api-reference#areas-and-placement) lists the routes.

## Numbers on an area

A number is what something read on one day, posted on an area: *visits* on 22 December was 412. It has a **name**, a **day** and a **value**, and Hatch keeps one value for each area, name and day. Posting the same three again replaces it.

Whoever holds a number posts it, a person or an agent's key, one at a time or up to 1,000 in one call. Hatch never fetches numbers from anywhere. It records who posted each one and when. A number never moves an area's level.

- **The name** is 1 to 40 lower-case letters, digits and hyphens, and starts with a letter: `visits`, `sign-ups`.
- **The day** is written `YYYY-MM-DD`, from 400 days before today to tomorrow, in UTC.
- **The value** is a number, which may be negative, with at most 15 digits before the point and 4 after.

**A project holds at most ten different names**, counted over every number it holds, on every area. A post that would add an eleventh is refused, and the refusal names the ten. Removing an area removes its numbers.

**Hatch keeps a value for 400 days.** Once a value's day is more than 400 days before today, in UTC, Hatch drops it, once a day. A name whose last value goes frees its slot.

**To free a slot sooner, remove a name.** `DELETE /api/projects/{id}/numbers/{name}` removes every value of that name in the project, on every area, and answers how many went. It cannot be undone, so Hatch records who did it on the project.

**A shaping session reads them too.** [The shaping read](api-reference) carries the area's numbers, the same figures, so a session drafting the next levels can see how the product is doing.

**The readiness read carries each area's latest numbers.** For each name, it gives the latest day the area has a value for, that value, and the values 7 and 28 days before that day. An earlier value is read on exactly its day. Where there is none, the read says so and does not take the nearest one before, which would make a trend out of a gap. An area's whole history can be read too.

[`hatch numbers`](cli-reference#numbers) reads, posts and removes them from the command line.

[The API reference](api-reference#areas-and-placement) says how to post and read them.

## What an area has cost

**The readiness read says what each area's work has cost so far, and what each project's work has cost in total.** It is the sum of the price of every session on that work, in US dollars: `cost.spentUsd`, with `cost.unpricedSessions` beside it.

- **What counts.** An area counts two kinds of issue, each with everything beneath it at any depth: every issue a climb filed for the area, open or ended, and every epic serving a capability placed in the area.
- **Counted once.** The issues are joined by id. An epic a climb filed that also serves the area's capabilities is one issue, and so is a story under two counted issues. Each session on it is counted once.
- **No roll-up into a parent area.** An area with areas under it counts its own work only, as its level does. An area nothing counts toward reads `0` and `0`.
- **Two areas, one issue.** An issue that two areas count is in both areas' figures. A project's figure is the same sum over all its areas' issues joined, so that issue counts once there.
- **Unpriced sessions.** A session with no price adds nothing to `spentUsd` and adds one to `unpricedSessions`, as an ambition's budget counts it.
- **Split by level.** An area's `cost.byLevel` lists `{ level, spentUsd, unpricedSessions }`, levels ascending, then the part with no level as `level: null`. The entries add up to the area's two totals. A project's `cost` has no split.
- **How a level is known.** An issue's level is that of the nearest issue, itself or above it, that a climb filed for this area. So a story under an epic filed at level 3 counts at 3, and an epic filed at level 4 under an issue filed at level 3 counts at 4, with everything beneath it.
- **No level.** `level: null` means no climb of this area filed the issue or anything above it. An epic that only serves the area's capabilities counts there. A level is never read off the capabilities an epic serves, so an issue filed for one area at level 3 that serves another area's capabilities counts at 3 in the first and under no level in the second.
- **Empty entries.** A level with no session has no entry. An area with no session has an empty list.
- **The figure ignores the reader's scope.** A session in a project the reader cannot see still counts toward the area. Only totals leave: no issue, key or title does.

It is worked out on each read from the rows it reads and stored nowhere. Only `GET /api/readiness` asks for it: the area's slot, the PDF and the Slack post do not carry it. It adds three statements, however many areas there are.

## What a level usually costs

**The readiness read says what reaching each level usually costs in a project: the median, over the areas that reached it in the last 90 days.** Each project carries `levelCosts`, `[{ level, medianUsd, areas }]`, levels ascending, and the answer carries `levelCostDays`, which is `90`, so a reader can say what window the medians cover.

- **The window.** The 90 days before the read, whatever `since` says. `since` moves with a person's last visit, and what a level usually costs should not move with it. A rise exactly 90 days back counts.
- **Which areas count toward a level.** An area counts toward level L where its level history rises to L or above inside the window. A rise is a row at L or above whose row before it was below L, and an area's first row is a rise from 0. An area that rose, fell and rose again in the window counts once. An area whose one row jumped from 2 to 4 counts toward 3 and toward 4, each with that level's own cost.
- **The figure for an area.** The area's `cost.byLevel` entry for L, all of it, including work done before the window.
- **Left out, never zero.** An area with no `byLevel` entry for L, because no climb filed work at L for it, is left out of L. It is not read as zero: an area that reached L before the project had a ladder would otherwise pull the median down. An entry that exists counts as it stands, so an area whose only sessions at L had no price reads `0`.
- **The median.** The middle figure, or the mean of the middle two where there is an even number, not rounded. `areas` is how many figures it was taken over. It is the median and not the mean so that one runaway product does not move what a level usually costs.
- **Empty entries.** A level no area counts toward has no entry. A project where no area rose in the window has an empty list.

It is worked out on each read from the level history and the cost split the read already loads, and stored nowhere. Only `GET /api/readiness` asks for it, as it does `cost`: the PDF and the Slack post do not carry it. It adds no statement.

## What a level is

Technology Readiness Level (TRL) is the public nine-step maturity scale NASA wrote for hardware and later said for software. The names below are the ones Hatch uses. The meaning and the proof are said for software, and the server sends the same words on every install.

A level is **proven**, never claimed. An area stands at a level when every capability written at or below it holds by its newest verdict. An area with nothing holding stands at level 0, *Not yet at level 1*, in the Concept stage. No capability is written at level 0.

## How a level is read

A person never types a level for an area, and nobody sets a floor under one. Hatch reads it, each time it is asked, from the capabilities in the area and their newest verdicts. A capability that stops holding lowers its area on the next read.

An area stands at the highest level where every capability written at that level or below holds, and something is written at that level or above. A level with nothing written is passed, so long as something is written above it. A capability that does not hold stops the area just below its own level, wherever else the area holds.

| The area's capabilities | Its level |
| --- | --- |
| None | 0 |
| One at level 7 that holds | 7 |
| At 4 and 5 that hold, and at 6 one that does not | 5 |
| At 3 one that cannot tell, and at 5 one that holds | 2 |
| One at level 1 that does not hold | 0 |
| At 2 and 6 that hold, and nothing between | 6 |

**A draft never raises a level.** A capability a key last placed is a draft. While its newest verdict is not *holds*, it cannot lift its area: an area that holds at 1 to 4, with nothing at 5 to 8 and a new draft at 9, still stands at 4. A draft can still hold an area down, as any capability that does not hold does, and the level's history gets no row for a draft that moved nothing. A person's placement of the same capability makes it count, and so does a verdict that holds. Editing a capability's words does not change who placed it. A capability from before this rule reads as placed by a person. Raising, lowering or clearing a goal moves no area's level.

A capability that has no verdict yet does not hold. An area under another is read on its own, and nothing rolls up from the areas beneath it. An area with areas under it and no capability of its own is a heading: it has no level.

**What stops the next level.** For an area that is stopped, the read names the lowest level written that does not hold and each capability written there that does not hold, with its state: it does not hold, it cannot be told, or it has not been checked. That is the level above the area's own, unless the levels between are empty: an area at 4 with a draft at 9 is stopped at 9. An area at level 9, or with nothing written above its level, has nothing stopping it.

**When it stopped holding.** For a capability that does not hold by its newest verdict, the read says when it stopped holding, where an earlier verdict held: the time of the first verdict after its newest holding one. A capability that never held has none.

[The API reference](api-reference#areas-and-placement) names the route, `GET /readiness`. At a terminal, [`hatch readiness`](cli-reference#readiness) prints this read.

## The four stages

Four **stages** group the nine levels into words a client already knows. A stage is a reading of the level, not a thing anyone sets.

| Stage | Levels | In one line |
| --- | --- | --- |
| Concept | 1 to 3 | An idea, or an early prototype outside the product. |
| Prototype | 4 and 5 | Built into the product and works, not yet proven at scale. |
| Beta | 6 | Works at full scale on real data, not yet hardened. |
| Live | 7 to 9 | Proven in production. |

## The nine levels

| TRL | Name | What it means for software | What proves it |
| --- | --- | --- | --- |
| 1 | Basic principles | A need is noticed and the idea behind meeting it is understood. Nothing is designed. | Written research or notes behind the idea. |
| 2 | Concept | How it would work is written down, as a design note or as capabilities with a way to check each. Nothing is built. | A written concept that says whether it is feasible and what it is worth. |
| 3 | Proof of concept | A spike shows the hard part works, on its own, outside the product, against a fake or a single real call. | Results that confirm the key prediction. |
| 4 | Works in the lab | The parts are built into the product and work together, passing automated tests against fakes or scripted services. The real setting is defined. | Passing tests against simulated services, and a definition of the real setting. |
| 5 | Works in a relevant setting | It runs end to end against real outside services and real data in a deployed test setting. Accuracy and cost at scale are not yet measured. | Results in realistic conditions, and what scaling up needs. |
| 6 | Shown in a relevant setting | Shown at full scale on real data in a setting like production, with known gaps in integration, automation or quality. | Full-scale results that match what was predicted. |
| 7 | Shown in operation | Runs in production for real users, wired into the live system and unattended, with most bugs removed. Access may still be limited. | Results from real operation. |
| 8 | Complete and qualified | Hardened and open to everyone it is for: security review, recovery drills, monitoring and documentation complete, acceptance passed. | Verification results and a formal sign-off. |
| 9 | Proven in operation | Has run at scale over time, with support in place and a track record behind it. | A record of successful operation over time. |

## A project's ladder

The scale above is the same for every project. A project's **ladder** says what each step means for that one product. It names and explains the nine levels. It never adds a level or takes one away, and it never reorders them.

A ladder has two parts, both optional:

- **`stages`** renames any of the four stages, `concept`, `prototype`, `beta` and `live`, in up to 40 characters each. The levels each stage covers stay as they are.
- **`levels`** says something about any of the levels `1` to `9`.

Each level takes these fields, all optional.

| Field | What it holds | What the board does with it |
| --- | --- | --- |
| `name` | The project's own word for the level, one line, up to 40 characters. | Stores it and hands it on. |
| `meaning` | What the level means here, up to 300 characters. | Stores it and hands it on. |
| `files` | What reaching for the level files: `none` (the default), `epic` or `ambition`. | An instruction to the board. A write is refused where no [playbook](playbooks) row could work what is named. |
| `design` | `true` where work towards the level is designed first. | An instruction to the board. A write is refused where no playbook row designs. |
| `preApproved` | `true` where work towards the level is approved in advance. | An instruction to the board. |
| `brief` | Markdown for whoever works towards the level, up to 8,000 characters. | Stores it and hands it on. |
| `capabilities` | Up to 20 standard capabilities, each a `statement` with an optional `name` and `howToTell`. | Stores them and hands them on. |

The board never reads the words of a ladder to decide anything. `files`, `design` and `preApproved` are the only instructions in one. Nothing files work from a ladder yet, so today they are checked and kept.

As YAML, a ladder that renames a stage and describes three levels reads:

```yaml
stages:
  concept: Ideas
levels:
  3:
    name: Shipped
    meaning: A minimal working page, live at its own address.
    files: epic
    preApproved: true
    brief: |
      What a page needs before it ships.
    capabilities:
      - name: Loads at its address
        statement: The page loads at its own address and draws without errors.
        howToTell: The address answers 200 and the browser console is clean.
  4:
    name: Featured
    files: epic
    design: true
    preApproved: true
  5:
    files: ambition
```

A project with no ladder, or a cleared one, reads the house scale, the level names and stages above. Where a project has a ladder, its level names and stage names are read in its areas, and the house words stand wherever it is blank:

- **The API.** [`GET /readiness`](api-reference#areas-and-placement) gives each area the ladder's names, and carries the ladder beside the project's areas, without its briefs and standard capabilities.
- **The Slack post** and **[`hatch readiness`](cli-reference#readiness).** Both say *Level* where a project without a ladder says *TRL*, even where the ladder renames nothing. A laddered area's line in Slack reads *Level 3 Shipped · Ideas*.
- **The Portfolio page and the [readiness file](#the-readiness-file).** Both read the ladder wherever they print a level's or a stage's name or meaning, and say *Level* where a project without a ladder says *TRL*, even where the ladder renames nothing. [The Portfolio page](#a-projects-ladder-on-the-page) and [the readiness file](#a-projects-ladder-in-the-file) say where.

What [putting a gap on the board](#goals) files keeps the house words.

An owner of the project writes its ladder, whole, with `PUT /api/projects/{id}/ladder`, as fields or as YAML. Anyone who can see the project reads it, and so does a key. A key may not write one. A faulty ladder is refused with every fault at once and nothing is written. A write says which version it was made from, so it cannot overwrite a change its writer has not read. An empty ladder clears it. Each change is kept, with the ladder before and after it. [The API reference](api-reference#projects) names the routes.

### Proposing a change to a ladder

A key never writes a ladder. A session that finds one wrong proposes a change, and an owner decides it.

- **Filing.** `POST /api/projects/{id}/ladder/proposals` takes a `reason`, the `basedOn` version the session read, the whole ladder as fields or as YAML, and the key of the ticket it is working if it has one. It is checked as an owner's write is, every fault at once. Filing changes nothing live. Where it names a ticket, that ticket gets a `ladder_proposed` event.
- **Reading.** `GET` lists the project's proposals, oldest first, the pending ones unless `?state=` says `approved`, `rejected` or `all`. Each carries the ladder proposed, the ladder before it, both as fields and as YAML, and the ticket's key and title. A key may read them.
- **Deciding.** Only an owner approves or rejects, one proposal at a time. A key and a person who is not an owner are refused. Approving checks the ladder again, since playbooks may have changed since it was filed, then writes it as an owner's write is. The version rises, and the change in the history names the approver and the proposal. Rejecting touches no ladder. Either one writes an event on the ticket, where it still exists.
- **Out of date.** A proposal is **out of date** while it is pending and the ladder has moved on from the version it was based on. That is worked out each time it is read, never stored. Such a proposal can only be rejected, and a session proposes again from the new version. A proposal is never filed already out of date, and one that changes nothing is refused.

From a terminal, a session makes two calls. The first reads the ladder, so it edits what is there. The second proposes the edited file, with the ticket it works:

```
hatch ladder --project PYC > ladder.yaml
hatch ladder propose --project PYC --reason "Name the four stages" --issue PYC-2590 ladder.yaml
```

The line the read says about the version goes to standard error, so the file holds the YAML alone. Both commands are in [the CLI reference](cli-reference#ladder). `hatch ladder proposals` lists what was proposed and where it stands. There is no command that writes a ladder or decides a proposal.

### Editing a ladder

A ladder is read and edited on its own screen, at `/projects/<id>/ladder`. It is not in the nav bar, since it is a setting of one project: reach it from the project dialog (**Manage**, **Projects**, **Edit**), whose **Ladder** part is a link to it, **Open the ladder**. A list has no ladder, and so no screen: the address says so.

The top of the screen names the project, says the version and who last changed the ladder and when (or that the project has none and reads the house scale), links back to Projects and to this section. Under it are three parts.

- **Stage names.** The four stages, each labelled with the levels it covers, which are fixed: *Levels 1 to 3, concept*, *Levels 4 and 5, prototype*, *Level 6, beta* and *Levels 7 to 9, live*. Each box has the house word in grey where it is blank, a count of its 40 characters, and its own **Save**. The nine levels and the four ranges are not offered to edit.
- **Levels.** Nine cards, level 1 first. A closed card shows the level's number, its name (the house name, in grey, where the ladder gives none), its meaning, what raising a goal to it files (*Files an epic, with design, pre-approved*) and how many standard capabilities it asks for. Pressing the card opens it. An owner then edits the name (40 characters), the meaning (300), what it files (nothing, an epic or an ambition), whether it is marked for design and pre-approved, the brief (8,000, plain text) and the capabilities, each with a name, a statement and how to tell, which can be added and removed. **Save level** writes that level alone: the other levels and the stage names go back as they were. What is typed in another level is kept, marked *(unsaved changes)*, across a save, a refusal and an approval.
- **Proposed changes.** See below.

**Saving.** Each save is made from the version the screen was read at. If the ladder changed since, the screen says so and offers **Reload**, and keeps what was typed. A refusal is shown where it was caused: a sentence that names a level opens that card and sits under it, one that names a stage sits under that box, and any other is at the top. Nothing is written, and nothing typed is lost. A project with no ladder says so, and the first save of any level or stage name writes its first ladder. **Clear the ladder**, below the levels, writes the empty one and says the project will read the house scale.

**Proposals.** Under the levels, oldest first, each pending proposal shows its author, when, its ticket where it names one, its reason, and a line for each stage name or level it would change (*Level 3: name Shipped to Featured, brief changed, 2 capabilities added*). The whole proposed ladder as YAML is in a disclosure that starts closed. **Approve** and **Reject** act at once, one proposal at a time; approving reads the ladder again, and keeps what was typed in a level. A proposal that is out of date says *the ladder has changed since this was proposed* and can only be rejected. A refusal shows on its proposal. With none pending the list says *Nothing is waiting.*

**Not an owner.** The same fields as text, the proposals with no buttons, and the line *Only an owner may change the ladder.*

On a phone the screen is one column with nothing wider than the window, and every button, link and card head is at least 44px tall.

## The Portfolio page

The Portfolio page, at `/portfolio`, is the second row of the Track menu on the nav bar, after Ambitions, and sits under Track behind the **Menu** button on a phone or a narrow window. It shows every area of the projects in the tab's scope, two ways, with a **Steer | Report** switch beside its title. **Steer**, which the page opens on, is a list with one row for each area. **Report** is one chart on the scale above, with what stops each one. The one thing stored for the page is when you last opened the report. The rest is read each time: the list from `GET /api/readiness/areas` and the chart from `GET /api/readiness`, as [the API reference](api-reference#areas-and-placement) lists them.

The address says which side is open: `view=report` is Report, and no `view` is Steer. A link that names an area, a pace or a since date and has no `view`, such as `/portfolio?area=12`, opens Report.

It follows the tab's project scope as Plan and Ambitions do. With one project in scope the page asks for that project alone. With several it reads the lot and keeps the ones in scope. A scope that holds no project gets one sentence, as the Ambitions page does.

### Steer

One row for each area, in the order the areas stand unless you [order them another way](#narrowing-and-ordering-the-list). An area under another is indented, and a screen reader hears *Email alerts, under Alerts*. With several projects in scope, each one's mark, key and name head its rows. Where no project in scope has an area, the page says *No project in scope has an area yet.*

A row has two or three lines.

- **The first line** has the name; the level, such as *Level 6 Shipped*, or *TRL 6* and the house name in a project with no [ladder](#a-projects-ladder); and, with a ladder, the [climb](#climbs): *Climbing to 7*, *Waiting, 2nd in line*, *Waiting* or *At rest*, then the tickets in flight, or *still open:* and what the last climb left.
- **Waits on you** follows where the area waits on a person, with why.
- **The last line** has the goal (*Goal: Level 8 by 15 Feb 2027*, with *met* or *past its day*, or *No goal set*); each [number](#numbers-on-an-area) with its change over 7 and 28 days in percent; [what the area has cost](#what-an-area-has-cost), with the unpriced sessions counted; when the level last moved; how many [drafts](#shaping-the-next-levels) a session left and at which levels, as a link to the area's next levels page; where an ask for its next levels stands; and, where an agent's key started work on it in the last seven days, *ci started “title” 2 days ago*, with the key's reason after a colon where it gave one. A change with no earlier value, or an earlier value of 0, is left out.

A heading says *Heading, no level of its own* and nothing else.

The list reads 200 rows at a time and more as you near the end. **Show more**, after the last row, does the same by hand and tries again where a read failed. After a pitch is decided the list is read again as far as you had read it. Every row's name is there at once, so Tab and a screen reader reach every row that has been read. The list is read again when you change the scope, the narrowing or the order, or switch sides and back.

Pressing a row opens that area on the chart, and its open detail links to [its own page](#a-products-page). On a phone a row is a card with the name, level, climb, work, **Waits on you**, goal, first number, cost and when it moved. **More** opens the other numbers, the drafts, the ask for next levels, what a key started and why it waits.

#### Proposals on Steer

A waiting [pitch](pitches) is a row too, under the head *Proposals · 3 waiting*, after the last area. While areas are still to be read, a **3 proposals waiting** press opens the Proposals view instead. A row has the level, where the project has a ladder, then the title, where the pitch came from, what the agents think and how many times it was asked for. Unlike the report, Steer shows the pitches of a project with no ladder, and a narrowing of the areas leaves the pitches as they are.

Pressing a row opens the pitch's card, with its calls, under the row at a desk and in a sheet on a phone. The address holds it as `pitch=`.

The **Proposals** narrowing is the Proposals view: the rows alone, with a switch of **Waiting** and **Decided** at a desk, and **One at a time**, **List** and **Decided** on a phone. See [Pitches](pitches).

#### Narrowing and ordering the list

The bar over the list has a search, seven narrowings, **Sort**, an up or down button and **View**. The search matches the name of an area or of any area above it. Narrowings hold together: a row must pass every one that is pressed.

| Narrowing | Keeps |
| --- | --- |
| **Waiting on me** | areas that wait on a person |
| **Climbing** | areas with a climb under way |
| **Waiting to climb** | areas whose climb is waiting |
| **At rest** | areas with a level and no climb going |
| **Proposals** | no area: the list shows the waiting proposals alone |
| **Started by agents** | areas where an agent's key started work in the last seven days |
| **Much used at rest** | areas at rest in the top quarter of their project for the number that counts as use |

**Much used at rest** needs a [number](#numbers-on-an-area) to count as use. The page takes the name most areas hold, and **Use** changes it. Where no area holds a number, it says *No area holds a number, so nothing counts as use.*

**Sort** orders by **Name** (the order the areas stand in), **Level**, **Goal**, **Cost** or **Last moved**, and the button reverses it. A row with nothing to compare goes last either way. Rows are indented only in the whole list in name order. Otherwise a row under another says *under Alerts*. Projects head their rows only in name order; in other orders each row shows its project's key.

Where a narrowing matches no area, the page says so, as *No area matches Climbing, search "pager".*, and **Clear** drops the narrowing and keeps the order. Waiting proposals follow.

The narrowing, the order and the pages read are in the address, so a copied link opens the same list:

- `filter`, once for each narrowing
- `used`, the number that counts as use
- `search`
- `order`: `level`, `goal`, `cost` or `moved`
- `desc=true`, the order reversed
- `pages`, the pages of 200 rows read; a link reads at most 25
- `pitch`, the pitch held open
- `decided=1`, the decided list, under the Proposals narrowing
- `list=1`, the rows rather than one at a time, on a phone under the Proposals narrowing
- `from`, whose pitches the one-at-a-time queue shows

A change of narrowing or order closes the open pitch.

#### Views

**View** holds seven views every person has: **Waiting on me**, **Climbing**, **Waiting to climb**, **At rest**, **Proposals**, **Started by agents this week** and **Much used but at rest**. Below them are your own. **Save current view** keeps the narrowing and order shown under a name of up to 60 characters. **Rename** and **Remove** act on the saved view shown. **Open the page at this one** makes the view shown, one of the seven or one of yours, the one the page opens at, and **Stop opening here** undoes it. It applies once in a visit, to an address that says nothing about the list, so **Clear** stays cleared.

A saved view and the opening choice are kept for each person on the server, so they are the same at a desk and on a phone. Only the person reads or changes their own, through `/api/me/readiness-views` (see the [API reference](api-reference)). With no sign-in wall, that person is the local one. A browser that is nobody in particular gets the seven views and saves none.

A person may make it their home screen, in the **Home screen** card on the Settings page, beside Board and Ambitions. The root address (`/`) then opens Portfolio, the **Hatch** logo leads there, and a **Board** row stands in its place in Track, in the bar or behind the **Menu** button. The board keeps its own address, `/board`.

### Changing many at once

A person ticks rows of the Steer list and acts on them together. A key's browser and a signed-out one see no tick and no bar, as with [adding and arranging areas](#adding-and-arranging-areas). A heading has no tick, since it has no goal, climb or shaping of its own.

- **What ticks.** The box before an area's or a proposal's name ticks one. **Shift**-click another box and every row between the two is ticked. **Select the 200 loaded** ticks every row read so far. **Select every match** reads the rest of the pages and ticks every row the list holds, and stops once more than 500 are ticked, saying *More than 500 areas match* so you narrow the list first. Where every row is read, there is only the first of these. **Clear** unticks them all. The bar shows *40 selected*.
- **The four actions.** The bar offers the ones the ticked rows allow. A key is never offered any: they are a person's calls.
  - **Goal** sets, raises, lowers, dates or clears one goal for every ticked area: a level, 1 to 9, or *Clear the goal*, and a day where there is a level. It is one call, and an area the server refuses is left as it was and says why.
  - **Wait** moves each ticked area to the front of its own siblings, the same project and the same parent, in the order they were in. It never moves one across parents. An area that is not waiting to climb is left out and refused.
  - **Shape** asks for the next levels of the ticked areas, one project at a time, as [shaping the next levels](#shaping-the-next-levels) does.
  - **Decide** gives every ticked proposal one call: *Yes*, *Yes, with design* or *No*. A batch of proposals is all or nothing: one refusal writes none. The page says *Nothing was written*, names the pitch and why, and offers **Decide the other 2**, which sends the same call without it. The refused row stays ticked.
  - Ticked areas and proposals together offer no action, and a line says so.
- **The most at once.** 500 areas for Goal, Wait and Shape, and 100 proposals for Decide. Over it, **Write** is off and says to untick some or narrow the list first.
- **The line before Write.** An action opens its form in place, and under it one line says what **Write** would do: *12 areas, 3 already at that level*; for a goal that raises a level in a project with a [ladder](#a-projects-ladder), how many *would wait for Aerial’s climbing limit (2 of 3 free now)* and what the level has cost, *Aerial’s Level 6 has cost a median $420 over 5 areas lately*, or *has not been reached there yet*. These come from the rows on the page and are rough, never a promise. Nothing is asked of the server to say them.
- **What came of it.** **Write** answers with the counts, *39 changed, 1 refused*, and a line for each refused row in the server's own words. A refused row stays ticked, so you can see which and untick it, and every other row unticks. A refusal of a whole call ticks everything again and says nothing was written. The list then reads again.

Every press is reached from the keyboard: Tab reaches a row's box before its name, Space ticks it, and Enter opens an action. On a phone every one is at least 44px tall.

### Report

Report has these parts, top to bottom.

- **Since.** A press in the page's heading, such as *Since 7 Dec*, says what day the page compares each area against. It reads *since you last looked* until you choose otherwise: opening the page records a visit, once, as the Ambitions page does, and everything read after that in the same view runs from the visit before. On a first visit it covers the last seven days and says so beside the press. The press offers **Since you last looked**, **The last 7 days**, **The last 30 days** and a date of your own, read from midnight where you are. Choosing one records nothing, and the choice lasts until you leave the page. A link may carry the day: `/portfolio?scope=HA&since=2026-01-15T00:00:00Z` opens the page reading from that instant, as if you had picked that date, and the press names its day. The instant needs a time and a `Z` or an offset, and a `+` in an offset is written `%2B`; a value that is not an instant is ignored, and the page reads as it does with no `since`. Opening by a link still records the visit, once. Choosing another under the press takes `since` out of the address.
- **Pace.** A press in the page's heading, after **Add an area**, wherever the page holds a project. Everybody sees it. It opens the three settings that set how fast a project moves, described under *Pace* below. It is left off the page's print.
- **Download PDF.** A press in the page's heading, after **Since**, **Add an area** and **Pace**, wherever the page holds a project. A key's browser sees it too, since a key may read the file. It opens a dialog, described under *Download PDF* below. It is left off the page's print.
- **Post to Slack on a schedule…** A press in the page's heading, after **Download PDF**, for an admin and for the local person of a host with no sign-in. Nobody else sees it. It is there even where no project in scope has an area yet. It opens **Post readiness to Slack**, described under *Post readiness to Slack* below. It is left off the page's print.
- **The lead.** One line: *11 areas on the 1 to 9 TRL scale · median TRL 5 · 3 goals, 1 past its date · 2 moved up and 1 fell since 7 Dec · read today at 10:42*. It counts every area that has a level, wherever it sits, and a level 0 counts. A heading never does. A median between two levels shows one decimal. The goals part counts every area with a goal set, one already met too, and the ones past their date go after it in the warning ink. A part that would count nothing is left out: with nothing fallen the line says *2 moved up since 7 Dec*, and with nothing moved it says nothing of it.
- **The stage bands.** Concept, Prototype, Beta and Live, each with the count of areas standing in it. They sit over the chart's level columns. An area at level 0 stands in Concept.
- **The column heads.** Each level's number and name, then *Since 7 Dec* over what moved. Hovering a name shows what that level means. A touch screen has no hover and no long press for it, so the same words are in About TRL below.
- **A line for each project.** Where the scope holds more than one project, its mark, key, name and count of areas sit above its rows. A project with no area says so, and for a person who may shape the areas the sentence carries the **Add an area** press.
- **One row for each area**, in the order a person gave them. The chart never sorts itself. A row has the area's name and summary; its level, large, with the stage word under it; the bar, nine cells filled to the level; each capability as a dot in the cell of its level; and a sentence under it (a draft that has never been checked reads *is a draft* where it would read *has not been checked*, and the team's post to Slack says the same), and under the sentence a person's note where there is one (see *A note on an area* below). A row with a goal also carries the gap and the goal, described under *Goals* below. After the bar comes what moved: *▲ from 4* and the day, or *▼ from 7* in the danger ink where the area fell, or a dash where it stands where it did. A screen reader hears *rose from 4 on 11 Dec*. An area under another is indented with a tree mark on a faint ground, and a screen reader hears *Email alerts, under Alerts*. A heading, which is an area with areas under it and no capability of its own, shows its name and summary alone: no level, no bar, nothing of what moved, no sentence. Pressing the name, or Enter on it, opens the area's detail under the row and marks the row with a primary edge, `aria-expanded` following; pressing again closes it, and several rows may be open at once. A heading opens too.
- **An open area's detail.** **Open its page**, at its head, leads to [the area's own page](#a-products-page). Under it, three parts, and a fourth where there is something to say of the next levels. **Goal**, **Next levels** and **History** share the left column, in that order, and a heading has neither Goal nor Next levels; Goal is described under *Goals* below. **Next levels** says where an ask for the area's next levels stands, to any reader, and how many drafts a session left and at which levels, as a link to [the area's next levels page](#shaping-the-next-levels); with none drafted and none on their way, a person who may shape the areas gets a **Shape the next levels** link there, where the area can be asked for, which leads to the same page. See *Shaping the next levels* below. **History** is the last three events on the area, newest first, with a **Show all** to see the rest, a change of level among them (*Level rose from 4 to 5 · 11 Dec*, *Level fell from 7 to 6 · 11 Dec*, or *Level started at 0 · 11 Dec* for the first one recorded), and a goal set, changed or cleared (*Goal set to TRL 7 by 30 Jun 2027.*, *Goal changed from TRL 6 to TRL 7.*, *Goal TRL 7 cleared.*), and the next levels asked for, filed or no longer wanted (see *Shaping the next levels* below). **Capabilities** is every capability behind the area's level, grouped by level, highest first, a heading per level that has any, with its number and name. Each shows its 24px numbered dot, short name, state pill, a dashed **Draft** mark where it is one (see *What a draft is* below), statement, how-to-tell line, newest verdict - its word, who looked, the day and the sha's first seven characters, or *Not checked yet* - and links to its ambition and the epics serving it. Above the highest level anything is written at, one line says what is missing, e.g. *Nothing is written at 8 or 9. A goal above 7 needs a capability there first.* - there is none at level 9. An area with no capability, a heading among them, says *Nothing is written on it.* For a person who may shape the areas, each capability and the foot of the Capabilities part carry the controls described under *Writing capabilities into an area* below, an empty area says *Nothing is written yet. Add a capability at the level it proves.* instead, and the detail ends with one more line, **This area**, described under *Adding and arranging areas* below. Pressing a dot in the bar opens its area and scrolls that capability's block into view. On a desk History and Capabilities sit side by side; on a phone they stack, and every press in the detail is at least 44px tall. It opens at the house's transition, and not at all under reduced motion.
- **Proposals.** At the foot of the rows of a project with a ladder, its waiting [pitches](pitches). See [Proposals](#proposals) below. It is left off the page's print.
- **Started by agents.** Under the proposals, the pitches a key started in the last seven days. See [Proposals](#proposals) below. It is left off the page's print.
- **The legend.** The five looks of a dot, and the hatch: *The gap to a goal*.
- **About TRL.** A line on the scale and **Show the scale**, which opens the nine levels with their stage, meaning, proof and the count of areas at each. **How TRL works** in the page's heading opens the same thing. Level 0 is a line below the nine.

Printing the page gives one sheet, in the light theme whatever theme the screen was on: the lead, the bands, the chart with what moved, the legend and the About TRL line. The nav bar, the confirmations, How TRL works, the **Since** press and the first-visit line, the **Add an area**, **Download PDF** and **Post to Slack on a schedule…** presses, an open area's detail, a dot's tooltip and the scale itself are left off, so there is nothing to press. A chart too long for one sheet breaks only between rows, never leaving a project's heads or a project's own line alone at the foot of a sheet.

### A project's ladder on the page

A project with a ladder reads in its own words, wherever the page shows a level's or a stage's name or meaning. Where the ladder leaves a level or a stage blank, the house word stands.

- **Which parts follow it.** The page's heading, the lead line, the column heads, the stage bands and About are shared by every project on the chart, so they follow a ladder only where exactly one project is shown. With several, they read as the house scale, *TRL*. Each area still reads its own project's words: its stage word, its sentence, its goal and its open detail.
- **The words *Level* and *TRL*.** A project with a ladder says *Level* where the house says *TRL*: the column head, the lead line (*on the 1 to 9 scale · median Level 5*), a row's sentence (*To Level 6: …*), a goal (*Level 7*) and the gap under it, and the history lines (*Goal changed from Level 5 to Level 7.*). The heading reads *Where each area of the product stands on this project's nine levels, read from the capabilities that hold.* and its link *How the levels work*.
- **The column heads.** Each head shows the ladder's name for its level, and its meaning on hover. The heads are not drawn on a phone.
- **The stage bands and each row's stage.** The ladder's stage names, in the house colours, with *Level 1 to 3* for *TRL 1 to 3*.
- **An open area.** The goal's level name, the headings over each level's capabilities and the level picker in each form show the ladder's names. Under the picker, the chosen level's ladder meaning shows, headed *Level 3, Ideas.* A line saying *What proves it:* appears only where the meaning is the house's: a level whose meaning the ladder wrote has no proof line, and a level with only its name changed keeps it.
- **About.** With one project shown and a ladder, it reads *About Aerial's levels.* and *These are Aerial's own levels, 1 to 9. It renames 4 of the nine.*, or *none of the nine*, then the level rule and the stage ranges. The table's columns are *Level* and *What it means*, its stage column holds the ladder's stage names, an empty *What proves it* cell stands where the meaning is the ladder's, and the line below says *Level 0*. The link in the heading opens the same thing.

**Put on the board** still files *Billing to TRL 6*, since it quotes the title the server files. A project with no ladder, or a cleared one, reads as it always did.

### Adding and arranging areas

A person adds, renames, moves and removes a project's areas from the page, with no API call. A browser signed in as a person, or one with the wall off, sees the controls. A key's browser and a signed-out one see none, and the page reads the same without them. A key may read areas through the routes in [the API reference](api-reference#areas-and-placement), so a session can fill a project in from a ticket. It may **add** an area, at the top level or under a top-level area that has no goal, and the new area has no goal and goes last among its siblings. It may **rename** an area and set or clear its summary, where the area has no goal: the name and the summary are part of what a goal ordered. It is answered `403` with one sentence for everything else: sending a position, adding under an area that has a goal, renaming one that has a goal, moving, ordering and removing an area, a note, a goal. A request that asks for one thing it may do and one it may not is refused whole, and nothing is written. A key may place a capability in an area, and edit or remove one there, only above the area's goal: see *A key may draft above the goal* above. A person is never refused any of these.

- **Add an area**, in the page's header and in the sentence of a project that has no area. It opens a dialog with **Name** (up to 60 characters), **Summary** (optional, up to 300) and **Under**: *No area* first, then each top-level area of the project, with how many sit under it where any do. Where the page holds more than one project a **Project** select comes first, and Under follows the project chosen. The new area goes last among its siblings. With no project in scope there is nothing to add to, and no press.
- **This area**, one quiet line at the foot of an open area's detail, each press named for its area (*Move up: Email alerts*): **Rename**, for the name and the summary; **Move up** and **Move down**, one place among its siblings; **Move under**, which lists the project's top-level areas and says the area keeps its capabilities, its level and its goal wherever it sits, and goes last among the areas under the one chosen; **Note**, a field in place for the area's note (see *A note on an area* below); and **Remove**, which asks first.
- **What an area may not do.** An area goes one level deep, so Under lists top-level areas only. An area with areas under it stays at the top level: it offers neither Move under nor Remove, and the line says *Alerts has 3 areas under it, so it stays at the top level and cannot be removed while they are there.* An area that holds capabilities says how many and offers no Remove. The first sibling has no Move up and the last no Move down.
- **A refusal** shows as its own sentence in the dialog or under the line that caused it, and what was typed stays.

Each write reads the page again, so the lead line, the bands, the chart and the open detail change at once, and the areas that were open stay open. Every press is a button with a label, works from the keyboard, and is at least 44px tall on a phone.

### A note on an area

A note is a person's line on where an area stands, such as *Invite-only for now* - the one thing the page cannot work out from capabilities. It sits on the row, a block just under the sentence: the writer's name and the day in bold, muted ink (*ada, 13 Dec:*), then the note. It prints with its row. The year is added where the note is from another.

- **A fresh note** has its words in the normal ink. **A stale one**, written before the area's level last changed, has them muted like the sentence, so it is never taken for a fresh one. Saving it again, even with the words unchanged, restamps the name and the day and draws it fresh: that is how a person confirms it still holds.
- **Note**, in the **This area** line of an open area, is for the same browsers that see the area controls, and is not offered on a heading, which keeps any note it had and draws none. It swaps the line for a field holding the note, with **Save**, **Clear** and **Cancel**; Escape cancels. **Save** is off while the field is empty or over 300 characters, and over the limit a sentence says by how many. **Clear** is off where there is no note. A refusal from the server shows under the field and what was typed stays.
- **History** words each save and clear with the person's name: *Note set by ada: "Invite-only for now".* and *Note cleared by ada.*
- `hatch readiness` prints the note under its area, with who and when ([the CLI reference](cli-reference#readiness)). A key may read notes and is refused writing one with `403`.

### Writing capabilities into an area

A person writes what an area has to prove from the area's open detail, with no API call. The same browsers see these controls as see the area controls above.

- **Add a capability**, at the foot of every open area's Capabilities part, a heading's too. A form opens where the press was: **Level**, then **Name** (optional, up to 60 characters), **Statement** and **How to tell**, then **Add the capability** and **Cancel**. No ambition drives a capability added here.
- **Level** offers 1 to 9, each with its name, and opens on *Choose a level*, so nothing is placed by accident. Under it stands what the chosen level is, e.g. *TRL 6, Beta.*, what it means and what proves it.
- **Add an existing capability**, beside it, lists the project's capabilities that are in no area, an ambition's among them, by short name, with the chosen one's statement under the list. Choose one and a level, then **Add it**. With none waiting, it says so.
- **Edit**, on each capability, opens the same form in place, filled, with **Save** and **Cancel**, and two more presses. **Take out of the area** leaves the capability on its project, in no area. **Remove** asks first, naming the epics that serve it, which will be unlinked. Neither saves what was typed in the form.
- **Move to level**, on each capability, is a level select with **Move**, which waits for a level other than the one it is at.
- **One form at the foot at a time.** Escape or **Cancel** closes a form without writing.
- **A refusal**, such as a statement over 300 characters, shows as its own sentence under the form that caused it, and what was typed stays.

Each write reads the page again, History included, so the level, the bar, the lead line and what stops the area change at once. Each control is named for its area or capability (*Edit: Rate limits*), and is at least 44px tall on a phone.

**What a draft is.** A draft is a capability a key was the last to place, that sits above its area's goal, or in an area with no goal, and whose newest verdict is not *holds*. It is something an agent wrote that nobody has agreed to yet. Nothing stores it: it is worked out on each read. Setting or raising the goal to or past its level makes it agreed, and lowering or clearing the goal can make it a draft again. A person placing it (**Move to level**, or **Save** under **Edit**, even at the level it has) makes it theirs, and a verdict that holds ends it too. A draft never lifts its area to a goal: where nothing but drafts sits at the goal's level or above, the Goal part still says nothing is written there. The mark follows the goal; the level does not, so a key's unproven capability still cannot raise its area's level (see *A draft never raises a level* above).

### Goals

A goal is the level a person wants an area to reach, and optionally the day. The page draws it for everyone; setting, changing and clearing it is for the browsers that may shape the areas (see above). A key's browser sees the goal and no press.

- **On the row.** Where an area has a goal, the cells above its level up to the goal are hatched, the gap, and the goal's cell has a mark at its right edge, 2px wide and taller than the bar: in ink while the goal is ahead, in the warning colour once its day has gone by with the goal unmet, and in success once it is met. A line over the dots says *Goal · 31 Mar*, or *Goal* with no day, in the goal's column, and stands at the right edge at level 9. Only a row with a goal grows taller. A screen reader hears the goal in the bar's own label, *TRL 5 of 9, Prototype; goal 7 by 30 June; 7 capabilities: ...*, with *met* or *past its date* after it where that is so; the line over the dots is hidden from it. On a phone the line goes and the mark is the strip's own 6px. Both print.
- **Past its date.** A goal is past its date where it is unmet and its day is before today, read in UTC. The day itself is not past.
- **The Goal part**, first in an open area's left column. With no goal it says *No goal is set. Billing stands at TRL 4.* and offers **Set a goal**; at level 9 it says there is nothing left to aim at and offers nothing. With a goal it gives the level, its name and its day with the year (*TRL 7 Shown in operation by 30 Jun 2027*), and *past its date* in the warning colour where so. Where the goal is unmet it says *The gap: 3 capabilities between TRL 5 and 7 that do not hold yet.* and lists them in level order, each with its numbered dot, its short name, its look and what is behind it: the epics serving it with how far along they are, else its ambition, else its newest verdict. Where nothing is written at the goal's level or above it adds *Nothing is written at TRL 7 or above. A goal cannot be met until something is.* A goal that is met shows a **Met** pill instead of the gap.
- **Set, change, clear.** **Set a goal**, **Change** (unmet) and **Set the next** (met) open a form where the press was: a **Level** select of the levels above the area's, a **By** date that may be left empty, **Save** and **Cancel**. Change opens filled; Set opens on the level above the area's. Escape closes it. A refusal, such as a level at or below the area's, shows under the form and keeps what was typed. **Clear** does not ask: History keeps the goal it cleared. Each press is named for its area (*Clear the goal: Partner API*) and is at least 44px tall on a phone.

- **Put on the board.** Where the goal is unmet and the gap holds a capability with nothing behind it, no ambition driving it and no open epic serving it, a person who may shape the areas sees **Put on the board** beside **Change**. It opens a dialog, *Put this gap on the board?*, that says what it will file (*One ambition, Billing to TRL 6, in the AER board's first column, due 30 Jun 2027.*, with no day where the goal has none), lists under **It carries** the capabilities it takes on, and under **Staying where it is** those that already have work, each with a link to its ambition or epics. It ends *The ambition waits for you to start it. Its passes carve the epics and judge each capability until it holds.* **Cancel** files nothing. **File the ambition** files it once, closes the dialog and reads the page again; a refusal shows in the dialog, which stays open. A key's browser sees no press. While the area has an open [climb](#climbs) the press is not offered, and a dialog already open is refused with *Billing is climbing to Level 6, so the climb files its work*.
- **On the board as.** Once an ambition drives the gap, the Goal part says *On the board as AER-160* under the goal's level, with the ambition's title, its stage and a link, and the row's sentence ends the same way. The press is gone, and where every capability in the gap has work behind it the part says *Everything in the gap has work behind it, so there is nothing more to put on the board.* The ambition shown is the one driving most of the gap, the lowest number on a tie. History reads *Goal put on the board as AER-160.*
- **What the climb is doing.** In a project with a [ladder](#a-projects-ladder), the Goal part says it in one line under the goal's level and the board line, or under *No goal is set* where the goal was cleared, with a link to each issue it names: see [Climbs](#climbs).

- **Many at once.** A person can set, raise or clear the goals of many areas in one call, `PUT /areas/goals`. No screen does it yet. The answer lists the areas it **changed**, the ones that **already had** that goal (or had none to clear), and the **refusals**, each with the sentence one goal would give: a heading, an area at 9 or a level at or below the area's own. A refused area is left as it was and the others are written. An area the caller cannot see is refused as one that does not exist. In a project with a ladder, each goal starts, keeps or ends that area's climb as a single call would.

Each write reads the page again, so the row, the lead line and History change at once.

### Climbs

A climb is the stretch from a goal being set on an area to that goal being met, lowered or cleared. Only a project with a ladder has them. Setting a goal on an area with no climb opens one, and History reads *Climb started to Level 6.* Raising the goal, or giving it a new day, keeps the same climb, and whoever raised it last is who it is raised by. Lowering the goal ends the climb, and so does clearing it: History reads *Climb ended: the goal was lowered.* or *...cleared.* Lowering or clearing a goal opens no new climb and leaves every issue already filed alone. A project with no ladder has no climbs, and its History says nothing of them.

Hatch moves every open climb on once a minute. It files one level's work, waits for it to hold, then files the next, and History reads *Level 3 filed as AER-9.* for each.

An area is **climbing**, **waiting** or **at rest**, and the Goal part and [`hatch readiness`](cli-reference.md#readiness) say which in one line. It is worked out on each read, so it can say what the next minute's run will do before History does.

| The page says | When |
| --- | --- |
| *Climbing to Level 3 with AER-9.* | A level is being worked, and this is the open issue filed for it. |
| *Climbing to Level 3 with work already on the board: AER-4, AER-7.* | The level files an ambition, and every capability up to it that does not hold already has an ambition or an open epic, so nothing new is filed. |
| *Climbing to Level 3: not filed yet.* | The level has no open issue of the climb's yet, as on the minute before it is filed or while a column is full. |
| *Waiting for a place, 2nd in line.* | Every place in the project is taken. The place is the area's among those waiting for one. |
| *Waiting. Level 3 needs shaping first: write a capability there.* | It waits for any other reason, listed under [Waiting](#waiting). |
| *Not climbing. Still open from the last climb: AER-3, AER-5.* | The last climb ended because its goal was lowered or cleared, and these issues of it are neither closed nor deferred. |

An area at rest with nothing left open has no line, and neither has a heading or a project with no ladder.

- **Which level.** The lowest above the area's own, up to the goal, that the ladder says files anything. Where that level files an epic or an ambition, Hatch files it.
- **The next level.** Nothing more is filed while a filed level's issue is open and a capability up to that level does not hold. Once every one holds, the next level is filed and the climb keeps its place, though an ambition filed below may still be open. Closing it is a person's.
- **Places.** A project's owner sets how many of its areas climb at once, from 1 to 100, with `PUT /api/projects/<id>/climbs`, or under [Pace](#pace), the field **Areas climbing at once**. It is 3 until changed. Anyone who may not edit the project reads it there as a sentence. The others wait, in the order the page lists them, and take a place as climbs end or begin to wait. An area that has a place keeps it until then. A higher number starts the next in line within a minute. A lower number stops nothing, and nothing more starts until fewer areas are climbing than the new number.
- **Standard capabilities.** Before filing, Hatch writes into the area the ladder's capabilities for each level above the area's own up to the one filed. One the area already has at that level, by short name or statement, ignoring case, is not written again. They are drafts, so writing them does not move the area's level.
- **The epic.** It is named for the area and the level, such as *Billing to Proof of concept*, and lands in the column an epic starts in. Its text names the area, the level and the goal, then gives the area's summary, the level's meaning and brief, and the capabilities it serves: every one up to that level that does not hold, with no ambition driving it and no open epic serving it. It carries the design mark where the ladder says so. It is pre-approved only where the ladder says so and the person who raised the goal may approve in the project.
- **The ambition.** It is named as the epic is. It takes on the capabilities of the area up to that level that do not hold, with no ambition driving them and no open epic serving them, as **Put on the board** does. Its text has the parts an epic's has, and in place of the list of capabilities it gives the gap: every capability up to the level that does not hold, what already has work behind it, and how many the ambition takes on. Where every one has work behind it, nothing is filed and the climb keeps its place. No playbook row is needed to file it, and no budget is set on it.
- **Whether it runs.** Where the ladder pre-approves the level and the person who raised the goal may approve in the project, the ambition is filed in the implementation column, started in that person's name, and its first pass needs no press. Otherwise it is a draft in the board's first column, and a person [starts it](ambitions#a-draft-ambition).
- **An ambition to be designed.** Where the ladder asks for design too, it is filed as a marked draft in the column that designs, or the first column where no playbook row designs. No session shapes it, since it already has its capabilities. A pre-approved one is started by the board once its design is done and it reads **Ready**, even where its climb has ended. While a session still holds it, that waits for a later minute.
- **A full column.** Where the column is at its work limit, nothing is written or filed, and Hatch tries again the next minute.
- **On the issue.** An issue a climb filed says on its page which area and level it is for, *Filed for Billing, TRL 3 (Proof of concept)*. The area's name is a link that opens the area here with its row in view. Any address of the form `/portfolio?area=<id>` opens that area's row, where **Open its page** leads to [the area's own page](#a-products-page); an id the page draws no row for changes nothing.

#### Waiting

A climb that cannot go on says why in History, once for each new reason. While it waits it holds no place, so the next area in line starts.

| History reads | When | It goes on |
| --- | --- | --- |
| *Climb waiting. Level 3 needs shaping first: write a capability there.* | The ladder gives the level no standard capability, and the area has none written at it. | Once a capability is written there. |
| *Climb waiting. The work for Level 3 is no longer open, and 2 capabilities up to it do not hold. Save the goal again to file it again.* | The level's issue is closed, deferred or gone, and a capability up to the level still does not hold. | Once they hold. Or open **Change** and **Save** the same goal: the climb ends, a new one starts, and the level is filed again. |
| *Climb waiting. No playbook row covers an epic, so Level 3 cannot be filed.* | No [playbook](playbooks.md) row says where an epic starts. | Once a row does. |
| *Climb waiting. Waiting for a place: every place for climbs in this project is taken.* | As many areas are climbing as the project allows at once. | Once a place is free. |

#### Ending

| History reads | When |
| --- | --- |
| *Climb ended: the goal was met.* | The area stands at its goal or above. |
| *Climb ended: no level up to the goal files anything more.* | The ladder files nothing further up to the goal. |
| *Climb ended: the project has no ladder now.* | The ladder was taken away. |
| *Climb ended: the area is a heading now.* | An area was put under it and it has nothing of its own written. |
| *Climb ended: the goal was lowered.* or *...cleared.* | A person lowered or cleared the goal. |
| *Climb ended: the goal was sent again.* | The same goal was saved while the climb waited on closed work. A new climb starts with it. |

A dot has one of five looks, and the first that is true decides.

| Look | Word | When |
| --- | --- | --- |
| A filled green dot | Holds | Its newest verdict holds. |
| A red ring | Stopped holding | It held once, and its newest verdict does not. |
| An amber ring | Waiting on a person | An open epic serves it, and every one of them waits on a person. |
| A blue ring | In flight | An open epic serves it. |
| A dashed grey ring | Not started | None of the above. |

A dot is a button. Hovering it, or tabbing to it, names the capability, its look and the epics behind it; pressing it opens its area and scrolls that capability into view in the detail.

The sentence under a row opens with the level it is about, *To TRL 6:*, and gives each capability that stops that level one phrase. It names two. Where three or more stop the level it names the first and counts the rest: *Sign-in on a phone has not been checked, and 2 more.*

| The capability | Its phrase |
| --- | --- |
| Stopped holding | *stopped holding on 12 Dec* |
| Waiting on a person | *waits on a person* |
| In flight | *is planned*, *is being built* or *is in review*, by the stage of its work |
| Not started, and its newest verdict is "cannot tell" | *could not be told* |
| Not started, and its newest verdict is "does not hold" | *does not hold yet* |
| Not started, and never checked | *has not been checked* |

Three other sentences stand where no capability is named: *Nothing is written above TRL 7.*, *Nothing is written yet.* on an area with no capability, and *Nothing is left to prove.* at level 9.

On a phone the bands are two by two, the column heads and the dots go, each row stacks its name, level, a thin bar, a line for what moved where something did, and its sentence, and the scale lists one block to a level. Nothing scrolls sideways. In the dark theme the stage colours invert, so a higher level is brighter on a dark ground.

### A product's page

Every area has a page of its own at `/readiness/products/<id>`, for one product read on its own. An open area's detail on Report links to it with **Open its page**. The address works by itself, carries the tab's project scope as other pages do, and can be shared.

The head names the area, then its project and the areas above it. **Back to the list**, above, opens the chart at this area. **View the product** opens the project's board, scoped to it: no area or project stores an address of its own.

Five tabs sit under the head. `?tab=` names the one open, so a link can name it, and an address that names none, or one there is not, opens **Overview**.

| Tab | What it shows |
| --- | --- |
| **Overview** | The level, its name and its meaning in the project's [ladder](#a-projects-ladder); the [goal](#goals), its day and the [climb](#climbs) with its place in the wait; where an ask for the next levels stands, and the drafts a session left, as a link to [their page](#shaping-the-next-levels); the [pitch](pitches) the area was made from, with its title, source and state, and each seed it drew on as a link; and the [note](#a-note-on-an-area) with who wrote it and when. |
| **Capabilities** (`?tab=capabilities`) | Every capability by level, highest first, with the draft mark and the work behind each, as the open detail draws them. |
| **History** (`?tab=history`) | A line of the level across the last 26 weeks, then every event, worded as the detail words them. |
| **Numbers** (`?tab=numbers`) | For each [number](#numbers-on-an-area): its latest value, its change over 7 and 28 days, and a line across the last 26 weeks. |
| **Cost** (`?tab=cost`) | [What the area has cost](#what-an-area-has-cost) by level, highest first, then the part with no level, the total and the sessions with no price. |

A person who may shape the areas gets the same presses here as on the chart, through the same routes: the goal and **Put on the board**, the capability forms, the link to **Shape the next levels** and, on that page, **Withdraw** and the drafts' **Keep**, **Edit** and **Drop**, and, at the foot of Overview, **Rename**, **Move up**, **Move down**, **Move under**, **Note** and **Remove**. A key's browser sees none of them.

An area that is not there, one the caller cannot see and one outside the tab's project scope all read *Nothing here*, with a way back to Portfolio. So does the page of an area once it is removed.

## Proposals

A proposal is a [pitch](pitches) that still waits for a yes or a no, shown at the foot of its project's rows on the Portfolio page. Only a project with a [ladder](#a-projects-ladder) shows them.

- **The level.** A pitch from outside is at level 1. One from a brainstorm, a person or a key is at level 2. The name of the level is the ladder's.
- **The order.** The project's own come first, then those from outside. Within each, the agents' pick comes first (the keys that said yes or yes with design, less those that said no), then the older.
- **A row.** The title, the level name, where the pitch came from, what the agents think, and how many times it was asked for where that is more than once. A title is shown as plain text. Where a person's or a key's name is an email address, the row says *from a person*.
- **Deciding.** Pressing a row opens that pitch in the [Proposals view](#proposals-on-steer). The rows have no yes or no of their own.
- **How many.** A project lists at most 200. Where more wait, a line under the rows says how many and opens the Proposals view.

A yes on one, in a project with a ladder, [makes it an area](pitches#with-a-ladder) of its own with a goal, and that area's [climb](#climbs) files the work.

A pitch that is turned down or filed is gone the next time the page is read. A pitch's text is never part of the readiness read. `GET /api/readiness` carries the proposals, and [`hatch readiness`](cli-reference#readiness) sums them on one line. [The readiness file](#the-readiness-file), its PDF and [the post to Slack](#post-readiness-to-slack) show none.

### What agents started

Under the proposals, **Started by agents** lists each pitch a key's yes started on the project's [agent allowance](pitches#what-an-agent-may-start) in the last seven days, newest first. Only a project with a ladder lists them, and one with none started shows nothing.

- **A row.** The title, which opens the pitch; the key and its call (*ci said yes*, or *ci said yes, with design*); the day; the area the pitch was filed as, which opens that area; and the key's reason on a line of its own. The title, the key and the reason are shown as plain text, never markdown.
- **A removed area.** The pitch stays listed, with no link to an area.
- **The allowance.** `GET /api/readiness` also says how many pitches a day agents may start, how many they started in the last 24 hours, and which owner set the number. Where that person is no longer an owner of the project, it says the allowance holds nothing. A name that is an email address reads *a person*. The page does not show these; [`hatch readiness`](cli-reference#readiness) does.

[The readiness file](#the-readiness-file), its PDF and [the post to Slack](#post-readiness-to-slack) show none of this.

## Shaping the next levels

A **shaping** is a ticket that asks a session to say what one area's next levels should be. It drafts capabilities above the area's goal for a person to read. Hatch files it: a person asks for an area's next levels, and the board files the ticket, at the pace the project's owner sets. A shaping filed by hand names no area, so there is nothing for its session to read.

**From the page.** A person who may shape the areas asks for one area's next levels on **the area's own next levels page**, at `/readiness/products/<id>/next-levels`, described next. In an open area's detail, and on the Overview of its [own page](#a-products-page), **Next levels** leads there: with none drafted and none on their way, a **Shape the next levels** link where the area can be asked for; with drafts, the count as a link (see below). Asking for several areas at once is the [Steer](#steer) list's **Shape** action, which ticks the areas and acts on them together.

**The next levels page.** It reads what the area's own page reads, and says *Billing - next levels*, with **Back to Billing** above it. What it draws depends on where the area stands.

- **Nothing drafted, nothing on its way.** *No session has drafted levels for Billing.* and, where the area can be asked for, **Ask for the next levels**: *A session drafts the levels above TRL 7*, the higher of the goal and the level, then what the press will do (*Files 1 shaping ticket now.*, or *1 waits, since this project files 5 a day.*), and **Shape the next levels**. An area that cannot be asked for says why: *a heading, no level of its own*, or *already at TRL 9* (*already aims at TRL 9* where it is the goal that is there). Where the goal covers a level with nothing written at it, the page says *Shaping drafts above the goal. To have TRL 6 drafted, lower the goal first.*, naming the first such level. A refusal of the ask shows under it and nothing is filed.
- **An ask on its way.** *Waiting to be shaped, 3rd in line*, with **Withdraw**, or *AER-41 is shaping it*, with a link to the ticket. Neither offers the ask.
- **Drafts to read.** One card for each draft, grouped by level, lowest first, under *TRL 8 Name*. A card has the dot, short name, look pill, a dashed **Draft** mark, the statement and *How to tell*, and **Keep**, **Edit** and **Drop**. Above them: *Raising the goal over a kept draft is the yes: nothing counts until you do.*

**Keep, Edit and Drop.** **Keep** writes nothing: a draft is already left where it is, and the press only marks the card *Kept* so the foot counts it. **Edit** opens the capability's own form in the card; saving it takes the draft over as the person's, so it stops being a draft, and the card reads *Edited* and stays on the page. **Drop** removes the capability at once, with no question asked, since a draft nobody has reviewed is served by no epic: the card reads *Dropped*. The page keeps the drafts it found when it opened, so a card stays as it is decided. A key's browser reads the cards and gets none of the presses.

**The foot.** Once anything is decided, the foot counts it, *2 kept at TRL 8, 1 dropped at TRL 9*, an edited draft counting as kept. Where a kept draft is above the goal, it says *Raising the goal to TRL 9 says yes to what you kept.* over **Raise the goal to TRL 9**: the highest level kept, written as [the goal](#goals) with no day. Raising the goal over a draft is what makes it count; the goal is the only yes there is. Once dropped ones are all that is left, the foot says *Nothing is left to say yes to.* and the ask is there again.

**Which areas have drafts.** A row of the Steer list says *2 drafts at Level 5, 1 at Level 6* after the shaping part of its last line, as a link to this page, and on a phone under **More**. The open detail's **Next levels** part, and the Overview of the area's page, say the same, as a link.

**Asking.** A person asks for one area or several in one call, [`POST /api/projects/<id>/areas/shape`](api-reference). Each area answers one of four things: *filed*, with the ticket's key; *waiting*, because the day's limit is filed; *already*, because a shaping for it is still on its way; or *refused*, with a sentence, because it is not in this project, it is a heading with no level of its own, or it already stands at TRL 9. An area counts as on its way until its ticket reaches the review column, so it can be asked again once a person has the drafts. A key cannot ask: the call is a person's, and answers `403`. A project with no `shaping` row on the Playbooks page answers `400` and names that page.

**The limit.** The board files at most five shapings for a project in a day, until the project's owner sets another number from 1 to 100 with `PUT /api/projects/<id>/shaping`, or under [Pace](#pace), the field **Shaping tickets filed a day**. Anyone who may not edit the project reads it there as a sentence. The day is the last 24 hours, counted from each ticket the board filed. A shaping a person filed by hand never counts. Asks beyond the limit wait, and Hatch files them on its next look, every 15 minutes, as room opens: the oldest ask first, and within one ask the areas in the order they stand on the chart.

**Waiting and changing your mind.** A waiting ask can be withdrawn with `DELETE /api/areas/<id>/shape`; once its ticket is filed the call answers `409` and names the ticket. An area that becomes a heading, or reaches TRL 9, while it waits is dropped instead of filed, and takes no room from the limit. The ticket asks for drafts above the higher of the area's goal and its level, and says who asked and when. Each of asking, filing and withdrawing is written on the area as `shaping_asked`, `shaping_filed` or `shaping_withdrawn`.

**Where it stands.** An area's **History** words each of the three: *Next levels asked for by ada.*, *Next levels filed as AER-41.*, and *Ask for next levels withdrawn.* or, where the area had nothing left above its level, *Ask for next levels dropped: nothing is left above its level.* [`GET /api/readiness`](api-reference) and [`hatch readiness`](cli-reference) give each area its state: **waiting**, with its place in the project's filing order, or **under way**, with its ticket, until the ticket reaches the review column, and in both, who asked and when. A waiting ask shows over one under way. Each project has its daily limit, the count filed in the last 24 hours, the count waiting and, where asks wait and the limit is filed, when the next may be filed. A row of the [Steer](#steer) list shows it, and the drafts a session left.

A session on one reads the area in one call, [`GET /api/issues/<KEY>/shaping`](api-reference), and as much of the repository as it takes to know what the area is today. Then:

- **It starts above the higher of the goal and the level.** It changes nothing at or below that.
- **It drafts two levels, or fewer** where there is no honest case for more, with two to five capabilities a level, and never above 9.
- **Each draft can be checked.** It has a short name, a statement and a how-to-tell line.
- **It leaves out the ladder's standard capabilities.** Raising the goal writes those.
- **It weighs the numbers** where the area has any: a name's value beside the ones 7 and 28 days before it says whether the product is growing, flat or falling. Where a number changed a draft, the session names it in the Specification with its value and day. A number that is missing, or has no earlier value, says nothing: it is never treated as a low one.
- **It works on the drafts already there** rather than writing beside them, and leaves alone any whose words a person has changed.
- **It stops where a write is refused** for being within the goal, since a person has raised the goal meanwhile.

A draft is a key's placement, so it never lifts the area's level while it does not hold. The session files nothing and judges nothing. It writes on the ticket each draft and why, what it left out, and what the area would need from a person first.

## Pace

**Pace** in the page's heading opens a project's three settings in one dialog. Where the page holds more than one project, **Project** picks whose settings show.

| Setting | What it does | At its limit | Where the project stands |
| --- | --- | --- | --- |
| **Areas climbing at once**, 1 to 100, 3 until changed | How many areas [climb](#climbs) together | An area waits in line for a place | How many are climbing, how many wait for a place, and how many wait for another reason |
| **Pitches an agent may start a day**, 0 to 100, 0 until changed | The [agent allowance](pitches#what-an-agent-may-start) | An agent's yes only advises, and the pitch waits. At 0 agents only advise | How many agents started in the last 24 hours, and how many pitches wait |
| **Shaping tickets filed a day**, 1 to 100, 5 until changed | [The limit](#shaping-the-next-levels) on shaping | An ask waits, and is filed oldest first as room opens, on a look every 15 minutes | How many were filed in the last 24 hours, and how many asks wait |

The first two act only in a project with a [ladder](#a-projects-ladder), and the dialog says so where there is none.

- **An owner** changes any of the three and presses **Save** once. Each is written by itself. A number that is refused shows why beside its own box and keeps what was typed, and the others are saved. The dialog stays open, and the chart behind it reads itself again.
- **Anybody else** reads each setting and where the project stands, with nothing to change.
- **A link** opens it: `/portfolio?scope=HA&pace=HA`. Closing the dialog takes `pace` out of the address. The project dialog links here.

## The readiness file

The readiness file is one project's readiness laid out on Letter paper, in the light theme whatever theme the screen was on. It is written for one of two readers: the **Client** file, which says where each area stands and nothing of how the team works, and the **Team** file, which adds the dots, the sentences and the capabilities behind them. The page that draws it is at `/readiness/print`. It has no menu and nothing to press.

`GET /api/readiness.pdf` prints the same file as a Letter-size PDF, as an attachment named for the project and the read's day; a key may read it, as it may the page.

A person may open it to see the layout in a browser. It takes these arguments in its address:

| Argument | What it is |
| --- | --- |
| `projectId` | The project the file is of. Required. Without it, or with a project the reader cannot see, the page says so in one sentence. |
| `since` | The instant what moved is read from, as `GET /api/readiness` takes it. Left out, the server chooses, as for the Portfolio page. |
| `written` | `client` or `team`. Left out, `client`. |
| `leaveOut` | An area's id, repeated for each. The area is left out of the file, and every area under it. |

The page reads `GET /api/readiness` as the signed-in person and leaves the areas out in the browser. Where a program hands the page a read before it loads, the page draws that read as it is and asks the network for nothing.

**The Client file** holds these parts, in this order.

1. The masthead: the project's logo and name, the word *Readiness*, and the day it was read, in the reader's offset.
2. The lead line, as the Portfolio page writes it, over the areas drawn. Its last part names the day, *read 22 Dec at 10:42*, and is never *today*, since the sheet is kept.
3. The stage bands, counting the areas drawn.
4. The chart: the column heads, then a row for each area in the page's order, with its name, summary, level, stage, the bar, the goal's mark and what moved. A goal's label says in words where it stands, *Goal · 15 Jan · past its date* or *Goal · met*, so the row reads without its colour. A heading shows its name and summary alone.
5. **Goals**: a block for each area with a goal, *TRL 8 Complete and qualified by 15 Jan 2027*, then *met* or *past its date*. Under an unmet goal, each capability in the gap, with its look in words and the work behind it: *not started*, *planned*, *being built* or *in review*. Where nothing is written at the goal's level or above, the page's own sentence follows. With no goal set anywhere, there is no section.
6. **What moved since 7 Dec**: a line for each area whose level changed, *Email Ingest rose from 5 to 6 on 20 Dec*, else *No area moved since 7 Dec*.
7. **About TRL**, on a sheet of its own, last: the four stages, then the nine levels with their meaning and what proves each.

An area under another is named with the one above it first outside the chart: *Alerts › Email alerts*. The file draws no dot, sentence, note, issue key, person's name or sha, and the page does not leave that to the server. It never names a draft: it lists capabilities only up to the goal, and a draft sits above it. The client's post to Slack names none either. The page number and the footer are the printer's.

**The Team file** is the Client file, with these added.

- The capability dots on each bar and the legend under the chart. Each look has its own shape, so a gray page reads as a coloured one: a filled disc holds, a half-filled disc is in flight, a filled diamond waits on a person, a ring crossed through stopped holding, and a dashed ring is not started.
- Under each row, the sentence and then the note with who wrote it and when, muted where the note is stale.
- In Goals, beside each capability in the gap, the keys of the epics serving it, else its ambition's key. Where an ambition drives the gap, the block ends *On the board as AER-160*.
- **Capabilities**, after What moved: for each area that is not a heading, every capability behind its level, grouped by level, highest first. Each has its short name and look, the word *Draft* where it is one, statement, how-to-tell line, newest verdict (its word, who, the day, the sha's first seven characters, or *Not checked yet*), then its ambition's key and its epics' keys. An area with none says *Nothing is written on it.* Keys are text, never a link.

Every day in the file is the reader's, in their offset. Body text is 12pt or more and captions 9pt. A row, a goal block or a capability is never cut across two sheets, and a heading stays with what follows it. The sheet is not reflowed for a phone: a narrow window shows the same sheet. The page sets `data-ready` on the sheet once everything has drawn, which is what a printer waits for.

### A project's ladder in the file

A file is of one project, so a project's ladder reads throughout it, in the Client file, the Team file and the PDF alike. Where the ladder leaves a level or a stage blank, the house word stands. A project with no ladder reads *TRL* and the house scale, as before.

- The lead line, the goal lines (*Level 8 Complete and qualified by 15 Jan 2027*), the team's sentences and the gap say *Level* where the house says *TRL*.
- The column heads, the stage bands and each row's stage use the ladder's names, in the house colours.
- The Team file's capabilities are headed with the ladder's level names.
- The last sheet is **About Aerial's levels**, in place of **About TRL**: the project's own levels, how many of the nine it renames, then the four stages and the nine levels with their names and meanings. A stage the ladder renames shows no house summary, since the summary was written for the house word. A level whose meaning the ladder wrote shows no *What proves it* line.

## Download PDF

**Download PDF** in the Portfolio page's heading makes [the readiness file](#the-readiness-file) for one project and saves it. It opens a dialog with these parts, in this order.

- **Project**, a select, only where the page holds more than one project. Changing it ticks every area of the new project again.
- **Written for**: **Client** or **Team**, with Client chosen. It decides which of the two files is made.
- **Areas**: every area of the project in the page's order, a tick box each, all ticked, an area under another indented. Unticking an area unticks the areas under it. An area under another can be unticked alone. Ticking an area under an unticked one ticks that one too. A project with no area says *This project has no area yet.*
- *What moved: since 7 Dec*, the day of the page's own **Since** press. The file counts what moved from the same instant the page was read from.
- **Cancel** and **Download**, as the other dialogs set them. **Download** is off while no area is ticked.

Each unticked area is left out of the file with every area under it, as `leaveOut` does in [the readiness file](#the-readiness-file)'s address: `projectId`, `since`, `offsetMinutes`, `written`, and one `leaveOut` for each area unticked. The days are the reader's own.

While the file is made, **Download** reads *Preparing.* and the dialog's controls wait; **Cancel** and Escape do nothing until it is done. The file is saved as `<project> readiness <yyyy-MM-dd>.pdf` and the dialog closes. Where the server refuses, such as a printer that cannot print, its sentence shows in the dialog, which stays open with the choices as they were. **Cancel** and Escape close the dialog and fetch nothing. Nothing is stored: each opening starts with every area ticked and Client chosen.

On a phone the dialog fits the width, nothing scrolls sideways, and every press and every tick box with its label is at least 44px tall.

## Post readiness to Slack

**Post to Slack on a schedule…** in the Portfolio page's heading opens **Post readiness to Slack**, where an admin chooses which Slack rooms get the page's readiness on a schedule, or posts it to a room at once, without leaving the page. Only an admin sees the press, and the local person of a host with no sign-in. The server refuses anyone else's write.

The dialog lists every room that carries a project in the page's scope, each with a tick box and a line saying which projects it carries (*Carries Spotlite and others* where it carries some the reader may not see). A room with a readiness schedule is ticked. With no room in scope, the dialog says so and links the Chat screen, where rooms are set up.

A ticked room shows these fields, as a room's card does.

- **Every**: 1 week, 2 weeks or 4 weeks.
- **On**: the weekday.
- **At**: the time of day, in your own time zone.
- **Written for**: **Client** or **Team**.
- **Attach the PDF, for people in the room who cannot sign in to Hatch**: sends each project's readiness as a PDF too. It is off until someone ticks it. **Save** keeps it and **Post one now** sends it. The Slack app needs the `files:write` permission: see [the PDF](hatch-in-slack#the-pdf).

A room ticked for the first time starts on every 2 weeks, Friday, 09:00, Client, with no PDF.

**Areas** follow, a tick box for each area of each project the room carries that you may see, under the project's name. A project's areas are read whole, not only the page's scope, since a room may carry more. With no schedule every area is ticked; a saved schedule's left-out areas are unticked. Unticking an area unticks those under it. One under it can be unticked alone, and ticking one under an unticked area ticks that area too.

Under the fields, one line says when the next post goes and what it covers, worked out by the server as you change a field: *Next post: Friday 29 January at 09:00, covering what moved since 15 January.*

- **Save** sets each ticked room that changed, removes the schedule of each room unticked, leaves the rest as they were, and closes the dialog. A refused write shows as the server's sentence under its room, and the dialog stays open; a room that was written is not written again by a second press.
- **Post one now** posts to each ticked room, with the fields as they stand, and saves nothing. Each room says **Queued**, or the server's sentence where nothing was queued.
- **Save** and **Post one now** are off while a ticked room that has areas has none of them ticked, and the room says **Tick at least one area.** A project with no area does not block them. **Post one now** is off too while no room is ticked.
- If the rooms or the areas cannot be read, the dialog shows the reason and no rows, so a save never writes a list of areas it could not see.

The dialog works on a phone, in both themes and by keyboard. Escape or **Cancel** closes it and focus returns to the press. Each room's card on the Chat screen shows the schedule too: see [Readiness from a room's card](hatch-in-slack#readiness-from-a-rooms-card).

