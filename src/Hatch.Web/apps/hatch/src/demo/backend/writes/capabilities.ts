/* An ambition's capabilities: add, edit, reorder, remove, and which epics
   serve them. Positions stay 1..n; a capability's `servedBy` is the one place
   that says which epics serve it. */

import type { Capability, Issue } from '../../../types';
import { servedBy } from '../reads/issues';
import { badRequest, json, noContent, notFound, write, type Route, type RouteContext } from '../router';
import type { DemoState } from '../state';
import { asRecord, intList, textField } from './body';
import { addEvent, nowIso, numberOf, withIssue } from './shared';

const MAX_NAME = 60;
const SHORT = 60;

function listOf(state: DemoState, ambition: Issue): Capability[] {
  return (state.capabilities[ambition.key] ??= []);
}

/** The ambition's page is the only place capabilities live: any other type is a 400. */
function onAmbition(handle: (ambition: Issue, ctx: RouteContext) => Response): (ctx: RouteContext) => Response {
  return withIssue((issue, ctx) => (issue.type === 'ambition' ? handle(issue, ctx) : badRequest(`${issue.key} is not an ambition`)));
}

/** The name as written, else the start of the statement. */
function shortNameOf(name: string | null, statement: string): string {
  if (name !== null) return name;
  const line = statement.trim().split('\n')[0];
  return line.length <= SHORT ? line : `${line.slice(0, SHORT - 1).trimEnd()}…`;
}

function renumber(list: Capability[]): void {
  list.forEach((capability, index) => (capability.position = index + 1));
}

function add(ambition: Issue, { state, body }: RouteContext): Response {
  const statement = (textField(body, 'statement') ?? '').trim();
  const howToTell = (textField(body, 'howToTell') ?? '').trim();
  const name = (textField(body, 'name') ?? '').trim();
  if (statement === '') return badRequest('a capability needs a statement');
  if (howToTell === '') return badRequest('a capability needs a way to tell');
  if (name.length > MAX_NAME) return badRequest(`a name is at most ${MAX_NAME} characters`);

  const list = listOf(state, ambition);
  const now = nowIso();
  const id = Object.values(state.capabilities).flat().reduce((top, capability) => Math.max(top, capability.id), 0) + 1;
  const written = name === '' ? null : name;
  const capability: Capability = {
    id,
    position: list.length + 1,
    statement,
    howToTell,
    name: written,
    shortName: shortNameOf(written, statement),
    createdBy: state.me.name,
    createdAt: now,
    updatedAt: now,
    state: 'not_checked',
    newestVerdict: null,
    servedBy: [],
  };
  list.push(capability);
  addEvent(state, ambition.key, 'capability_added', { id, position: capability.position, statement }, now);
  return json(capability, 201);
}

function edit(ambition: Issue, { state, params, body }: RouteContext): Response {
  const capability = listOf(state, ambition).find((candidate) => String(candidate.id) === params.id);
  if (capability === undefined) return notFound(`There is no capability ${params.id}.`);

  const statement = textField(body, 'statement')?.trim() ?? null;
  const howToTell = textField(body, 'howToTell')?.trim() ?? null;
  const name = textField(body, 'name')?.trim() ?? null;
  if (statement === '') return badRequest('a capability needs a statement');
  if (howToTell === '') return badRequest('a capability needs a way to tell');
  if (name !== null && name.length > MAX_NAME) return badRequest(`a name is at most ${MAX_NAME} characters`);

  const was = { statement: capability.statement, howToTell: capability.howToTell, name: capability.name };
  if (statement !== null) capability.statement = statement;
  if (howToTell !== null) capability.howToTell = howToTell;
  if (name !== null) capability.name = name === '' ? null : name;
  capability.shortName = shortNameOf(capability.name, capability.statement);

  const now = nowIso();
  const to = { statement: capability.statement, howToTell: capability.howToTell, name: capability.name };
  if (JSON.stringify(was) !== JSON.stringify(to)) {
    capability.updatedAt = now;
    addEvent(state, ambition.key, 'capability_edited', { id: capability.id, position: capability.position, from: was, to }, now);
  }
  return json(capability);
}

function reorder(ambition: Issue, { state, body }: RouteContext): Response {
  const list = listOf(state, ambition);
  const ids = intList(body, 'ids');
  const held = list.map((capability) => capability.id);
  const everyOnce = ids !== null && ids.length === held.length && new Set(ids).size === ids.length && ids.every((id) => held.includes(id));
  if (!everyOnce) return badRequest('give every capability once, in the order you want them');

  const before = [...held];
  const ordered = ids.map((id) => list.find((capability) => capability.id === id)).filter((capability) => capability !== undefined);
  renumber(ordered);
  state.capabilities[ambition.key] = ordered;
  if (JSON.stringify(before) !== JSON.stringify(ids)) addEvent(state, ambition.key, 'capability_moved', { from: before, to: ids }, nowIso());
  return json(ordered);
}

function remove(ambition: Issue, { state, params }: RouteContext): Response {
  const list = listOf(state, ambition);
  const capability = list.find((candidate) => String(candidate.id) === params.id);
  if (capability === undefined) return notFound(`There is no capability ${params.id}.`);
  const kept = list.filter((candidate) => candidate !== capability);
  renumber(kept);
  state.capabilities[ambition.key] = kept;
  addEvent(state, ambition.key, 'capability_removed', { id: capability.id, position: capability.position, statement: capability.statement }, nowIso());
  return noContent();
}

/** Replaces the set of capabilities an epic serves. */
function serve(epic: Issue, { state, body }: RouteContext): Response {
  const ids = intList(body, 'capabilityIds');
  if (ids === null || asRecord(body) === null) return badRequest('give the capabilities this serves as a list of ids');
  const all = Object.values(state.capabilities).flat();
  const unknown = ids.find((id) => !all.some((capability) => capability.id === id));
  if (unknown !== undefined) return badRequest(`there is no capability ${unknown}`);

  const before = all.filter((capability) => capability.servedBy.includes(epic.key)).map((capability) => capability.id);
  for (const capability of all) {
    const others = capability.servedBy.filter((key) => key !== epic.key);
    capability.servedBy = ids.includes(capability.id) ? [...others, epic.key].sort((a, b) => numberOf(a) - numberOf(b)) : others;
  }
  const after = [...new Set(ids)];
  if (JSON.stringify([...before].sort()) !== JSON.stringify([...after].sort())) {
    addEvent(state, epic.key, 'serves_changed', { from: before, to: after }, nowIso());
  }
  return json(servedBy(state.capabilities, epic.key));
}

export const routes: Route[] = [
  write('POST', '/api/issues/:key/capabilities', onAmbition(add)),
  write('PUT', '/api/issues/:key/capabilities/order', onAmbition(reorder)),
  write('PATCH', '/api/issues/:key/capabilities/:id', onAmbition(edit)),
  write('DELETE', '/api/issues/:key/capabilities/:id', onAmbition(remove)),
  write('PUT', '/api/issues/:key/serves', withIssue(serve)),
];
