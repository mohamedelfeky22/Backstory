-- Backstory case store. One SQLite file in the user's configuration directory.
--
-- This is Build Spec Section 10 as written, including the columns Week 2 does not
-- populate. Creating the table Week 4 needs costs almost nothing now and avoids a
-- migration against a store that will by then hold a developer's own history.
--
-- That reasoning held for Week 4 and not for Week 3: last_used_at below arrived by
-- migration, because nothing before FR-003 needed to know when a project was last
-- CHOSEN as opposed to last analysed in. StoreSchema.AddLastUsedAt adds it to a store
-- written before it existed.
--
-- Section 10 requires the file be inspectable with any SQLite client, so the schema
-- is kept plain: no triggers, no views, no extensions.

PRAGMA journal_mode = WAL;      -- a reader is not blocked by a writer
PRAGMA foreign_keys = ON;

CREATE TABLE IF NOT EXISTS projects (
    id                INTEGER PRIMARY KEY,
    root_path         TEXT NOT NULL UNIQUE,   -- absolute; the scope for signature lookup
    name              TEXT,
    detected_language TEXT,
    build_system      TEXT,
    git_remote        TEXT,
    agent_profile_json TEXT,                  -- Week 4
    created_at        TEXT NOT NULL,          -- ISO 8601 UTC
    last_used_at      TEXT                    -- Week 3; null on rows written before it
);

-- last_used_at is written when a project is chosen and when a case is recorded, and it
-- is what "reopen on the last project" reads. Ordering derived it from the newest case
-- until Week 3, which could not answer for a project a developer had chosen and not yet
-- pasted into -- ListProjects still coalesces onto that derived value so a store from
-- Week 2, whose rows carry no timestamp here, keeps the order it already had.

CREATE TABLE IF NOT EXISTS cases (
    id            INTEGER PRIMARY KEY,
    project_id    INTEGER NOT NULL REFERENCES projects(id),
    kind          TEXT NOT NULL,              -- exception | build | test | generic
    signature     TEXT NOT NULL,              -- see ErrorSignature
    error_type    TEXT,
    error_message TEXT,                       -- redacted before it is stored
    raw_input     TEXT,                       -- redacted before it is stored
    status        TEXT NOT NULL,              -- new | analysed | sent | solved | discarded
    created_at    TEXT NOT NULL,
    solved_at     TEXT
);

-- The only lookup this feature performs, and the reason FR-019 holds: a signature is
-- meaningless without the project that produced it.
CREATE INDEX IF NOT EXISTS idx_cases_project_signature
    ON cases(project_id, signature);

CREATE TABLE IF NOT EXISTS frames (
    id            INTEGER PRIMARY KEY,
    case_id       INTEGER NOT NULL REFERENCES cases(id),
    ordinal       INTEGER NOT NULL,
    raw           TEXT NOT NULL,              -- redacted
    symbol        TEXT,
    file          TEXT,
    line          INTEGER,
    is_user_code  INTEGER NOT NULL,           -- 0 | 1
    resolved_path TEXT
);

CREATE INDEX IF NOT EXISTS idx_frames_case ON frames(case_id);

CREATE TABLE IF NOT EXISTS evidence (
    id           INTEGER PRIMARY KEY,
    case_id      INTEGER NOT NULL REFERENCES cases(id),
    kind         TEXT NOT NULL,               -- code_window | git_blame | git_commits
                                              -- working_diff | suspects
    payload_json TEXT NOT NULL                -- redacted before storage
);

CREATE INDEX IF NOT EXISTS idx_evidence_case ON evidence(case_id);

CREATE TABLE IF NOT EXISTS runs (
    id               INTEGER PRIMARY KEY,
    case_id          INTEGER NOT NULL REFERENCES cases(id),
    agent_label      TEXT,                    -- Week 4
    brief_text       TEXT NOT NULL,
    token_estimate   INTEGER NOT NULL,
    redaction_count  INTEGER NOT NULL,
    started_at       TEXT NOT NULL,
    ended_at         TEXT,                    -- Week 4
    outcome          TEXT,                    -- Week 4: completed | failed | stopped | failed_to_start
    exit_code        INTEGER,                 -- Week 4: null unless the process ran and exited itself
    output_text      TEXT,                    -- Week 4
    diff_text        TEXT,                    -- Week 4
    explanation_text TEXT                     -- Week 4
);

CREATE INDEX IF NOT EXISTS idx_runs_case ON runs(case_id);

-- Schema version, so a future migration knows what it is looking at.
CREATE TABLE IF NOT EXISTS schema_meta (
    key   TEXT PRIMARY KEY,
    value TEXT NOT NULL
);
INSERT OR IGNORE INTO schema_meta(key, value) VALUES ('version', '1');
