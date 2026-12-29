import { env } from 'cloudflare:test';
import { exports } from 'cloudflare:workers';
import { importJWK, SignJWT, type JWK } from 'jose';
import { describe, expect, it } from 'vitest';
import { sha256Hex } from '../src/crypto';
import { addKey, addUser, consoleRequest, harvesterKey, webRequest } from './helpers';
import { buildRelease } from './zip-builder';

let counter = Math.floor(Math.random() * 5000);
const nextVersion = () => `2026.12.30.${++counter}`;

async function githubToken(tag: string, repository: string): Promise<string> {
  const jwk = JSON.parse(env.TEST_GITHUB_PRIVATE_JWK) as JWK;
  return new SignJWT({ repository, ref_type: 'tag', ref: `refs/tags/${tag}` })
    .setProtectedHeader({ alg: 'RS256', kid: 'github-test' })
    .setIssuer('https://token.actions.githubusercontent.com')
    .setAudience('comp-info-release')
    .setIssuedAt()
    .setExpirationTime('10m')
    .sign(await importJWK(jwk, 'RS256'));
}

async function publish(version: string, options: { repository?: string; tag?: string; files?: Record<string, string>; token?: string; path?: string } = {}) {
  const token = options.token ?? (await githubToken(options.tag ?? `v${version}`, options.repository ?? 'example/private-program'));
  const response = await exports.default.fetch(
    new Request('https://comp-info.test' + (options.path ?? '/api/client/zayavki/release'), {
      method: 'POST',
      headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/zip' },
      body: await buildRelease(version, options.files ?? { 'Zayavki.exe': 'MZ ' + version }, { manifest: { notes: ['one', 'two'] } }),
    }),
  );
  return { status: response.status, body: (await response.json()) as any };
}

async function updateKey() {
  const admin = await addUser('admin');
  const created = await webRequest(admin, 'POST', '/keys', { label: 'Site', scope: 'zayavki' });
  expect(created.status).toBe(201);
  expect(created.body.scope).toBe('zayavki');
  return { admin, id: created.body.id as string, key: created.body.key as string };
}

const download = (key: string | null, version: string) =>
  exports.default.fetch(
    new Request(`https://comp-info.test/api/client/zayavki/${version}/exe`, { headers: key ? { Authorization: `Bearer ${key}` } : {} }),
  );

describe('«Заявки» releases', () => {
  it('are downloaded with a key of their own', async () => {
    const version = nextVersion();
    expect((await publish(version)).status).toBe(201);
    const { key } = await updateKey();
    const latest = await consoleRequest(key, 'GET', '/zayavki/latest');
    expect(latest.status).toBe(200);
    const exe = 'MZ ' + version;
    expect(latest.body).toMatchObject({ version, size: exe.length, notes: 'one\ntwo', sha256: await sha256Hex(new TextEncoder().encode(exe)) });
    // the program reads flat JSON only
    expect(Object.values(latest.body).every((value) => typeof value !== 'object')).toBe(true);
    const response = await download(key, version);
    expect(response.status).toBe(200);
    expect(await response.text()).toBe(exe);
    expect((await download(key, '1999.01.01.1')).status).toBe(404);
  });

  it('are closed to everybody else', async () => {
    const version = nextVersion();
    await publish(version);
    const { key: compInfoKey } = await harvesterKey();
    const adminKey = await addKey(await addUser('admin'));
    for (const key of [compInfoKey, adminKey]) {
      expect((await consoleRequest(key, 'GET', '/zayavki/latest')).body.error.code).toBe('key_scope');
      expect((await download(key, version)).status).toBe(403);
    }
    expect((await consoleRequest(null, 'GET', '/zayavki/latest')).status).toBe(401);
    expect((await download(null, version)).status).toBe(401);
    expect((await consoleRequest('ci_wrong', 'GET', '/zayavki/latest')).status).toBe(401);
  });

  it('keys open no Comp Info data', async () => {
    const { key } = await updateKey();
    for (const [method, path] of [['GET', '/me'], ['GET', '/devices'], ['PUT', '/devices/x'], ['GET', '/people'], ['GET', '/settings/network'], ['GET', '/program/latest'], ['GET', '/program/2026.12.01.1/package'], ['POST', '/key/revoke']]) {
      const answer = await consoleRequest(key, method, path, method === 'PUT' ? {} : undefined);
      expect([path, answer.status, answer.body.error.code]).toEqual([path, 403, 'key_scope']);
    }
  });

  it('keys stop working when revoked or when the admin is disabled', async () => {
    await publish(nextVersion());
    const one = await updateKey();
    await webRequest(one.admin, 'DELETE', `/keys/${one.id}`);
    expect((await consoleRequest(one.key, 'GET', '/zayavki/latest')).status).toBe(401);
    const two = await updateKey();
    await env.DB.prepare('UPDATE users SET active = 0 WHERE email = ?').bind(two.admin).run();
    expect((await consoleRequest(two.key, 'GET', '/zayavki/latest')).status).toBe(403);
  });

  it('keys are made by admins only, the usual keys stay as they were', async () => {
    const editor = await addUser('editor');
    expect((await webRequest(editor, 'POST', '/keys', { label: 'x', scope: 'zayavki' })).status).toBe(403);
    expect((await webRequest(await addUser('admin'), 'POST', '/keys', { label: 'x', scope: 'other' })).status).toBe(400);
    const usual = await webRequest(editor, 'POST', '/keys', { label: 'x' });
    expect(usual.body.scope).toBe('full');
    expect((await consoleRequest(usual.body.key, 'GET', '/me')).status).toBe(200);
  });

  it('are published only by tag builds of their own repository', async () => {
    const version = nextVersion();
    expect((await publish(version, { repository: 'bobanko/get-comp-info' })).status).toBe(403);
    expect((await publish(version, { token: 'x' })).status).toBe(401);
    expect((await publish(version, { tag: 'v2020.01.01.1' })).body.error.code).toBe('tag_mismatch');
    expect((await publish(version, { files: { 'comp-info.exe': 'MZ' } })).body.error.code).toBe('invalid_manifest');
    // and that repository publishes nothing of Comp Info
    expect((await publish(version, { path: '/api/release' })).status).toBe(403);
    expect((await publish(version, { path: '/api/suspector-release' })).status).toBe(403);
    expect((await publish(version)).status).toBe(201);
    expect((await publish(version)).status).toBe(409);
  });

  it('are listed for admins and in the journal', async () => {
    const older = nextVersion();
    const newer = nextVersion();
    await publish(older);
    await publish(newer);
    const { admin, key } = await updateKey();
    expect((await webRequest(await addUser('editor'), 'GET', '/zayavki-releases')).status).toBe(403);
    expect((await webRequest(admin, 'GET', '/zayavki-releases')).body.releases.find((r: any) => r.version === newer).isCurrent).toBe(true);
    expect((await webRequest(admin, 'POST', `/zayavki-releases/${older}/make-current`)).body.current.version).toBe(older);
    expect((await consoleRequest(key, 'GET', '/zayavki/latest')).body.version).toBe(older);
    const journal = (await webRequest(admin, 'GET', '/audit?category=programs')).body.entries as any[];
    expect(journal.some((e) => e.kind === 'zayavki-release' && e.target === newer)).toBe(true);
    expect(journal.some((e) => e.action === 'zayavki-release.current' && e.target === older)).toBe(true);
  });
});
