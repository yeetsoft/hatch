---
title: Lists and todos
section: Concepts
order: 26
summary: A list is a private place with a name and a key, made by one person and seen by nobody else. What it is, who sees it and how to make one.
---

A **list** is a place for work that belongs to one person. It has a name and a key, the way a
project does, and the person who makes it is its **owner**. Nobody else sees it.

A list is not a board. The board, search, the plan and the project list never show one, and a
[scope](people-roles-and-keys#scope) does not reach it: a person scoped to nothing still sees their
own list, and a person scoped to everything sees nobody else's.

## Who sees a list

Only its members. As things stand a list has one, its owner.

- **An admin who is not a member does not see it.** Being an admin does not open a list.
- **A key does not see it,** not even a key its owner holds. A list is a person's, and a key is a
  program's.
- **To anybody else the list does not exist.** Asking for it answers `404`, the same as for a key
  no list has, so nobody can tell a list is there by asking.

Even its owner sees a list only through the list routes. The board, search and the plan leave it
out, and so do the project routes: a list's id gives a `404` there.

## Making a list

A signed-in person makes a list by sending a key and a name to `POST /api/lists`:

```
{ "key": "TODO", "name": "My todos" }
```

- The **key** is two to six letters or digits, starting with a letter. It is written in upper case
  however it is sent.
- The **name** is required and at most 120 characters.
- A key that **any** list or board project already holds is refused with `409`. Keys are one
  namespace, so a list cannot share a key with a board.
- Only a person makes a list. A key is refused with `403`, and so is a program with no key. With
  the [wall off](the-wall-off-on-and-required) the local person makes one.

The caller becomes the owner and gets the list back with its members and their own role.

## Reading, renaming and deleting

| Call | What it does |
|---|---|
| `GET /api/lists` | The lists you are a member of, with each one's members and your own role. Empty for anybody with none. |
| `GET /api/lists/{key}` | One list. |
| `PATCH /api/lists/{key}` | Renames it, rekeys it, or both. An owner's alone. |
| `DELETE /api/lists/{key}` | Deletes it. An owner's alone, and refused with `409` while the list holds an issue. |

A rekey costs what a project's does: every reference to the old key that was written somewhere
else stops working.

## What a list stays out of

A list's todo is private to the list, and nothing outside Hatch is told about one. No Slack
message, report, changelog entry or goose finding is made for a todo, and the dispatcher never
offers it. A todo shares the board's columns, so two things on the **Statuses** screen reach it:

- A column that holds a todo cannot be deleted. The `DELETE /api/statuses/{id}` answer is `409`
  with the count of issues, and it names none of them, so it does not say which list holds one.
- Ticking a column **Done** sets the closed time on each todo standing in it, and unticking it
  clears the time. Neither is announced, and no changelog task is filed.

Each route is listed with its answers in the [API reference](api-reference#lists).
