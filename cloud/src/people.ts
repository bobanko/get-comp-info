// People devices are linked to by number (migrations/0007_people.sql): device fields userId — who actually works
// at the computer — and ownerId — the person materially responsible for it by the issue register.
import { fail, nowIso } from './http';
import type { User } from './types';

export const PERSON_FIELDS = ['userId', 'ownerId'] as const;
export const MAX_PERSON_NAME = 200;
export const MAX_PERSON_NOTE = 500;

// The optional text fields of a person (migrations/0009_people_details.sql) with their longest length, empty when
// not known. Each column is named as its field.
export const PERSON_TEXT_FIELDS = { rank: 100, position: 200, section: 100, phone: 50, note: MAX_PERSON_NOTE } as const;
export type PersonTextField = keyof typeof PERSON_TEXT_FIELDS;
const TEXT_FIELDS = Object.keys(PERSON_TEXT_FIELDS) as PersonTextField[];
const COLUMNS = ['name', ...TEXT_FIELDS] as const;

export type PersonValue = { name: string } & Record<PersonTextField, string>;

export interface Person extends PersonValue {
  id: number;
  createdAt: string;
  createdBy: string;
  updatedAt: string;
  updatedBy: string;
  deleted: boolean;
}

interface PersonRow extends PersonValue {
  id: number;
  created_at: string;
  created_by: string;
  updated_at: string;
  updated_by: string;
  deleted_at: string | null;
}

function toPerson(row: PersonRow): Person {
  return {
    id: row.id,
    name: row.name,
    rank: row.rank,
    position: row.position,
    section: row.section,
    phone: row.phone,
    note: row.note,
    createdAt: row.created_at,
    createdBy: row.created_by,
    updatedAt: row.updated_at,
    updatedBy: row.updated_by,
    deleted: row.deleted_at !== null,
  };
}

// A device field that links a person: null or a person number.
export function validPersonRef(value: unknown): boolean {
  return value === null || (Number.isInteger(value) && (value as number) >= 1);
}

export function parsePersonId(text: string): number {
  if (!/^[1-9]\d{0,9}$/.test(text)) fail(400, 'invalid_id', 'A person number is required.');
  return Number(text);
}

// The name and the text fields of a new or changed person; only the given fields when partial.
export function validatePerson(body: Record<string, unknown>, partial: boolean): Partial<PersonValue> {
  const result: Partial<PersonValue> = {};
  if (!partial || 'name' in body) {
    const name = typeof body.name === 'string' ? body.name.trim().replace(/\s+/g, ' ') : '';
    if (name === '' || name.length > MAX_PERSON_NAME) fail(400, 'invalid_person', `A name up to ${MAX_PERSON_NAME} characters is required.`);
    result.name = name;
  }
  for (const field of TEXT_FIELDS) {
    if (partial && !(field in body)) continue;
    const value = body[field];
    if (value !== undefined && value !== null && typeof value !== 'string') fail(400, 'invalid_person', `The ${field} must be text.`);
    // Rank, position, section and phone are one line; the note keeps its spaces.
    const text = typeof value !== 'string' ? '' : field === 'note' ? value.trim() : value.trim().replace(/\s+/g, ' ');
    const max = PERSON_TEXT_FIELDS[field];
    if (text.length > max) fail(400, 'invalid_person', `The ${field} is up to ${max} characters.`);
    result[field] = text;
  }
  return result;
}

export async function listPeople(db: D1Database, includeDeleted: boolean): Promise<Person[]> {
  const sql = includeDeleted ? 'SELECT * FROM people ORDER BY id' : 'SELECT * FROM people WHERE deleted_at IS NULL ORDER BY id';
  const { results } = await db.prepare(sql).all<PersonRow>();
  return results.map(toPerson);
}

export async function getPerson(db: D1Database, id: number): Promise<Person | null> {
  const row = await db.prepare('SELECT * FROM people WHERE id = ?').bind(id).first<PersonRow>();
  return row ? toPerson(row) : null;
}

export async function createPerson(db: D1Database, value: PersonValue, user: User): Promise<Person> {
  const now = nowIso();
  const row = await db
    .prepare(
      `INSERT INTO people (${COLUMNS.join(', ')}, created_at, created_by, updated_at, updated_by)
       VALUES (${COLUMNS.map(() => '?').join(', ')}, ?, ?, ?, ?) RETURNING *`,
    )
    .bind(...COLUMNS.map((column) => value[column]), now, user.email, now, user.email)
    .first<PersonRow>();
  return toPerson(row as PersonRow);
}

export async function updatePerson(db: D1Database, id: number, value: Partial<PersonValue>, user: User): Promise<{ before: Person; after: Person }> {
  const before = await getPerson(db, id);
  if (!before || before.deleted) fail(404, 'not_found', 'Person not found.');
  const row = await db
    .prepare(`UPDATE people SET ${COLUMNS.map((column) => `${column} = ?`).join(', ')}, updated_at = ?, updated_by = ? WHERE id = ? RETURNING *`)
    .bind(...COLUMNS.map((column) => value[column] ?? before[column]), nowIso(), user.email, id)
    .first<PersonRow>();
  return { before, after: toPerson(row as PersonRow) };
}

// For the journal: the fields a change changed, { field: [before, after] }.
export function personChanges(before: Person, after: Person): Record<string, [string, string]> {
  const changes: Record<string, [string, string]> = {};
  for (const column of COLUMNS) if (before[column] !== after[column]) changes[column] = [before[column], after[column]];
  return changes;
}

// For the journal: the name and the set fields of a new person.
export function personDetails(person: Person): Partial<PersonValue> {
  return Object.fromEntries(COLUMNS.filter((column) => column === 'name' || person[column] !== '').map((column) => [column, person[column]]));
}

// Live devices that link this person as the user or the owner.
export async function devicesOfPerson(db: D1Database, id: number): Promise<{ id: string; hostname: string | null }[]> {
  const { results } = await db
    .prepare(
      `SELECT id, json_extract(data, '$.hostname') AS hostname FROM devices
        WHERE deleted_at IS NULL AND (json_extract(data, '$.userId') = ?1 OR json_extract(data, '$.ownerId') = ?1) ORDER BY id`,
    )
    .bind(id)
    .all<{ id: string; hostname: string | null }>();
  return results;
}

// Soft delete; a person still linked to a device is not deleted (unlink first).
export async function deletePerson(db: D1Database, id: number, user: User): Promise<Person> {
  const person = await getPerson(db, id);
  if (!person || person.deleted) fail(404, 'not_found', 'Person not found.');
  const linked = await devicesOfPerson(db, id);
  if (linked.length > 0) {
    fail(409, 'person_in_use', `The person is linked to ${linked.length} device(s): ${linked.map((d) => d.hostname || d.id).join(', ')}.`);
  }
  const items = await db.prepare('SELECT count(*) AS n FROM items WHERE deleted_at IS NULL AND owner_id = ?').bind(id).first<{ n: number }>();
  if ((items?.n ?? 0) > 0) fail(409, 'person_in_use', `The person is responsible for ${items?.n} item(s) of property.`);
  const now = nowIso();
  const row = await db
    .prepare('UPDATE people SET deleted_at = ?1, updated_at = ?1, updated_by = ?2 WHERE id = ?3 RETURNING *')
    .bind(now, user.email, id)
    .first<PersonRow>();
  return toPerson(row as PersonRow);
}

// The people a web change of a device links must exist and not be deleted.
export async function checkPersonRefs(db: D1Database, changes: Record<string, unknown>): Promise<void> {
  for (const field of PERSON_FIELDS) {
    const value = changes[field];
    if (value === undefined || value === null || !Number.isInteger(value)) continue;
    const person = await getPerson(db, value as number);
    if (!person || person.deleted) fail(400, 'unknown_person', `Person #${String(value)} does not exist.`);
  }
}
