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

- **An admin who is not a member does not see inside it,** and does see that it exists. Being an
  admin does not open a list. [What an admin can see](lists-and-todos#what-an-admin-can-see) is
  its key, name and members, and no more.
- **A key does not see it,** not even a key its owner holds. A list is a person's, and a key is a
  program's.
- **To anybody else the list does not exist.** Asking for it answers `404`, the same as for a key
  no list has, so nobody can tell a list is there by asking.

Even its owner sees a list only through the list routes. The board, search and the plan leave it
out, and so do the project routes: a list's id gives a `404` there.

## What an admin can see

An admin reads `GET /api/lists/all`, and only an admin: a person who is not an admin is refused
with `403 not_admin`, and a key with `403 key_not_accepted`. It answers every list on the
installation, A to Z by key, with:

- its **key** and its **name**,
- **when it was made,**
- **who is in it,** each by person, name and role, and
- whether an **owner is left.** It reads `false` when every owner's person is gone, so that an
  admin can tell a list nobody can change any more.

It never carries a todo, a title or a count of todos, and no time that moves when a todo changes.
It is also all an admin gains: an admin who is not a member still gets `404` from every route that
names the list, and `GET /api/lists` still names only their own. What an admin may do to a list is
not part of it. With the [wall off](the-wall-off-on-and-required) the local person reads the same
answer an admin does.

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
- The key `ALL` is kept for the route that lists every list, and is refused with `400`, on a create
  and on a rekey alike.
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
