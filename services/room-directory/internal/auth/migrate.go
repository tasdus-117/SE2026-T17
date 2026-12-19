package auth

import (
	"context"
	_ "embed"
)

//go:embed migrations/001_init_auth.sql
var initialSchema string

//go:embed migrations/002_settings.sql
var settingsSchema string

//go:embed migrations/003_first_run_tutorial.sql
var tutorialSchema string

func (s *Store) migrate(ctx context.Context) error {
	tx, err := s.db.BeginTx(ctx, nil)
	if err != nil {
		return err
	}
	defer tx.Rollback()
	if _, err = tx.ExecContext(ctx, `CREATE TABLE IF NOT EXISTS schema_migrations (version INTEGER PRIMARY KEY, applied_at INTEGER NOT NULL)`); err != nil {
		return err
	}
	for i, schema := range []string{initialSchema, settingsSchema, tutorialSchema} {
		version := i + 1
		var applied bool
		if err = tx.QueryRowContext(ctx, `SELECT EXISTS(SELECT 1 FROM schema_migrations WHERE version = ?)`, version).Scan(&applied); err != nil {
			return err
		}
		if applied {
			continue
		}
		if _, err = tx.ExecContext(ctx, schema); err != nil {
			return err
		}
		if _, err = tx.ExecContext(ctx, `INSERT INTO schema_migrations(version, applied_at) VALUES (?, unixepoch())`, version); err != nil {
			return err
		}
	}
	return tx.Commit()
}
