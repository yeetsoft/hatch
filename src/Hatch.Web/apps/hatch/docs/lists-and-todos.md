---
title: Lists and todos
section: Concepts
order: 26
summary: A list is a place with a name and a key, made by one person, who owns it and may share it. What it is, who sees it, how to make one and how to share it.
---

A **list** is a place for work that belongs to one person, who may share it. It has a name and a key, the way a
project does, and the person who makes it is its **owner**. Nobody else sees it until they share it.

A list is not a board. The board, search, the plan and the project list never show one, and a
[scope](people-roles-and-keys#scope) does not reach it: a person scoped to nothing still sees their
own list, and a person scoped to everything sees nobody else's.

## Who sees a list

Only its members: its owners, and the people an owner has added.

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

Each route is listed with its answers in the [API reference](api-reference#lists).

## Sharing a list

An owner adds a person who has a Hatch login with `PUT /api/lists/{key}/members/{personId}`:

```
{ "role": "member" }
```

The same call changes a person's role. `DELETE /api/lists/{key}/members/{personId}` takes a person
off the list. Both answer with the list's members. Only an owner may call either.

- **A list role is `owner` or `member`.** `approver` is a board's role and is refused with `400`.
  `member` is refused the same way on a board.
- **A person who does not exist is refused with `400`.** So is a key's id: only a person can be a
  member.
- **A list always keeps an owner.** Demoting or removing the only owner is refused with `409`. A
  list has no claim route, so there is no way back from none.
- **A person added sees the list at their next request.** A person taken off gets `404` for it at
  their next request, and `GET /api/lists` no longer names it. An owner may take themselves off
  while another owner remains, and then loses the list the same way.
- **A member whose person no longer exists is left out** of every answer, and counts for nothing.

## What a plain member may do

A plain member sees the list and its members. They may not rename it, rekey it, delete it, or
change who is on it: each of those is refused with `403` and a sentence saying only an owner may.
A person who is not a member still gets `404`, and so does every key.

A plain member holds no power on a board. A role on a list is read for that list alone, and it
does not let anybody approve or move work into a protected column.

Removing a person does not yet take them off the work assigned to them; that comes with todos.
