import { Hono, type Context } from 'hono';
import { audit } from '../audit';
import { consoleAuth } from '../auth';
import { listChanges, normalizeData, putDevice, validateDeviceId, type WriteResult } from '../devices';
import { fail, nowIso, readJsonObject } from '../http';
import { listPeople } from '../people';
import { clientVersion, getReleaseFor, getReleasePackage } from '../releases';
import { getSetting, NETWORK_KEY, type NetworkSettings } from '../settings';
import type { AppEnv } from '../types';

const DEFAULT_PAGE = 500;
const MAX_PAGE = 1000;

export const consoleApi = new Hono<AppEnv>();

consoleApi.use('*', consoleAuth);

consoleApi.get('/me', (c) => {
  const user = c.get('user');
  return c.json({ email: user.email, name: user.name, role: user.role, keyLabel: c.get('apiKey')?.label });
});

// Revokes the key of the request itself: comp-info.exe calls it with the old key once a new one is entered.
consoleApi.post('/key/revoke', async (c) => {
  const key = c.get('apiKey')!;
  await c.env.DB.prepare('UPDATE api_keys SET revoked_at = ? WHERE id = ? AND revoked_at IS NULL').bind(nowIso(), key.id).run();
  await audit(c, 'key.revoke', key.id, { label: key.label, owner: c.get('user').email });
  return c.json({ revoked: true });
});

consoleApi.get('/devices', async (c) => {
  const since = parseNonNegativeInt(c.req.query('since') ?? '0', 'since');
  const limit = Math.min(parseNonNegativeInt(c.req.query('limit') ?? String(DEFAULT_PAGE), 'limit') || DEFAULT_PAGE, MAX_PAGE);
  return c.json(await listChanges(c.env.DB, since, limit));
});

consoleApi.put('/devices/:id', async (c) => {
  const id = validateDeviceId(c.req.param('id'));
  const body = await readJsonObject(c);
  const baseRevision = body.baseRevision ?? null;
  if (baseRevision !== null && !(Number.isInteger(baseRevision) && (baseRevision as number) >= 1)) {
    fail(400, 'invalid_revision', 'baseRevision must be null or an integer from 1.');
  }
  if (body.restore !== undefined && typeof body.restore !== 'boolean') {
    fail(400, 'invalid_restore', 'restore must be true or false.');
  }
  if (body.duplicateCheck !== undefined && typeof body.duplicateCheck !== 'boolean') {
    fail(400, 'invalid_duplicate_check', 'duplicateCheck must be true or false.');
  }
  const data = normalizeData(id, body.data);
  const result = await putDevice(c.env.DB, id, baseRevision as number | null, data, {
    restore: body.restore === true,
    duplicateCheck: body.duplicateCheck === true,
    user: c.get('user'),
    source: 'console',
    apiKey: c.get('apiKey'),
  });
  return writeResponse(c, result);
});

consoleApi.get('/program/latest', async (c) => {
  const release = await getReleaseFor(c.env.DB, clientVersion(c.req.header('User-Agent')));
  if (!release) fail(404, 'no_release', 'No program versions are published in the cloud yet.');
  return c.json(release);
});

// Network profiles cached by the console for setting up LAN adapters offline.
// Names of the people device records link (userId, ownerId), cached by comp-info.exe in people.json.
consoleApi.get('/people', async (c) => {
  const people = await listPeople(c.env.DB, false);
  return c.json({ people: people.map((p) => ({ id: p.id, name: p.name, note: p.note })) });
});

consoleApi.get('/settings/network', async (c) => {
  const record = await getSetting<NetworkSettings>(c.env.DB, NETWORK_KEY);
  if (!record) fail(404, 'no_settings', 'Network settings are not set in the cloud yet.');
  return c.json(record);
});

consoleApi.get('/program/:version/package', async (c) => {
  const found = await getReleasePackage(c.env.DB, c.req.param('version'));
  if (!found) fail(404, 'not_found', 'No such program version.');
  return new Response(found.bytes, {
    headers: {
      'Content-Type': 'application/zip',
      'Content-Length': String(found.bytes.byteLength),
      'X-Content-SHA256': found.sha256,
    },
  });
});

export function writeResponse(c: Context<AppEnv>, result: WriteResult): Response {
  switch (result.status) {
    case 'ok':
      return c.json({ revision: result.device.revision, changed: result.changed, device: result.device });
    case 'conflict':
      return c.json(
        { error: { code: 'conflict', message: 'The record was already changed in the cloud.' }, current: result.current },
        409,
      );
    case 'deleted':
      return c.json(
        { error: { code: 'deleted', message: 'The record was deleted in the cloud.' }, current: result.current },
        410,
      );
    case 'duplicate':
      return c.json(
        { error: { code: 'duplicate', message: 'This computer already has another record in the cloud.' }, existing: result.existing },
        409,
      );
  }
}

function parseNonNegativeInt(value: string, name: string): number {
  if (!/^\d{1,15}$/.test(value)) {
    fail(400, 'invalid_query', `The ${name} parameter must be a non-negative integer.`);
  }
  return Number(value);
}
