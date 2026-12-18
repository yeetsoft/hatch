/* Chat is not set up in the demo: no workspace, no link, no room, no schedule. */

import type { ChatDelivery, ChatManifest, MeChat } from '../../../types';
import { get, json, type Route } from '../router';

export const routes: Route[] = [
  get('/api/me/chat', () => {
    const chat: MeChat = { linksOn: false, workspaces: [] };
    return json(chat);
  }),
  get('/api/chat/workspaces', () => json([])),
  get('/api/chat/workspaces/:id/channels', () => json([])),
  get('/api/chat/workspaces/:id/rooms', () => json([])),
  get('/api/chat/links', () => json([])),
  get('/api/chat/report-schedules', () => json([])),
  get('/api/chat/manifest', () => {
    const manifest: ChatManifest = { provider: '', manifest: '', appName: 'Hatch', appNameSet: false };
    return json(manifest);
  }),
  get('/api/chat/delivery', () => {
    const delivery: ChatDelivery = { linksOn: false, workspaces: [] };
    return json(delivery);
  }),
];
