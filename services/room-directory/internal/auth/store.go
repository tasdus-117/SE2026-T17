package auth

import (
	"context"
	"database/sql"
	"fmt"
	"log"
	"net/url"
	"os"
	"path/filepath"
	"runtime"
	"strings"
	"time"

	_ "modernc.org/sqlite"
)

type Store struct {
	db   *sql.DB
	path string
}

func (s *Store) Path() string { return s.path }

func OpenStore(ctx context.Context, path string) (*Store, error) {
	abs, err := filepath.Abs(path)
	if err != nil {
		return nil, err
	}
	if err = os.MkdirAll(filepath.Dir(abs), 0700); err != nil {
		return nil, err
	}
	if runtime.GOOS != "windows" {
		info, err := os.Stat(filepath.Dir(abs))
		if err != nil {
			return nil, err
		}
		if info.Mode().Perm() != 0700 {
			return nil, fmt.Errorf("auth database parent must be a private 0700 directory")
		}
	}
	if info, e := os.Lstat(abs); e == nil && !info.Mode().IsRegular() {
		return nil, fmt.Errorf("auth database must be a regular file")
	} else if e != nil && !os.IsNotExist(e) {
		return nil, e
	}
	f, err := os.OpenFile(abs, os.O_CREATE|os.O_RDWR, 0600)
	if err != nil {
		return nil, err
	}
	err = f.Chmod(0600)
	closeErr := f.Close()
	if err != nil {
		return nil, err
	}
	if closeErr != nil {
		return nil, closeErr
	}
	u := url.URL{Scheme: "file", Path: filepath.ToSlash(abs)}
	if !strings.HasPrefix(u.Path, "/") {
		u.Path = "/" + u.Path
	}
	q := url.Values{"_pragma": {"journal_mode(WAL)", "synchronous(FULL)", "busy_timeout(5000)", "foreign_keys(ON)"}, "_txlock": {"immediate"}}
	u.RawQuery = q.Encode()
	db, err := sql.Open("sqlite", u.String())
	if err != nil {
		return nil, err
	}
	// SQLite has one writer. Keep transactions short; hashing never occupies this connection.
	db.SetMaxOpenConns(1)
	db.SetMaxIdleConns(1)
	s := &Store{db: db, path: abs}
	if err = db.PingContext(ctx); err != nil {
		db.Close()
		return nil, fmt.Errorf("open auth SQLite: %w", err)
	}
	err = s.migrate(ctx)
	if err != nil {
		db.Close()
		return nil, err
	}
	return s, nil
}

func (s *Store) Close() error { return s.db.Close() }

func (s *Store) cleanup(ctx context.Context, now int64) error {
	tx, err := s.db.BeginTx(ctx, nil)
	if err != nil {
		return err
	}
	defer tx.Rollback()
	if _, err = tx.ExecContext(ctx, `DELETE FROM access_tokens WHERE expires_at <= ?`, now); err != nil {
		return err
	}
	// Keep consumed proofs until session expiry so old-token replay still revokes its family.
	if _, err = tx.ExecContext(ctx, `DELETE FROM auth_sessions WHERE expires_at <= ? OR last_active_at <= ? OR revoked_at IS NOT NULL`, now, now-3600); err != nil {
		return err
	}
	return tx.Commit()
}

func (s *Service) RunCleanup(ctx context.Context) {
	ticker := time.NewTicker(time.Minute)
	defer ticker.Stop()
	for {
		select {
		case <-ctx.Done():
			return
		case <-ticker.C:
			if err := s.store.cleanup(ctx, s.now().Unix()); err != nil && ctx.Err() == nil {
				log.Print("auth token cleanup failed")
			}
		}
	}
}
