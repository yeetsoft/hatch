/* The people of the demo. Plainly invented: space puns, with addresses at the
   reserved example domain. The first is who the demo signs in as. */

import type { Me, Person } from '../../types';
import { buildPerson } from './build';
import { ago } from './time';

export const people: Person[] = [
  buildPerson({ id: 'person-ada', name: 'Ada Quasar', email: 'ada@example.com', role: 'admin', sessionCount: 2, lastSignInAt: ago('5m') }),
  buildPerson({ id: 'person-bo', name: 'Bo Perigee', email: 'bo@example.com', role: 'user', lastSignInAt: ago('3h') }),
  buildPerson({ id: 'person-cass', name: 'Cass Nebula', email: 'cass@example.org', role: 'user', lastSignInAt: ago('1d') }),
  buildPerson({ id: 'person-dev', name: 'Dev Apogee', email: 'dev@example.net', role: 'user', lastSignInAt: ago('4d') }),
  buildPerson({ id: 'person-esme', name: 'Esme Lagrange', email: 'esme@example.com', role: 'pending', createdAt: ago('1d'), lastSignInAt: null, sessionCount: 0 }),
];

/** Who is at the browser: the first person, signed in with nothing to sign out of. */
export const me: Me = {
  kind: 'person',
  name: 'Ada Quasar',
  role: 'admin',
  configured: true,
  canSignOut: false,
  canSignIn: false,
  scope: { mode: 'all', projectIds: [] },
  home: 'board',
};
