package auth

import (
	"database/sql"
	"encoding/json"
	"errors"
	"net/http"
	"regexp"
	"strings"
)

type accountSettings struct {
	Fov         float64  `json:"fov"`
	Sensitivity float64  `json:"sensitivity"`
	Master      float64  `json:"master"`
	Sfx         float64  `json:"sfx"`
	UI          float64  `json:"ui"`
	SprintFx    *bool    `json:"sprintFx"`
	Nameplates  *bool    `json:"nameplates"`
	InvertY     *bool    `json:"invertY"`
	ShowFps     *bool    `json:"showFps"`
	ShowPing    *bool    `json:"showPing"`
	Keys        []string `json:"keys"`
}
type settingsDocument struct {
	SchemaVersion int             `json:"schemaVersion"`
	Revision      *int64          `json:"revision"`
	Settings      accountSettings `json:"settings"`
}

var supportedKey = regexp.MustCompile(`^(<mouse>/(left|middle|right|forward|back)button|<keyboard>/([a-z]|[0-9]|space|enter|backspace|backquote|quote|semicolon|comma|period|slash|backslash|leftbracket|rightbracket|minus|equals|(left|right)(shift|alt|ctrl|meta)|capslock|numlock|printscreen|scrolllock|pause|insert|home|end|pageup|pagedown|delete|(up|down|left|right)arrow|numpad([0-9]|enter|divide|multiply|plus|minus|period|equals)|f([1-9]|1[0-2])))$`)

func (a accountSettings) valid() bool {
	if a.Fov < 60 || a.Fov > 100 || a.Sensitivity < .2 || a.Sensitivity > 3 || a.Master < 0 || a.Master > 1 || a.Sfx < 0 || a.Sfx > 1 || a.UI < 0 || a.UI > 1 || a.SprintFx == nil || a.Nameplates == nil || a.InvertY == nil || a.ShowFps == nil || a.ShowPing == nil || len(a.Keys) != 10 {
		return false
	}
	used := map[string]bool{"<keyboard>/j": true, "<keyboard>/rightshift": true, "<keyboard>/f11": true}
	for _, key := range a.Keys {
		k := strings.ToLower(key)
		if used[k] || !supportedKey.MatchString(k) {
			return false
		}
		used[k] = true
	}
	return true
}
func (s *Service) settings(w http.ResponseWriter, r *http.Request) {
	ctx := r.Context()
	u, err := s.AuthenticateAccessToken(ctx, bearer(r))
	if err != nil {
		fail(w, err)
		return
	}
	db := s.store.db
	var revision int64
	doc := settingsDocument{SchemaVersion: 1, Revision: &revision}
	if r.Method == http.MethodGet {
		var body string
		err = db.QueryRowContext(ctx, `SELECT settings_json,revision,schema_version FROM user_settings WHERE user_id=?`, u.ID).Scan(&body, &revision, &doc.SchemaVersion)
		if err == sql.ErrNoRows {
			on, off := true, false
			doc.Settings = accountSettings{60, 1, 1, 1, 1, &on, &on, &off, &off, &off, []string{"<Keyboard>/w", "<Keyboard>/s", "<Keyboard>/a", "<Keyboard>/d", "<Keyboard>/space", "<Mouse>/leftButton", "<Keyboard>/e", "<Keyboard>/g", "<Keyboard>/leftShift", "<Mouse>/rightButton"}}
		} else if err != nil {
			fail(w, err)
			return
		} else if doc.SchemaVersion != 1 || revision <= 0 || json.Unmarshal([]byte(body), &doc.Settings) != nil || !doc.Settings.valid() {
			fail(w, errors.New("invalid stored settings document"))
			return
		}
		reply(w, 200, doc)
		return
	}
	doc = settingsDocument{Settings: accountSettings{Master: -1, Sfx: -1, UI: -1}}
	if !decode(w, r, &doc) {
		return
	}
	if doc.Revision == nil || *doc.Revision < 0 || doc.SchemaVersion != 1 || !doc.Settings.valid() {
		fail(w, ErrInvalidInput)
		return
	}
	data, err := json.Marshal(doc.Settings)
	if err != nil {
		fail(w, ErrInvalidInput)
		return
	}
	// Acknowledge only after the conditional write has committed durably.
	tx, err := db.BeginTx(ctx, nil)
	if err != nil {
		fail(w, err)
		return
	}
	defer tx.Rollback()
	if *doc.Revision == 0 {
		err = tx.QueryRowContext(ctx, `INSERT INTO user_settings VALUES(?,?,1,1,unixepoch()) ON CONFLICT(user_id) DO NOTHING RETURNING revision`, u.ID, string(data)).Scan(&revision)
	} else {
		err = tx.QueryRowContext(ctx, `UPDATE user_settings SET settings_json=?,revision=revision+1,updated_at=unixepoch() WHERE user_id=? AND revision=? AND schema_version=1 RETURNING revision`, string(data), u.ID, *doc.Revision).Scan(&revision)
	}
	if err == sql.ErrNoRows {
		reply(w, 409, map[string]string{"error": "revision_conflict"})
		return
	}
	if err != nil {
		fail(w, err)
		return
	}
	if err = tx.Commit(); err != nil {
		fail(w, err)
		return
	}
	doc.Revision = &revision
	reply(w, 200, doc)
}

// Only a one-use, connection-bound proof crosses KCP. Both humans authenticate independently over HTTP.
func (s *Service) lanProof(w http.ResponseWriter, r *http.Request) {
	ctx := r.Context()
	u, err := s.AuthenticateAccessToken(ctx, bearer(r))
	if err != nil {
		fail(w, err)
		return
	}
	var req struct {
		Challenge  string `json:"challenge"`
		HostUserID string `json:"hostUserId"`
		Ticket     string `json:"ticket"`
	}
	if !decode(w, r, &req) {
		return
	}
	if len(req.Challenge) != 32 {
		fail(w, ErrInvalidInput)
		return
	}
	now := s.now().Unix()
	db := s.store.db
	if r.URL.Path == "/v1/auth/lan-proof" {
		if req.Ticket != "" || len(req.HostUserID) == 0 || len(req.HostUserID) > 64 {
			fail(w, ErrInvalidInput)
			return
		}
		var activeHost int
		if err = db.QueryRowContext(ctx, `SELECT COUNT(*) FROM users WHERE id=? AND status='active'`, req.HostUserID).Scan(&activeHost); err != nil {
			fail(w, err)
			return
		}
		if activeHost == 0 {
			fail(w, ErrInvalidInput)
			return
		}
		ticket, err := opaqueToken()
		if err != nil {
			fail(w, err)
			return
		}
		if _, err = db.ExecContext(ctx, `DELETE FROM lan_proofs WHERE expires_at<=?`, now); err != nil {
			fail(w, err)
			return
		}
		result, err := db.ExecContext(ctx, `INSERT INTO lan_proofs SELECT ?,?,?,?,? WHERE (SELECT count(*) FROM lan_proofs WHERE session_id=?)<8`, tokenHash(ticket), u.AuthSessionID, req.HostUserID, req.Challenge, now+10, u.AuthSessionID)
		if err != nil {
			fail(w, err)
			return
		}
		if n, _ := result.RowsAffected(); n == 0 {
			fail(w, ErrOverloaded)
			return
		}
		reply(w, 200, map[string]string{"ticket": ticket})
		return
	}
	if req.HostUserID != "" || len(req.Ticket) != 43 {
		fail(w, ErrInvalidInput)
		return
	}
	var player User
	err = db.QueryRowContext(ctx, `DELETE FROM lan_proofs WHERE digest=? AND challenge=? AND host_user_id=? AND expires_at>? RETURNING session_id`, tokenHash(req.Ticket), req.Challenge, u.ID, now).Scan(&player.AuthSessionID)
	if err != nil {
		reply(w, 403, map[string]string{"error": "invalid_proof"})
		return
	}
	err = db.QueryRowContext(ctx, `SELECT u.id,u.username,u.display_name FROM users u JOIN auth_sessions s ON u.id=s.user_id WHERE s.id=? AND s.revoked_at IS NULL AND s.expires_at>? AND u.status='active'`, player.AuthSessionID, now).Scan(&player.ID, &player.Username, &player.DisplayName)
	if err != nil {
		reply(w, 403, map[string]string{"error": "expired_proof"})
		return
	}
	reply(w, 200, map[string]string{"userId": player.ID, "username": player.Username, "displayName": player.DisplayName, "authSessionId": player.AuthSessionID})
}
