---
title: Readiness
section: Concepts
order: 28
summary: What an area is, what a readiness level means, and the scale every install shares, from level 1 to level 9.
---

A project holds many [capabilities](ambitions#capabilities), and a list of them does not say how ready the product is. Readiness answers that. A person shapes a project into **areas**, such as *Alerts* or *Billing*, puts each capability in one of them, and says at which **level** of a nine-step scale it is proven. This page says what an area is and what the levels mean. The scale is the same on every install.

## Areas

An area is a named group of a project's capabilities. It has a name of one line, up to 60 characters, and an optional summary of up to 300. A name is unique in its project, however it is cased and wherever the area sits.

- **One level deep.** An area can sit under another, so *Email alerts* can sit under *Alerts*. An area under another takes none under it. Off the chart it is named with the one above it first: *Alerts › Email alerts*.
- **In order.** Areas that share a parent have a position, 1 to n. A person puts them in the order they want.
- **Nothing rolls up.** Each area counts its own capabilities and is read on its own. An area with others under it does not add theirs.
- **A capability sits in at most one area, at a level from 1 to 9.** It has a level exactly when it has an area. A capability an ambition drives can be placed in an area and keeps its ambition.
- **A person writes them.** A person adds, renames, moves and removes areas and places capabilities. An agent's key reads every area and may record a verdict on a capability in one, and is refused the rest. An area that holds a capability, or has an area under it, cannot be removed.

[The API reference](api-reference#areas-and-placement) lists the routes.

## What a level is

Technology Readiness Level (TRL) is the public nine-step maturity scale NASA wrote for hardware and later said for software. The names below are the ones Hatch uses. The meaning and the proof are said for software, and the server sends the same words on every install.

A level is **proven**, never claimed. An area stands at a level when every capability written at or below it holds by its newest verdict. An area with nothing holding stands at level 0, *Not yet at level 1*, in the Concept stage. No capability is written at level 0.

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
