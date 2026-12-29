-- «Заявки», a program of its own private repository: its versions are given only to its own keys.
CREATE TABLE zayavki_releases (
  version       TEXT PRIMARY KEY,
  commit_sha    TEXT NOT NULL,
  manifest      TEXT NOT NULL,
  package       BLOB NOT NULL,
  sha256        TEXT NOT NULL,
  size          INTEGER NOT NULL,
  published_at  TEXT NOT NULL,
  is_current    INTEGER NOT NULL DEFAULT 0 CHECK (is_current IN (0, 1))
);

CREATE UNIQUE INDEX zayavki_releases_single_current ON zayavki_releases (is_current) WHERE is_current = 1;

-- What a key opens: 'full' — everything of the Comp Info program (all the keys until now);
-- 'zayavki' — only the versions of «Заявки», no device data.
ALTER TABLE api_keys ADD COLUMN scope TEXT NOT NULL DEFAULT 'full' CHECK (scope IN ('full', 'zayavki'));
