// Versions of «Заявки»: a closed channel. The program lives in its own private repository; its GitHub Actions publish
// here, and only keys of the scope 'zayavki' download. Those keys open nothing else (src/auth.ts).
// Everything is under /api/client/zayavki, a path Cloudflare Access leaves open.
import { Hono } from 'hono';
import { keyAuth } from './auth';
import { sha256Hex } from './crypto';
import { fail, nowIso } from './http';
import { getCurrentRelease, githubReleaseAuth, validatePackage, type Manifest } from './releases';
import type { AppEnv } from './types';
import { readZip } from './zip';

const TABLE = 'zayavki_releases';

export function isZayavkiFile(path: string): boolean {
  return path.toLowerCase() === 'zayavki.exe';
}

export async function storeZayavkiRelease(db: D1Database, bytes: Uint8Array, tag: string | null) {
  const manifest = await validatePackage(bytes, isZayavkiFile);
  if (tag !== null && tag !== `v${manifest.version}`) {
    fail(400, 'tag_mismatch', `The tag ${tag} does not match the version ${manifest.version} in manifest.json.`);
  }
  const existing = await db.prepare(`SELECT version FROM ${TABLE} WHERE version = ?`).bind(manifest.version).first();
  if (existing) fail(409, 'release_exists', `Version ${manifest.version} is already published.`);
  const sha256 = await sha256Hex(bytes);
  const publishedAt = nowIso();
  await db.batch([
    db.prepare(`UPDATE ${TABLE} SET is_current = 0 WHERE is_current = 1`),
    db
      .prepare(
        `INSERT INTO ${TABLE} (version, commit_sha, manifest, package, sha256, size, published_at, is_current)
         VALUES (?, ?, ?, ?, ?, ?, ?, 1)`,
      )
      .bind(manifest.version, manifest.commit, JSON.stringify(manifest), bytes, sha256, bytes.byteLength, publishedAt),
  ]);
  return { version: manifest.version, sha256, size: bytes.byteLength, publishedAt };
}

export const zayavkiApi = new Hono<AppEnv>();

// The repository is private, so its name is a secret of the Worker (ZAYAVKI_REPOSITORY), not a line of wrangler.jsonc.
zayavkiApi.post('/release', githubReleaseAuth((env) => env.ZAYAVKI_REPOSITORY), async (c) => {
  const bytes = new Uint8Array(await c.req.arrayBuffer());
  return c.json(await storeZayavkiRelease(c.env.DB, bytes, c.get('releaseTag') ?? null), 201);
});

// Flat on purpose: the program reads only flat JSON. sha256 and size are those of the exe, not of the archive.
zayavkiApi.get('/latest', keyAuth('zayavki'), async (c) => {
  const release = await getCurrentRelease(c.env.DB, TABLE);
  const row = release && (await c.env.DB.prepare(`SELECT manifest FROM ${TABLE} WHERE version = ?`).bind(release.version).first<{ manifest: string }>());
  if (!row) fail(404, 'no_release', 'No versions are published yet.');
  const manifest = JSON.parse(row.manifest) as Manifest;
  const exe = manifest.files.find((file) => isZayavkiFile(file.path))!;
  c.header('Cache-Control', 'no-store');
  return c.json({ version: manifest.version, sha256: exe.sha256, size: exe.size, publishedAt: release!.publishedAt, notes: manifest.notes.join('\n') });
});

zayavkiApi.get('/:version/exe', keyAuth('zayavki'), async (c) => {
  const row = await c.env.DB.prepare(`SELECT package FROM ${TABLE} WHERE version = ?`)
    .bind(c.req.param('version'))
    .first<{ package: ArrayBuffer | number[] }>();
  if (!row) fail(404, 'not_found', 'No such version.');
  const exe = (await readZip(new Uint8Array(row.package))).find((entry) => isZayavkiFile(entry.name));
  if (!exe) fail(500, 'invalid_package', 'The archive has no program.');
  return new Response(exe.data, {
    headers: {
      'Content-Type': 'application/vnd.microsoft.portable-executable',
      'Content-Length': String(exe.data.byteLength),
      'Cache-Control': 'no-store',
    },
  });
});

// (nothing here falls through to the Comp Info API)
zayavkiApi.all('*', () => fail(404, 'not_found', 'Unknown API path.'));
