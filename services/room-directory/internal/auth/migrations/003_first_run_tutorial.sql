ALTER TABLE users ADD COLUMN tutorial_status TEXT NOT NULL DEFAULT 'legacy'
    CHECK (tutorial_status IN ('legacy', 'pending', 'completed'));
