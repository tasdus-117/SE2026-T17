package auth

import (
	"context"
	"crypto/rand"
	"crypto/sha256"
	"database/sql"
	"encoding/base64"
	"encoding/hex"
	"errors"
	"smallarena/room-directory/internal/identity"
	"strings"
	"time"

	"modernc.org/sqlite"
)

var (
	ErrInvalidInput = errors.New("invalid_input")
	ErrConflict     = errors.New("username_unavailable")
	ErrUnauthorized = errors.New("invalid_credentials")
	ErrOverloaded   = errors.New("auth_busy")
	ErrDisplayName  = errors.New("invalid_display_name")
)

type User = identity.User
type Tokens struct {
	SettingsRevision int64  `json:"settingsRevision"`
	TutorialStatus   string `json:"tutorialStatus"`
	AccessToken      string `json:"accessToken"`
	RefreshToken     string `json:"refreshToken"`
	ExpiresInSeconds int    `json:"expiresInSeconds"`
	User             User   `json:"user"`
}
type Service struct {
	store     *Store
	passwords *passwordEngine
	now       func() time.Time
	throttle  *throttle
}

func NewService(store *Store, c Config) (*Service, error) {
	p, err := newPasswordEngine(c)
	if err != nil {
		return nil, err
	}
	return &Service{store: store, passwords: p, now: time.Now, throttle: newThrottle()}, nil
}
func opaqueToken() (string, error) {
	var b [32]byte
	if _, err := rand.Read(b[:]); err != nil {
		return "", err
	}
	return base64.RawURLEncoding.EncodeToString(b[:]), nil
}
func tokenHash(token string) string {
	h := sha256.Sum256([]byte(token))
	return hex.EncodeToString(h[:])
}
func validToken(raw string) bool {
	b, err := base64.RawURLEncoding.DecodeString(raw)
	return len(raw) == 43 && err == nil && len(b) == 32
}

func (s *Service) Register(ctx context.Context, username, displayName, password string) (User, error) {
	displayName = strings.TrimSpace(displayName)
	if displayName == "" {
		displayName = username
	}
	if !usernamePattern.MatchString(username) || !validDisplayName(displayName) || !validPassword(password) {
		return User{}, ErrInvalidInput
	}
	hash, err := s.passwords.hash(ctx, password)
	if err != nil {
		return User{}, err
	}
	id, err := opaqueToken()
	if err != nil {
		return User{}, err
	}
	u := User{ID: id, Username: username, DisplayName: displayName}
	now := s.now().Unix()
	_, err = s.store.db.ExecContext(ctx, `INSERT INTO users(id,username,display_name,password_hash,created_at,updated_at,tutorial_status) VALUES (?,?,?,?,?,?,'pending')`, id, username, displayName, hash, now, now)
	var constraint *sqlite.Error
	if errors.As(err, &constraint) && constraint.Code() == 2067 {
		return User{}, ErrConflict
	}
	return u, err
}

func (s *Service) Login(ctx context.Context, username, password, fingerprint string) (Tokens, error) {
	if len(fingerprint) > 256 || !validLoginPassword(password) {
		return Tokens{}, ErrUnauthorized
	}
	var u User
	var phc, status string
	err := s.store.db.QueryRowContext(ctx, `SELECT id,username,display_name,password_hash,status FROM users WHERE username = ?`, username).Scan(&u.ID, &u.Username, &u.DisplayName, &phc, &status)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return Tokens{}, err
	}
	found := err == nil
	if !found {
		phc = s.passwords.dummy
	}
	valid, err := s.passwords.verify(ctx, password, phc)
	if err != nil {
		return Tokens{}, err
	}
	if !valid || !found || status != "active" {
		return Tokens{}, ErrUnauthorized
	}
	tokens, accessHash, refreshHash, err := newTokens(u)
	if err != nil {
		return Tokens{}, err
	}
	session, err := opaqueToken()
	if err != nil {
		return Tokens{}, err
	}
	family, err := opaqueToken()
	if err != nil {
		return Tokens{}, err
	}
	now := s.now().Unix()
	tx, err := s.store.db.BeginTx(ctx, nil)
	if err != nil {
		return Tokens{}, err
	}
	defer tx.Rollback()
	_, err = tx.ExecContext(ctx, `INSERT INTO auth_sessions(id,user_id,client_fingerprint,created_at,last_active_at,expires_at) SELECT ?,id,?,?,?,? FROM users WHERE id = ? AND status = ?`, session, fingerprint, now, now, now+8*3600, u.ID, "active")
	if err != nil {
		return Tokens{}, err
	}
	if err = readAccountState(ctx, tx, &tokens); err != nil {
		return Tokens{}, err
	}
	if err = insertTokens(ctx, tx, tokens, accessHash, refreshHash, session, family, now, now+3600); err != nil {
		return Tokens{}, err
	}
	if err = tx.Commit(); err != nil {
		return Tokens{}, err
	}
	return tokens, nil
}

func validLoginPassword(password string) bool {
	// Bound attacker-controlled input before Argon2; wrong short passwords still use the dummy/equal-cost path.
	return len(password) <= 512
}
func newTokens(user User) (Tokens, string, string, error) {
	a, err := opaqueToken()
	if err != nil {
		return Tokens{}, "", "", err
	}
	r, err := opaqueToken()
	if err != nil {
		return Tokens{}, "", "", err
	}
	return Tokens{AccessToken: a, RefreshToken: r, ExpiresInSeconds: 900, User: user}, tokenHash(a), tokenHash(r), nil
}
func readAccountState(ctx context.Context, tx *sql.Tx, tokens *Tokens) error {
	return tx.QueryRowContext(ctx, `SELECT COALESCE(s.revision,0), u.tutorial_status
		FROM users u LEFT JOIN user_settings s ON s.user_id=u.id WHERE u.id=?`, tokens.User.ID).
		Scan(&tokens.SettingsRevision, &tokens.TutorialStatus)
}
func insertTokens(ctx context.Context, tx *sql.Tx, t Tokens, ah, rh, session, family string, now, refreshExpiry int64) error {
	if _, err := tx.ExecContext(ctx, `INSERT INTO access_tokens(token_hash,session_id,user_id,issued_at,expires_at) VALUES (?,?,?,?,?)`, ah, session, t.User.ID, now, now+900); err != nil {
		return err
	}
	_, err := tx.ExecContext(ctx, `INSERT INTO refresh_tokens(token_hash,session_id,family_id,issued_at,expires_at) VALUES (?,?,?,?,?)`, rh, session, family, now, refreshExpiry)
	return err
}
func revoke(ctx context.Context, tx *sql.Tx, session string, now int64) error {
	if _, err := tx.ExecContext(ctx, `UPDATE auth_sessions SET revoked_at = COALESCE(revoked_at,?) WHERE id = ?`, now, session); err != nil {
		return err
	}
	_, err := tx.ExecContext(ctx, `DELETE FROM access_tokens WHERE session_id = ?`, session)
	return err
}

func (s *Service) Refresh(ctx context.Context, raw string) (Tokens, error) {
	if !validToken(raw) {
		return Tokens{}, ErrUnauthorized
	}
	now := s.now().Unix()
	hash := tokenHash(raw)
	tx, err := s.store.db.BeginTx(ctx, nil)
	if err != nil {
		return Tokens{}, err
	}
	defer tx.Rollback()
	var u User
	var session, family, status string
	var consumed, revoked sql.NullInt64
	var refreshExpiry, absolute, active int64
	err = tx.QueryRowContext(ctx, `SELECT u.id,u.username,u.display_name,r.session_id,r.family_id,r.consumed_at,r.expires_at,s.revoked_at,s.expires_at,s.last_active_at,u.status FROM refresh_tokens r JOIN auth_sessions s ON s.id=r.session_id JOIN users u ON u.id=s.user_id WHERE r.token_hash = ?`, hash).Scan(&u.ID, &u.Username, &u.DisplayName, &session, &family, &consumed, &refreshExpiry, &revoked, &absolute, &active, &status)
	if errors.Is(err, sql.ErrNoRows) {
		return Tokens{}, ErrUnauthorized
	}
	if err != nil {
		return Tokens{}, err
	}
	if consumed.Valid {
		// One family belongs to one session; retain consumed proofs until absolute expiry.
		if err = revoke(ctx, tx, session, now); err != nil {
			return Tokens{}, err
		}
		if err = tx.Commit(); err != nil {
			return Tokens{}, err
		}
		return Tokens{}, ErrUnauthorized
	}
	if revoked.Valid || now >= refreshExpiry || now >= absolute || now >= active+3600 || status != "active" {
		return Tokens{}, ErrUnauthorized
	}
	tokens, ah, rh, err := newTokens(u)
	if err != nil {
		return Tokens{}, err
	}
	if _, err = tx.ExecContext(ctx, `UPDATE refresh_tokens SET consumed_at = ?, replaced_by = ? WHERE token_hash = ? AND consumed_at IS NULL`, now, rh, hash); err != nil {
		return Tokens{}, err
	}
	if _, err = tx.ExecContext(ctx, `UPDATE auth_sessions SET last_active_at = ? WHERE id = ?`, now, session); err != nil {
		return Tokens{}, err
	}
	if err = readAccountState(ctx, tx, &tokens); err != nil {
		return Tokens{}, err
	}
	if err = insertTokens(ctx, tx, tokens, ah, rh, session, family, now, min(now+3600, absolute)); err != nil {
		return Tokens{}, err
	}
	if err = tx.Commit(); err != nil {
		return Tokens{}, err
	}
	return tokens, nil
}

func (s *Service) AuthenticateAccessToken(ctx context.Context, raw string) (User, error) {
	if !validToken(raw) {
		return User{}, ErrUnauthorized
	}
	var u User
	now := s.now().Unix()
	err := s.store.db.QueryRowContext(ctx, `SELECT u.id,u.username,u.display_name,s.id FROM access_tokens a JOIN auth_sessions s ON s.id=a.session_id JOIN users u ON u.id=a.user_id WHERE a.token_hash = ? AND a.expires_at > ? AND s.expires_at > ? AND s.last_active_at > ? AND s.revoked_at IS NULL AND u.status = ?`, tokenHash(raw), now, now, now-3600, "active").Scan(&u.ID, &u.Username, &u.DisplayName, &u.AuthSessionID)
	if errors.Is(err, sql.ErrNoRows) {
		return User{}, ErrUnauthorized
	}
	return u, err
}
func (s *Service) Logout(ctx context.Context, raw string) error {
	if !validToken(raw) {
		return ErrUnauthorized
	}
	now := s.now().Unix()
	tx, err := s.store.db.BeginTx(ctx, nil)
	if err != nil {
		return err
	}
	defer tx.Rollback()
	var session string
	err = tx.QueryRowContext(ctx, `SELECT a.session_id FROM access_tokens a JOIN auth_sessions s ON s.id=a.session_id WHERE a.token_hash = ? AND a.expires_at > ? AND s.expires_at > ? AND s.last_active_at > ? AND s.revoked_at IS NULL`, tokenHash(raw), now, now, now-3600).Scan(&session)
	if errors.Is(err, sql.ErrNoRows) {
		return ErrUnauthorized
	}
	if err != nil {
		return err
	}
	if err = revoke(ctx, tx, session, now); err != nil {
		return err
	}
	return tx.Commit()
}
