/* What fills the pages that are not the board: dreams, the ambition's
   capabilities, lists and the to-dos on them. Invented, like the rest.

   A to-do is not an issue type. It shows on an issue as a `LinkedTodo`, with a
   `List` behind it, so each one is written once here and the issues that carry
   it import it. */

import type { Capability, Dream, LinkedTodo, List } from '../../types';
import { ago } from './time';

// ---- Lists and to-dos ----

export const lists: List[] = [
  {
    key: 'OPEN',
    name: 'Opening checklist',
    createdAt: ago('30d'),
    myRole: 'owner',
    members: [
      { personId: 'person-ada', name: 'Ada Quasar', role: 'owner' },
      { personId: 'person-bo', name: 'Bo Perigee', role: 'member' },
    ],
  },
  {
    key: 'LATER',
    name: 'Someday',
    createdAt: ago('20d'),
    myRole: 'owner',
    members: [{ personId: 'person-ada', name: 'Ada Quasar', role: 'owner' }],
  },
];

export const todoAllergens: LinkedTodo = {
  key: 'OPEN-1',
  title: 'Ask the kitchen which drinks contain nuts',
  state: 'open',
  listKey: 'OPEN',
  listName: 'Opening checklist',
  links: ['waits'],
};

export const todoCredit: LinkedTodo = {
  key: 'OPEN-2',
  title: 'Agree the station credit limit with the finance office',
  state: 'done',
  listKey: 'OPEN',
  listName: 'Opening checklist',
  links: ['pulled-in'],
};

export const todoSlow: LinkedTodo = {
  key: 'LATER-1',
  title: 'Find out who owns the lower-deck link',
  state: 'open',
  listKey: 'LATER',
  listName: 'Someday',
  links: ['filed'],
};

export const todos: LinkedTodo[] = [
  todoAllergens,
  todoCredit,
  todoSlow,
  { key: 'OPEN-3', title: 'Print the table codes on sturdier cards', state: 'open', listKey: 'OPEN', listName: 'Opening checklist', links: [] },
  { key: 'OPEN-4', title: 'Test the barista screen in the dark', state: 'dropped', listKey: 'OPEN', listName: 'Opening checklist', links: [] },
  { key: 'LATER-2', title: 'A drink named after each ring', state: 'open', listKey: 'LATER', listName: 'Someday', links: [] },
];

// ---- Dreams ----

export const dreams: Dream[] = [
  {
    id: 1,
    body: 'A person should never have to say their order twice.',
    author: 'Ada Quasar',
    source: null,
    projectId: 1,
    projectKey: 'CAFE',
    createdAt: ago('44d'),
    updatedAt: ago('44d'),
    wovenInto: ['CAFE-1'],
    remandedFrom: [],
  },
  {
    id: 2,
    body: 'The café should still work when the link to the lower decks drops.',
    author: 'Dev Apogee',
    source: null,
    projectId: 1,
    projectKey: 'CAFE',
    createdAt: ago('9d'),
    updatedAt: ago('9d'),
    wovenInto: ['CAFE-30'],
    remandedFrom: [],
  },
  {
    id: 3,
    body: 'A tiny star chart on the cup lid, showing where the station is right now.',
    author: 'Cass Nebula',
    source: null,
    projectId: null,
    projectKey: null,
    createdAt: ago('6d'),
    updatedAt: ago('6d'),
    wovenInto: [],
    remandedFrom: [],
  },
  {
    id: 4,
    body: 'Let a regular name their usual and get it with one press.',
    author: 'Bo Perigee',
    source: null,
    projectId: 1,
    projectKey: 'CAFE',
    createdAt: ago('5d'),
    updatedAt: ago('5d'),
    wovenInto: ['CAFE-22'],
    remandedFrom: [],
  },
];

// ---- Capabilities of the ambition ----

function capability(
  id: number,
  position: number,
  name: string,
  statement: string,
  howToTell: string,
  servedBy: string[],
  state: Capability['state'],
): Capability {
  return {
    id,
    position,
    statement,
    howToTell,
    name,
    shortName: name,
    createdBy: 'Ada Quasar',
    createdAt: ago('44d'),
    updatedAt: ago('10d'),
    state,
    newestVerdict:
      state === 'not_checked'
        ? null
        : {
            id,
            capabilityId: id,
            verdict: state,
            lookedAt: ago('3d'),
            sha: 'a41e9c2',
            author: 'Pipette',
            at: ago('3d'),
          },
    servedBy,
  };
}

export const capabilities: Record<string, Capability[]> = {
  'CAFE-1': [
    capability(
      1,
      1,
      'Order from a table',
      'A person at any table can start an order without leaving their seat.',
      'Scan a table code on a tablet and reach a menu that names the table.',
      ['CAFE-2'],
      'holds',
    ),
    capability(
      2,
      2,
      'Pay in one step',
      'A person can pay for an order in one step.',
      'Place an order with station credit and see it confirmed with no second page.',
      ['CAFE-2'],
      'does_not_hold',
    ),
    capability(
      3,
      3,
      'The barista sees it at once',
      'A barista sees a new order within seconds of it being placed.',
      'Place an order and time how long the barista screen takes to show it.',
      ['CAFE-12'],
      'cannot_tell',
    ),
    capability(
      4,
      4,
      'Everyone can use it',
      'A person who needs large text or a screen reader can order unaided.',
      'Complete an order with large text on, then again with a screen reader.',
      ['CAFE-25'],
      'holds',
    ),
    capability(
      5,
      5,
      'The menu follows the day',
      'The menu offers what suits the part of the station day it is.',
      'Check the menu at the start of two different day cycles.',
      ['CAFE-18'],
      'not_checked',
    ),
  ],
};
