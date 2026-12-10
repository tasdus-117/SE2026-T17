package auth

import (
	"context"
	"strings"
)

func (s *Service) UpdateDisplayName(ctx context.Context, token, name string) (User, error) {
	u, err := s.AuthenticateAccessToken(ctx, token)
	if err != nil {
		return User{}, err
	}
	name = strings.TrimSpace(name)
	if !validDisplayNameLength(name, 24) {
		return User{}, ErrDisplayName
	}
	now := s.now().Unix()
	// Check the bearer again atomically with the write so concurrent logout cannot authorize a late update.
	result, err := s.store.db.ExecContext(ctx, `UPDATE users SET display_name = ?, updated_at = ? WHERE id = ? AND status = ? AND EXISTS (SELECT 1 FROM access_tokens a JOIN auth_sessions s ON s.id = a.session_id WHERE a.token_hash = ? AND a.user_id = users.id AND a.expires_at > ? AND s.expires_at > ? AND s.last_active_at > ? AND s.revoked_at IS NULL)`, name, now, u.ID, "active", tokenHash(token), now, now, now-3600)
	if err != nil {
		return User{}, err
	}
	count, err := result.RowsAffected()
	if err != nil {
		return User{}, err
	}
	if count != 1 {
		return User{}, ErrUnauthorized
	}
	u.DisplayName = name
	return u, nil
}
